Shader "Hidden/TSDynamicWeatherEffects/Surface"
{
    Properties
    {
        _MainTex ("Scene", 2D) = "white" {}
        _WeatherNoise ("Perlin noise", 2D) = "gray" {}
        _WeatherCover ("Exposed tiles", 2D) = "black" {}
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        CGINCLUDE
            #include "UnityCG.cginc"

            sampler2D _MainTex, _WeatherNoise, _WeatherCover;
            sampler2D _TSWeatherBaseAlbedo, _TSWeatherIndirect;
            // Leave headroom for skylight and grain on sunlit snow.
            static const half3 SnowTint = half3(0.76, 0.80, 0.84);
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            float4 _MainTex_TexelSize;
            float4x4 _WeatherInvProjection, _WeatherCameraToWorld;
            float4 _WeatherRegion, _WeatherParams, _WeatherDepthStep, _WeatherSnowFocus;
            float4 _WeatherHideArea, _WeatherCutArea, _WeatherSliceTop;
            float _WeatherPuddles, _WeatherSnowLightScale, _WeatherDeferred;

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 colorUv : TEXCOORD0;
                float2 depthUv : TEXCOORD1;
            };

            Varyings WeatherVertex(appdata_img vertex)
            {
                Varyings result;
                result.position = UnityObjectToClipPos(vertex.vertex);
                result.colorUv = vertex.texcoord.xy;
                result.depthUv = result.colorUv;
                #if UNITY_UV_STARTS_AT_TOP
                if (_MainTex_TexelSize.y < 0.0) result.depthUv.y = 1.0 - result.depthUv.y;
                #endif
                return result;
            }

            float3 ViewPosition(float2 uv, float depth)
            {
                #if !defined(UNITY_REVERSED_Z)
                depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
                #endif
                float4 view = mul(_WeatherInvProjection, float4(uv * 2.0 - 1.0, depth, 1.0));
                return view.xyz / view.w;
            }

            float3 WorldPosition(float2 uv, float depth)
            {
                return mul(_WeatherCameraToWorld, float4(ViewPosition(uv, depth), 1.0)).xyz;
            }

            bool HasSurface(float depth)
            {
                #if defined(UNITY_REVERSED_Z)
                return depth > 0.000001;
                #else
                return depth < 0.999999;
                #endif
            }

            float3 HashCell(float2 cell)
            {
                float3 seed = frac(cell.xyx * float3(0.1031, 0.1030, 0.0973));
                seed += dot(seed, seed.yxz + 33.33);
                return frac((seed.xxy + seed.yzz) * seed.zyx);
            }

            float PuddleRipple(float2 uv, float time)
            {
                float2 cell = floor(uv);
                float3 rnd = HashCell(cell);
                float phase = frac(time * 0.85 + rnd.z);
                float2 center = 0.22 + 0.56 * rnd.xy;
                float dist = length(frac(uv) - center);
                float radius = phase * 0.44;
                float ring = 1.0 - smoothstep(0.0, 0.052, abs(dist - radius));
                float fade = 1.0 - phase;
                return ring * fade * fade;
            }

            // Evaluate wetness (x), puddle exposure (y) and overhead shelter (z) before bilinearly blending,
            // so sentinel values (-1e6) never corrupt neighbors and tile boundaries feather smoothly.
            float3 EvalCellExposure(float2 cellIndex, float worldY, float unknownShelter)
            {
                float2 uv = (cellIndex + 0.5) * _WeatherRegion.w;
                if (any(uv < 0.0) || any(uv >= 1.0)) return float3(0, 0, unknownShelter);
                float4 heights = tex2Dlod(_WeatherCover, float4(uv, 0.0, 0.0));
                float wetExp = heights.x > -500000.0
                    ? 1.0 - smoothstep(0.14, 0.34, abs(worldY - heights.x))
                    : 0.0;

                float puddleExp = 0.0;
                if (heights.y > -500000.0)
                {
                    float dh = worldY - heights.y;
                    // Allow tile bevel grooves/seams slightly below tile height (-0.16m) to stay submerged,
                    // while cutting off curbs, walls, and miniature bases rising above the tile (+0.05..0.13m).
                    puddleExp = dh >= 0.0
                        ? 1.0 - smoothstep(0.05, 0.13, dh)
                        : 1.0 - smoothstep(0.16, 0.30, -dh);
                }
                // Never fade away a known roof. In a cutaway, wait for a probe and
                // reveal snow only if the apparent opening really is open to the sky.
                float roof = smoothstep(0.16, 0.40, heights.z - worldY);
                float ready = step(0.0, heights.w) * smoothstep(0.0, 0.55, _WeatherParams.z - heights.w);
                float shelter = roof + (1.0 - roof) * unknownShelter * (1.0 - ready);
                return float3(wetExp, puddleExp, shelter);
            }

            float3 SampleSmoothExposure(float2 boardPos, float worldY, float2 rise, float unknownShelter)
            {
                float2 grid = boardPos - 0.5;
                float2 baseCell = floor(grid);
                float2 t = smoothstep(0.15, 0.85, frac(grid));
                // Compare each roof probe to the plane at the probe, so the uphill half of a
                // thatched tile doesn't count as a ceiling over the downhill half.
                float y00 = worldY + dot(baseCell - grid, rise);
                // Never extrapolate below the fragment: ground below a branch isn't a roof.
                float3 c00 = EvalCellExposure(baseCell, max(worldY, y00), unknownShelter);
                float3 c10 = EvalCellExposure(baseCell + float2(1.0, 0.0), max(worldY, y00 + rise.x), unknownShelter);
                float3 c01 = EvalCellExposure(baseCell + float2(0.0, 1.0), max(worldY, y00 + rise.y), unknownShelter);
                float3 c11 = EvalCellExposure(baseCell + float2(1.0, 1.0), max(worldY, y00 + rise.x + rise.y), unknownShelter);
                return lerp(lerp(c00, c10, t.x), lerp(c01, c11, t.x), t.y);
            }

            // Forward cameras have no G-buffer. Use the nearest depth baseline only on that path.
            float3 ForwardTangent(float2 uv, float2 offset, float3 center)
            {
                float3 a = center - ViewPosition(uv - offset, SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv - offset));
                float3 b = ViewPosition(uv + offset, SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + offset)) - center;
                // Span small bevels, but use just the near neighbour at a silhouette or step.
                float da = dot(a, a), db = dot(b, b);
                return da > 9.0 * db ? b : (db > 9.0 * da ? a : a + b);
            }

            float ShallowGroove(float2 uv, float2 offset, float3 center)
            {
                // Both neighbours must be nearly horizontal, level with one another, and
                // just above the current pixel. A ledge, wall or single silhouette fails.
                float up0 = tex2Dlod(_MainTex, float4(uv - offset, 0, 0)).g * 2.0 - 1.0;
                float up1 = tex2Dlod(_MainTex, float4(uv + offset, 0, 0)).g * 2.0 - 1.0;
                float level = smoothstep(0.78, 0.96, min(up0, up1));
                [branch] if (level <= 0.0) return 0.0;
                float3 a = ViewPosition(uv - offset, SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv - offset)) - center;
                float3 b = ViewPosition(uv + offset, SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + offset)) - center;
                float ha = dot(_WeatherCameraToWorld[1].xyz, a);
                float hb = dot(_WeatherCameraToWorld[1].xyz, b);
                float reach = max(dot(a,a), dot(b,b));
                return level * (1.0 - smoothstep(0.02, 0.055, abs(ha - hb)))
                     // The top pixel of a vertical seam is level with the adjoining tile.
                     * smoothstep(-0.004, 0.0, min(ha, hb))
                     * (1.0 - smoothstep(0.05, 0.09, max(ha, hb)))
                     * (1.0 - smoothstep(0.04, 0.09, reach));
            }

            half4 SnowFragment(Varyings input) : SV_Target
            {
                float2 uv = input.depthUv;
                float depth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv);
                if (!HasSurface(depth)) return 0;
                float3 center = ViewPosition(uv, depth);
                float3 source = tex2Dlod(_MainTex, float4(input.colorUv, 0, 0)).rgb;
                float3 n;
                float brightness = 1.0;
                float fill = 0.0;
                [branch] if (_WeatherDeferred > 0.5)
                {
                    // GBuffer2 contains the actual world-space normal of this visible fragment.
                    // No depth differences across adjacent leaves, tiles or LOD silhouettes.
                    n = source * 2.0 - 1.0;
                    n *= rsqrt(max(dot(n,n), 1e-8));
                    [branch] if (n.y < 0.76 && n.y > -0.22)
                    {
                        // Probe a fixed board-space width, clamped at very near/far zoom.
                        float pixelSize = abs(2.0 * center.z * _WeatherInvProjection[1].y * _WeatherDepthStep.w);
                        float radius = clamp(round(0.045 / max(1e-5, pixelSize)), 1.0, 6.0);
                        float2 stepUv = radius * _WeatherDepthStep.zw;
                        fill = max(ShallowGroove(uv, float2(stepUv.x, 0.0), center),
                                   ShallowGroove(uv, float2(0.0, stepUv.y), center));
                        // At a four-tile junction both axis pairs can land in the grooves.
                        [branch] if (fill < 0.99)
                            fill = max(fill, max(ShallowGroove(uv, stepUv, center),
                                                 ShallowGroove(uv, float2(stepUv.x, -stepUv.y), center)));
                        n = lerp(n, float3(0,1,0), fill);
                    }
                }
                else
                {
                    float3 dx = ForwardTangent(uv, float2(2.0 * _WeatherDepthStep.z, 0.0), center);
                    float3 dy = ForwardTangent(uv, float2(0.0, 2.0 * _WeatherDepthStep.w), center);
                    n = cross(dx, dy);
                    n *= rsqrt(max(dot(n,n), 1e-20));
                    n *= dot(n, -center) < 0.0 ? -1.0 : 1.0;
                    n = mul((float3x3)_WeatherCameraToWorld, n);
                    float light = max(0.0, dot(source, float3(0.2126, 0.7152, 0.0722)));
                    brightness = lerp(sqrt(saturate(light * _WeatherSnowLightScale)), light, 0.18);
                }
                float upward = smoothstep(0.22, 0.76, n.y);
                float3 world = mul(_WeatherCameraToWorld, float4(center, 1.0)).xyz;
                float2 boardPos = world.xz - _WeatherRegion.xy;
                if (upward > 0.0)
                {
                    bool hidden = _WeatherSliceTop.z > 0 && world.y < _WeatherSliceTop.x
                               && all(world.xz >= _WeatherHideArea.xy) && all(world.xz <= _WeatherHideArea.zw);
                    bool cut = _WeatherSliceTop.w > 0 && world.y < _WeatherSliceTop.y
                            && all(world.xz >= _WeatherCutArea.xy) && all(world.xz <= _WeatherCutArea.zw);
                    float2 distance = abs(world.xz - _WeatherSnowFocus.xy);
                    float edge = smoothstep(_WeatherSnowFocus.z, _WeatherSnowFocus.w, max(distance.x, distance.y));
                    if (hidden || cut) upward *= 1.0 - edge;
                    float2 rise = -n.xz / max(n.y, 0.4) * (1.0 - smoothstep(0.85, 0.98, n.y));
                    upward *= 1.0 - SampleSmoothExposure(boardPos, world.y, rise, hidden || cut ? 1.0 : 0.0).z;
                }
                // Trilinear mip selection for the world-space grain, at the native pixel resolution.
                float drift = tex2D(_WeatherNoise, world.xz * 0.085).r;
                float grain = tex2D(_WeatherNoise, world.xz * 1.37 + 0.31).r;
                float threshold = clamp(0.5 + (drift - 0.5) * 1.5 + (grain - 0.5) * 0.55, 0.2, 0.8);
                float amount = _WeatherParams.w;
                float patches = smoothstep(threshold - 0.2, threshold + 0.2, amount);
                float cover = lerp(amount, patches, 0.65) * upward;
                brightness *= 0.93 + 0.14 * grain;
                // HDR deferred has already accumulated indirect diffuse. Estimate the local
                // irradiance before changing albedo. Keep dark crevices dark and bound emissive inputs.
                half indirect = 0.0;
                if (_WeatherDeferred > 1.5 && cover > 0.0)
                {
                    const float3 weights = float3(0.2126, 0.7152, 0.0722);
                    float3 albedo = tex2Dlod(_TSWeatherBaseAlbedo, float4(uv, 0, 0)).rgb;
                    float3 baked = tex2Dlod(_TSWeatherIndirect, float4(uv, 0, 0)).rgb;
                    indirect = saturate(dot(baked, weights) / max(0.06, dot(albedo, weights)));
                }
                return half4(cover, brightness, fill * cover, indirect);
            }

            // Wide-baseline symmetric depth normal (spans ~5 pixels across 1-pixel tile bevel seams and
            // avoids blocky 2x2 GPU quad ddx/ddy stair-stepping along diagonal tile borders).
            float MacroSurfaceFlatness(float2 depthUv)
            {
                float2 dx = float2(_WeatherDepthStep.x, 0.0);
                float2 dy = float2(0.0, _WeatherDepthStep.y);
                float3 px1 = WorldPosition(depthUv + dx, SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, depthUv + dx));
                float3 px0 = WorldPosition(depthUv - dx, SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, depthUv - dx));
                float3 py1 = WorldPosition(depthUv + dy, SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, depthUv + dy));
                float3 py0 = WorldPosition(depthUv - dy, SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, depthUv - dy));
                float3 n = cross(px1 - px0, py1 - py0);
                float invLen = rsqrt(max(dot(n, n), 1e-16));
                return abs(n.y * invLen);
            }

            half4 SurfaceFragment(Varyings input) : SV_Target
            {
                half4 scene = tex2D(_MainTex, input.colorUv);
                float depth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, input.depthUv);
                float3 world = WorldPosition(input.depthUv, depth);
                float3 crossNormal = cross(ddx(world), ddy(world));
                if (!HasSurface(depth)) return scene;

                float2 boardPos = world.xz - _WeatherRegion.xy;
                float2 region = boardPos * _WeatherRegion.w;
                bool inRegion = _WeatherRegion.w > 0.0 && all(region >= 0.0) && all(region < 1.0);
                if (!inRegion) return scene;

                float3 normal = crossNormal * rsqrt(max(dot(crossNormal, crossNormal), 1e-16));
                float3 view = normalize(_WorldSpaceCameraPos.xyz - world);
                normal *= dot(normal, view) < 0.0 ? -1.0 : 1.0;

                float2 edge = min(region, 1.0 - region);
                float borderFade = saturate(min(edge.x, edge.y) * 16.0);
                float2 exposure = SampleSmoothExposure(boardPos, world.y, 0.0, 0.0).xy * borderFade;

                float wet = _WeatherParams.x * exposure.x;
                float grazing = 1.0 - saturate(dot(normal, view));
                float sheen = grazing * grazing;
                const float3 skyTint = float3(0.54, 0.65, 0.77);
                scene.rgb = scene.rgb * (1.0 - 0.18 * wet) + skyTint * (0.034 * wet * sheen);

                if (_WeatherPuddles > 0.0)
                {
                    float perlin = tex2D(_WeatherNoise, world.xz * 0.065).r;
                    float noiseMask = smoothstep(0.55 - 0.12 * _WeatherPuddles, 0.64 - 0.12 * _WeatherPuddles, perlin);
                    if (noiseMask > 0.001 && exposure.y > 0.001)
                    {
                        float flatness = smoothstep(0.76, 0.92, MacroSurfaceFlatness(input.depthUv));
                        float pool = noiseMask * flatness * exposure.y * _WeatherPuddles;
                        if (pool > 0.001)
                        {
                            // Standing puddle water is level (normal = +Y), preventing seam normal flicker.
                            float waterGrazing = 1.0 - saturate(view.y);
                            float waterSheen = waterGrazing * waterGrazing;
                            float ripple = 0.0;
                            if (_WeatherParams.y > 0.01)
                            {
                                ripple = PuddleRipple(world.xz * 2.25, _WeatherParams.z)
                                       + 0.72 * PuddleRipple(world.xz * 3.15 + float2(11.3, 7.7), _WeatherParams.z * 1.18 + 0.37);
                                ripple *= _WeatherParams.y;
                            }
                            half3 poolColor = scene.rgb * 0.62 + skyTint * (0.068 + 0.20 * waterSheen + 0.15 * ripple);
                            scene.rgb = lerp(scene.rgb, poolColor, pool);
                        }
                    }
                }

                return scene;
            }

        ENDCG

        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex WeatherVertex
            #pragma fragment SurfaceFragment
            ENDCG
        }

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex DropsVertex
            #pragma fragment DropsFragment

            sampler2D _TSWeatherDropsCopy;
            float _WeatherDropInvAspect;

            struct DropInput
            {
                float4 position : POSITION;
                float4 shape : TEXCOORD0; // Local coordinates, screen radius, opacity.
            };

            struct DropVaryings
            {
                float4 position : SV_POSITION;
                float4 shape : TEXCOORD0;
                float2 sceneUv : TEXCOORD1;
            };

            DropVaryings DropsVertex(DropInput vertex)
            {
                DropVaryings result;
                float2 clipPosition = vertex.position.xy;
                clipPosition.y *= _ProjectionParams.x;
                result.position = float4(clipPosition, 0.0, 1.0);
                result.shape = vertex.shape;
                result.sceneUv = clipPosition * 0.5 + 0.5;
                #if UNITY_UV_STARTS_AT_TOP
                result.sceneUv.y = 1.0 - result.sceneUv.y;
                #endif
                return result;
            }

            half4 DropsFragment(DropVaryings input) : SV_Target
            {
                float2 p = input.shape.xy;
                p.x *= 1.05 + 0.22 * p.y;
                float domeSquared = 1.0 - dot(p, p);
                clip(domeSquared);
                float height = sqrt(saturate(domeSquared));
                float3 normal = float3(p, height);
                float facing = 1.0 - height;

                // Pure transparent water bead: no milky interior tint or dimming — clarity comes from
                // clean convex refraction (stronger near the curved meniscus rim) plus a tiny specular pinpoint.
                float lensCurve = 0.45 + 1.15 * facing * facing;
                float2 bend = -normal.xy * input.shape.z * (1.55 * lensCurve);
                bend.x *= _WeatherDropInvAspect;
                bend.y *= _ProjectionParams.x;
                #if UNITY_UV_STARTS_AT_TOP
                bend.y = -bend.y;
                #endif
                half3 refracted = tex2D(_TSWeatherDropsCopy, saturate(input.sceneUv + bend)).rgb;

                // Scale crisp rim/pinpoint glint subtly with scene brightness so dark shadows never turn grey/matte.
                half sceneLuma = saturate(dot(refracted, half3(0.299, 0.587, 0.114)));
                half lightScale = 0.22 + 0.78 * sceneLuma;

                half spec = saturate(dot(normal, float3(-0.34, 0.48, 0.81)));
                spec *= spec; spec *= spec; spec *= spec; // pow 8
                spec *= spec; spec *= spec;               // pow 32: tiny sharp pinpoint, zero matte wash

                half thinRim = facing * facing;
                thinRim = thinRim * thinRim * facing;     // pow 5: hairline outer water meniscus only
                half lowerShadow = thinRim * saturate(-normal.y) * 0.22;
                half upperEdge = thinRim * saturate(0.25 + normal.y * 0.75) * 0.16;

                half3 glintColor = half3(0.86, 0.93, 1.0) * lightScale;
                half3 color = refracted * (1.0 - lowerShadow) + glintColor * (upperEdge + 0.75 * spec);
                float edge = saturate(domeSquared / max(fwidth(domeSquared), 0.04));
                return half4(color, edge * input.shape.w);
            }
            ENDCG
        }
        Pass
        {
            Name "SNOW_LAYER"
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex WeatherVertex
            #pragma fragment SnowFragment
            ENDCG
        }

        Pass
        {
            Name "EXCLUDE_MINIATURE"
            ColorMask RGB
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex MiniatureVertex
            #pragma fragment MiniatureFragment

            float4 MiniatureVertex(float4 position : POSITION) : SV_POSITION
            {
                return UnityObjectToClipPos(position);
            }

            half4 MiniatureFragment(float4 position : SV_POSITION) : SV_Target
            {
                // Reject hidden fragments, including a miniature behind a wall or below another floor.
                float2 uv = position.xy * _WeatherDepthStep.zw;
                float depth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv);
                clip(max(2e-6, abs(depth) * 0.0005) - abs(position.z - depth));
                return 0;
            }
            ENDCG
        }
        Pass
        {
            Name "SNOW_ALBEDO"
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex WeatherVertex
            #pragma fragment SnowAlbedo
            half4 SnowAlbedo(Varyings input) : SV_Target
            {
                half2 snow = tex2D(_MainTex, input.colorUv).rg;
                return half4(SnowTint * snow.g, 0.94 * snow.r);
            }
            ENDCG
        }
        Pass
        {
            Name "SNOW_FILLED_GROOVES"
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex WeatherVertex
            #pragma fragment SnowGrooveNormal
            half4 SnowGrooveNormal(Varyings input) : SV_Target
            {
                half fill = tex2D(_MainTex, input.colorUv).b;
                clip(fill - 0.001);
                return half4(0.5, 1.0, 0.5, fill);
            }
            ENDCG
        }
        Pass
        {
            Name "SNOW_INDIRECT"
            Blend One One
            ColorMask RGB
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex WeatherVertex
            #pragma fragment SnowIndirect
            half4 SnowIndirect(Varyings input) : SV_Target
            {
                half4 snow = tex2D(_MainTex, input.colorUv);
                half3 original = tex2D(_TSWeatherBaseAlbedo, input.colorUv).rgb;
                half3 delta = SnowTint * snow.g - original;
                return half4(delta * (0.94 * snow.r * snow.a), 0);
            }
            ENDCG
        }
    }
    Fallback Off
}
