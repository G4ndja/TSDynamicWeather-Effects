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

            sampler2D _MainTex, _WeatherNoise, _WeatherCover, _TSWeatherSnowMask;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            float4 _MainTex_TexelSize;
            float4x4 _WeatherInvProjection, _WeatherCameraToWorld;
            float4 _WeatherRegion, _WeatherParams, _WeatherDepthStep;
            float _WeatherPuddles, _WeatherSnowLightScale;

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
            float3 EvalCellExposure(float2 cellIndex, float worldY)
            {
                float2 uv = (cellIndex + 0.5) * _WeatherRegion.w;
                if (any(uv < 0.0) || any(uv >= 1.0)) return 0.0;
                float2 heights = tex2Dlod(_WeatherCover, float4(uv, 0.0, 0.0)).rg;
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
                // An overhang blocks snow below it. Small objects above the sampled ground still collect snow.
                float shelter = smoothstep(0.14, 0.34, heights.x - worldY);
                return float3(wetExp, puddleExp, shelter);
            }

            float3 SampleSmoothExposure(float2 boardPos, float worldY, float2 rise)
            {
                float2 grid = boardPos - 0.5;
                float2 baseCell = floor(grid);
                float2 t = smoothstep(0.15, 0.85, frac(grid));
                // Compare each roof probe to the plane at the probe, so the uphill half of a
                // thatched tile doesn't count as a ceiling over the downhill half.
                float y00 = worldY + dot(baseCell - grid, rise);
                float3 c00 = EvalCellExposure(baseCell, y00);
                float3 c10 = EvalCellExposure(baseCell + float2(1.0, 0.0), y00 + rise.x);
                float3 c01 = EvalCellExposure(baseCell + float2(0.0, 1.0), y00 + rise.y);
                float3 c11 = EvalCellExposure(baseCell + float2(1.0, 1.0), y00 + rise.x + rise.y);
                return lerp(lerp(c00, c10, t.x), lerp(c01, c11, t.x), t.y);
            }

            float3 SnowTangent(float2 uv, float2 offset, float3 center)
            {
                float3 a = center - ViewPosition(uv - offset, SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv - offset));
                float3 b = ViewPosition(uv + offset, SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + offset)) - center;
                // Span small bevels, but use just the near neighbour at a silhouette or step.
                float da = dot(a, a), db = dot(b, b);
                return da > 9.0 * db ? b : (db > 9.0 * da ? a : a + b);
            }

            half4 SnowMaskFragment(Varyings input) : SV_Target
            {
                float2 uv = input.depthUv;
                float depth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv);
                if (!HasSurface(depth)) return 0;

                // Per-pixel baselines in view space avoid 2x2 derivative steps and large board coordinates.
                float3 center = ViewPosition(uv, depth);
                float3 dx = SnowTangent(uv, float2(2.0 * _WeatherDepthStep.z, 0.0), center);
                float3 dy = SnowTangent(uv, float2(0.0, 2.0 * _WeatherDepthStep.w), center);
                float3 n = cross(dx, dy);
                n *= rsqrt(max(dot(n,n), 1e-20));
                n *= dot(n, -center) < 0.0 ? -1.0 : 1.0;
                n = mul((float3x3)_WeatherCameraToWorld, n);
                float upward = smoothstep(0.28, 0.73, n.y);
                float3 world = mul(_WeatherCameraToWorld, float4(center, 1.0)).xyz;
                float2 boardPos = world.xz - _WeatherRegion.xy;
                float2 region = boardPos * _WeatherRegion.w;
                if (upward > 0.0 && all(region >= 0.0) && all(region < 1.0))
                {
                    float2 edge = min(region, 1.0 - region);
                    float borderFade = saturate(min(edge.x, edge.y) * 16.0);
                    float2 rise = -n.xz / max(n.y, 0.4);
                    upward *= 1.0 - SampleSmoothExposure(boardPos, world.y, rise).z * borderFade;
                }
                // The pattern is anchored to the board. Store its brightness premultiplied so
                // dark seams are filtered with the snow, without smearing the scene or the models.
                float drift = tex2D(_WeatherNoise, world.xz * 0.085).r;
                float grain = tex2D(_WeatherNoise, world.xz * 1.37 + 0.31).r;
                float threshold = clamp(0.5 + (drift - 0.5) * 1.5 + (grain - 0.5) * 0.55, 0.2, 0.8);
                float amount = _WeatherParams.w;
                float patches = smoothstep(threshold - 0.2, threshold + 0.2, amount);
                float cover = lerp(amount, patches, 0.65) * upward;
                half3 scene = tex2D(_MainTex, input.colorUv).rgb;
                half light = max(0.0, dot(scene, half3(0.2126, 0.7152, 0.0722)));
                half brightness = lerp(sqrt(saturate(light * _WeatherSnowLightScale)), light, 0.18);
                brightness *= 0.93 + 0.14 * grain;
                // Reserve zero for miniature silhouettes and sky. Walls can still have antialiased edges.
                return half4((1.0 + 254.0 * cover) / 255.0, saturate(brightness) * cover, 0, 0);
            }

            half4 ApplySnow(half4 scene, float2 uv)
            {
                if (tex2Dlod(_TSWeatherSnowMask, float4(uv, 0, 0)).r < 0.5 / 255.0) return scene;
                // Four bilinear taps form a tent filter. Only the snow mask is filtered, never the scene.
                float2 h = _WeatherDepthStep.zw * 0.55;
                float2 v = float2(h.x, -h.y);
                float2 mask = 0.25 * (tex2Dlod(_TSWeatherSnowMask, float4(uv + h, 0, 0)).rg
                                    + tex2Dlod(_TSWeatherSnowMask, float4(uv - h, 0, 0)).rg
                                    + tex2Dlod(_TSWeatherSnowMask, float4(uv + v, 0, 0)).rg
                                    + tex2Dlod(_TSWeatherSnowMask, float4(uv - v, 0, 0)).rg);
                float cover = saturate((255.0 * mask.r - 1.0) / 254.0);
                scene.rgb += 0.94 * (half3(0.91, 0.96, 1.0) * mask.g - scene.rgb * cover);
                return scene;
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
                if (_WeatherParams.x <= 0.0 && _WeatherPuddles <= 0.0)
                    return ApplySnow(scene, input.colorUv);

                float depth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, input.depthUv);
                float3 world = WorldPosition(input.depthUv, depth);
                float3 crossNormal = cross(ddx(world), ddy(world));
                if (!HasSurface(depth)) return scene;

                float2 boardPos = world.xz - _WeatherRegion.xy;
                float2 region = boardPos * _WeatherRegion.w;
                float snow = _WeatherParams.w;
                bool inRegion = _WeatherRegion.w > 0.0 && all(region >= 0.0) && all(region < 1.0);
                if (!inRegion && snow <= 0.0) return scene;

                float3 normal = crossNormal * rsqrt(max(dot(crossNormal, crossNormal), 1e-16));
                float3 view = normalize(_WorldSpaceCameraPos.xyz - world);
                normal *= dot(normal, view) < 0.0 ? -1.0 : 1.0;

                float3 exposure = 0.0;
                if (inRegion)
                {
                    float2 edge = min(region, 1.0 - region);
                    float borderFade = saturate(min(edge.x, edge.y) * 16.0);
                    exposure = SampleSmoothExposure(boardPos, world.y, 0.0) * borderFade;
                }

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

                return snow > 0.0 ? ApplySnow(scene, input.colorUv) : scene;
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
            Name "SNOW_COVERAGE"
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex WeatherVertex
            #pragma fragment SnowMaskFragment
            ENDCG
        }

        Pass
        {
            Name "EXCLUDE_MINIATURE"
            ColorMask RG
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
    }
    Fallback Off
}
