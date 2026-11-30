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

            float3 Drop(float2 uv)
            {
                float2 scale = float2(7.0 * _WeatherParams.w, 7.0);
                float2 grid = uv * scale;
                float lane = floor(grid.x);
                grid.y += _WeatherParams.z * (0.3 + 0.17 * HashCell(float2(lane, 16)).x);
                float2 id = floor(grid);
                float3 random = HashCell(id);
                float weight = smoothstep(random.x * 0.9, random.x * 0.9 + 0.14, _WeatherParams.y);
                float2 center = float2(lerp(0.20, 0.80, random.y), lerp(0.27, 0.72, random.z));
                float size = lerp(0.045, 0.105, random.z);
                float2 local = (frac(grid) - center) / float2(size, size * 1.38);
                float shape = dot(local, local);
                float dome = saturate(1.0 - shape);
                float rim = smoothstep(0.38, 0.82, shape) * (1.0 - smoothstep(0.85, 1.0, shape));
                float glint = rim * saturate(0.62 - local.y * 0.8);
                return float3(local * dome * 0.005 * weight, glint * weight);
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
                float3 normal = crossNormal * rsqrt(max(dot(crossNormal, crossNormal), 1e-16));
                float3 view = normalize(_WorldSpaceCameraPos.xyz - world);
                normal *= dot(normal, view) < 0.0 ? -1.0 : 1.0;
                float2 region = (world.xz - _WeatherRegion.xy) * _WeatherRegion.w;
                if (hasSurface && _WeatherRegion.w > 0.0 && all(region >= 0.0) && all(region < 1.0))
                {
                    float2 heights = tex2D(_WeatherCover, region).rg;
                    // Match visible geometry to the exposed collision surface in this board cell.
                    // Lower floors and geometry above the known surface (such as minis) stay dry.
                    float exposed = 1.0 - smoothstep(0.12, 0.30, abs(world.y - heights.x));
                    float wet = _WeatherParams.x * exposed;
                    float grazing = 1.0 - saturate(dot(normal, view));
                    float sheen = grazing * grazing;
                    const float3 skyTint = float3(0.54, 0.65, 0.77);
                    scene.rgb = scene.rgb * (1.0 - 0.18 * wet) + skyTint * (0.032 * wet * sheen);
                    if (_WeatherPuddles > 0.0 && normal.y > 0.79)
                    {
                        float exposedTile = 1.0 - smoothstep(0.09, 0.23, abs(world.y - heights.y));
                        float perlin = tex2D(_WeatherNoise, world.xz * 0.065).r;
                        float pool = smoothstep(0.55 - 0.12 * _WeatherPuddles, 0.64 - 0.12 * _WeatherPuddles, perlin)
                            * smoothstep(0.79, 0.94, normal.y) * exposedTile * _WeatherPuddles;
                        half3 poolColor = scene.rgb * 0.62 + skyTint * (0.065 + 0.20 * sheen);
                        scene.rgb = lerp(scene.rgb, poolColor, pool);
                    }
                }

                return scene;
            }

            half4 DropsFragment(Varyings input) : SV_Target
            {
                float3 drop = Drop(input.colorUv);
                half4 scene = tex2D(_MainTex, saturate(input.colorUv + drop.xy));
                scene.rgb = scene.rgb * (1.0 - 0.13 * drop.z) + float3(0.19, 0.23, 0.27) * drop.z;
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
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex WeatherVertex
            #pragma fragment DropsFragment
            ENDCG
        }
    }
    Fallback Off
}
