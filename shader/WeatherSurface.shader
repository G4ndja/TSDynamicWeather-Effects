Shader "Hidden/TSDynamicWeatherEffects/Rain"
{
    Properties
    {
        _WeatherNoise ("Perlin noise", 2D) = "gray" {}
        _WeatherCover ("Exposed tiles", 2D) = "black" {}
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        CGINCLUDE
            #include "UnityCG.cginc"

            sampler2D _WeatherNoise, _WeatherCover;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            float4x4 _WeatherInvProjection, _WeatherCameraToWorld;
            float4 _WeatherRegion;
            float _WeatherWetness, _WeatherPuddles;

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 depthUv : TEXCOORD0;
            };

            Varyings WeatherVertex(appdata_img vertex)
            {
                Varyings result;
                result.position = UnityObjectToClipPos(vertex.vertex);
                result.depthUv = vertex.texcoord.xy;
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

            float2 SurfaceExposure(float2 uv, float height)
            {
                if (any(uv < 0.0) || any(uv >= 1.0)) return 0.0;
                float2 heights = tex2Dlod(_WeatherCover, float4(uv, 0.0, 0.0)).rg;
                // Point-sample each cell before filtering coverage. Stored heights include a no-surface sentinel.
                return 1.0 - smoothstep(float2(0.12, 0.09), float2(0.30, 0.23), abs(height - heights));
            }

            float2 FeatherExposure(float2 region, float height, float2 cell, float2 footprint)
            {
                float2 exposure = SurfaceExposure(region, height);
                float2 edgeDistance = min(cell, 1.0 - cell);
                float2 edgeWeight = 1.0 - smoothstep(0.0, footprint, edgeDistance);
                if (any(exposure > 0.0) && any(edgeWeight > 0.0))
                {
                    float2 neighbor = (step(0.5, cell) * 2.0 - 1.0) * _WeatherRegion.w;
                    // Feather just inside an exposed cell. Never extend wetness into cover.
                    if (edgeWeight.x > 0.0)
                        exposure -= edgeWeight.x * max(0.0, exposure - SurfaceExposure(region + float2(neighbor.x, 0.0), height));
                    if (edgeWeight.y > 0.0)
                        exposure -= edgeWeight.y * max(0.0, exposure - SurfaceExposure(region + float2(0.0, neighbor.y), height));
                }
                return exposure;
            }

            half4 SurfaceFragment(Varyings input) : SV_Target
            {
                float depth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, input.depthUv);
                #if defined(UNITY_REVERSED_Z)
                bool hasSurface = depth > 0.000001;
                #else
                bool hasSurface = depth < 0.999999;
                #endif

                float3 world = WorldPosition(input.depthUv, depth);
                float3 dx = ddx(world);
                float3 dy = ddy(world);
                float3 crossNormal = cross(dx, dy);
                float3 normal = crossNormal * rsqrt(max(dot(crossNormal, crossNormal), 1e-16));
                float3 view = normalize(_WorldSpaceCameraPos.xyz - world);
                normal *= dot(normal, view) < 0.0 ? -1.0 : 1.0;
                float2 board = world.xz - _WeatherRegion.xy;
                float2 region = board * _WeatherRegion.w;
                float2 footprint = clamp(1.5 * (abs(dx.xz) + abs(dy.xz)), 0.001, 0.12);
                float transmission = 1.0;
                float3 reflected = 0.0;
                if (hasSurface && _WeatherRegion.w > 0.0 && all(region >= 0.0) && all(region < 1.0))
                {
                    float2 exposure = FeatherExposure(region, world.y, frac(board), footprint);
                    // A derivative quad can straddle two unrelated surfaces at a silhouette or a gap.
                    float continuous = 1.0 - smoothstep(0.035, 0.12, max(abs(dx.y), abs(dy.y)));
                    float wet = _WeatherWetness * exposure.x;
                    float grazing = 1.0 - saturate(dot(normal, view));
                    float sheen = grazing * grazing * continuous;
                    const float3 skyTint = float3(0.54, 0.65, 0.77);
                    transmission = 1.0 - 0.18 * wet;
                    reflected = skyTint * (0.032 * wet * sheen);
                    if (_WeatherPuddles > 0.0 && exposure.y > 0.0 && continuous > 0.0 && normal.y > 0.79)
                    {
                        const float noiseScale = 0.065;
                        float perlin = tex2Dgrad(_WeatherNoise, world.xz * noiseScale, dx.xz * noiseScale, dy.xz * noiseScale).r;
                        float pool = smoothstep(0.55 - 0.12 * _WeatherPuddles, 0.64 - 0.12 * _WeatherPuddles, perlin)
                            * smoothstep(0.79, 0.94, normal.y) * exposure.y * continuous * _WeatherPuddles;
                        float puddleTransmission = 1.0 - 0.38 * pool;
                        transmission *= puddleTransmission;
                        reflected = reflected * puddleTransmission + skyTint * ((0.065 + 0.20 * sheen) * pool);
                    }
                }

                return half4(reflected, 1.0 - transmission);
            }

        ENDCG

        Pass
        {
            Blend One OneMinusSrcAlpha
            ColorMask RGB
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
