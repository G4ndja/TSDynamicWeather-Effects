Shader "Hidden/TSDynamicWeatherEffects/Rain"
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
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            float4 _MainTex_TexelSize;
            float4x4 _WeatherInvProjection, _WeatherCameraToWorld;
            float4 _WeatherRegion, _WeatherParams;
            float _WeatherPuddles;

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

            float3 WorldPosition(float2 uv, float depth)
            {
                #if !defined(UNITY_REVERSED_Z)
                depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
                #endif
                float4 view = mul(_WeatherInvProjection, float4(uv * 2.0 - 1.0, depth, 1.0));
                return mul(_WeatherCameraToWorld, float4(view.xyz / view.w, 1.0)).xyz;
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

            half4 SurfaceFragment(Varyings input) : SV_Target
            {
                half4 scene = tex2D(_MainTex, input.colorUv);
                float depth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, input.depthUv);
                #if defined(UNITY_REVERSED_Z)
                bool hasSurface = depth > 0.000001;
                #else
                bool hasSurface = depth < 0.999999;
                #endif

                float3 world = WorldPosition(input.depthUv, depth);
                float3 crossNormal = cross(ddx(world), ddy(world));
                if (!hasSurface) return scene;

                float2 region = (world.xz - _WeatherRegion.xy) * _WeatherRegion.w;
                if (_WeatherRegion.w <= 0.0 || any(region < 0.0) || any(region >= 1.0))
                    return scene;

                float3 normal = crossNormal * rsqrt(max(dot(crossNormal, crossNormal), 1e-16));
                float3 view = normalize(_WorldSpaceCameraPos.xyz - world);
                normal *= dot(normal, view) < 0.0 ? -1.0 : 1.0;

                float2 edge = min(region, 1.0 - region);
                float borderFade = saturate(min(edge.x, edge.y) * 16.0);
                float2 heights = tex2Dlod(_WeatherCover, float4(region, 0.0, 0.0)).rg;

                // Match visible geometry to the exposed collision surface in this board cell.
                // Lower floors and geometry above the known surface (such as minis) stay dry.
                float exposed = (1.0 - smoothstep(0.14, 0.34, abs(world.y - heights.x))) * borderFade;
                float wet = _WeatherParams.x * exposed;
                float grazing = 1.0 - saturate(dot(normal, view));
                float sheen = grazing * grazing;
                const float3 skyTint = float3(0.54, 0.65, 0.77);
                scene.rgb = scene.rgb * (1.0 - 0.18 * wet) + skyTint * (0.034 * wet * sheen);

                if (_WeatherPuddles > 0.0)
                {
                    float perlin = tex2D(_WeatherNoise, world.xz * 0.065).r;
                    if (normal.y > 0.79)
                    {
                        float exposedTile = (1.0 - smoothstep(0.09, 0.23, abs(world.y - heights.y))) * borderFade;
                        float pool = smoothstep(0.55 - 0.12 * _WeatherPuddles, 0.64 - 0.12 * _WeatherPuddles, perlin)
                            * smoothstep(0.79, 0.94, normal.y) * exposedTile * _WeatherPuddles;
                        if (pool > 0.001)
                        {
                            float ripple = 0.0;
                            if (_WeatherParams.y > 0.01)
                            {
                                ripple = PuddleRipple(world.xz * 2.25, _WeatherParams.z)
                                       + 0.72 * PuddleRipple(world.xz * 3.15 + float2(11.3, 7.7), _WeatherParams.z * 1.18 + 0.37);
                                ripple *= _WeatherParams.y;
                            }
                            half3 poolColor = scene.rgb * 0.62 + skyTint * (0.065 + 0.20 * sheen + 0.15 * ripple);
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
                p.x *= 1.08 + 0.21 * p.y;
                float domeSquared = 1.0 - dot(p, p);
                clip(domeSquared);
                float height = sqrt(saturate(domeSquared));
                float3 normal = float3(p, height);

                // The water dome acts as a lens. A single offset sample magnifies the background.
                float2 bend = -normal.xy * input.shape.z * (0.52 * height);
                bend.x *= _WeatherDropInvAspect;
                bend.y *= _ProjectionParams.x;
                #if UNITY_UV_STARTS_AT_TOP
                bend.y = -bend.y;
                #endif
                half3 background = tex2D(_TSWeatherDropsCopy, saturate(input.sceneUv + bend)).rgb;

                half facing = 1.0 - height;
                half rim = facing * facing;
                half glint = saturate(dot(normal, float3(-0.33, 0.45, 0.83)));
                glint *= glint; glint *= glint; glint *= glint; glint *= glint;
                half upperRim = rim * saturate(0.24 + normal.y * 0.76);
                half lowerRim = rim * saturate(-normal.y);
                half3 tint = half3(0.68, 0.79, 0.91);
                half3 color = background * (0.96 - 0.24 * lowerRim) + tint * (0.10 * upperRim + 0.46 * glint);
                float edge = saturate(domeSquared / max(fwidth(domeSquared), 0.04));
                return half4(color, edge * input.shape.w);
            }
            ENDCG
        }
    }
    Fallback Off
}
