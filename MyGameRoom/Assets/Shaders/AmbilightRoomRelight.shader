Shader "CineHDMI/AmbilightRoomRelight"
{
    Properties
    {
        _HighlightAttenuation ("Highlight Attenuation", Range(0.0, 2.0)) = 0.95
        _HighlightOpacity ("Highlight Opacity", Range(0.0, 1.0)) = 0.22
        _EnvironmentDepthBias ("Environment Depth Bias", Range(0.0, 0.25)) = 0.06
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        LOD 100
        Blend One One
        ColorMask RGB
        ZTest LEqual
        ZWrite Off
        Cull Back

        Pass
        {
            Name "AmbilightRelightForward"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ HARD_OCCLUSION SOFT_OCCLUSION
            #pragma multi_compile _ LIGHT_TIER_8 LIGHT_TIER_14 LIGHT_TIER_24

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.meta.xr.sdk.core/Shaders/EnvironmentDepth/URP/EnvironmentOcclusionURP.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half _HighlightAttenuation;
                half _HighlightOpacity;
                float _EnvironmentDepthBias;
            CBUFFER_END

            // Unified 24-slot light arrays compiled into 4 static unrolled tiers (4 / 8 / 14 / 24)
            // F-016: Default is 4 screen-edge Ambilight points (TL/TR/BR/BL) for minimum GPU cost.
            #if defined(LIGHT_TIER_24)
                #define AMBILIGHT_COUNT 24
            #elif defined(LIGHT_TIER_14)
                #define AMBILIGHT_COUNT 14
            #elif defined(LIGHT_TIER_8)
                #define AMBILIGHT_COUNT 8
            #else
                #define AMBILIGHT_COUNT 4
            #endif

            float4 _AmbilightPosRange[24]; // xyz = world position, w = range
            half4 _AmbilightColor[24];     // rgb = smoothed color * intensity

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float3 posWS = input.positionWS;
                half3 N = normalize(input.normalWS);
                half3 lightSum = half3(0.0h, 0.0h, 0.0h);

                UNITY_UNROLL
                for (int i = 0; i < AMBILIGHT_COUNT; i++)
                {
                    float4 pr = _AmbilightPosRange[i];
                    float invRange = rcp(max(pr.w, 0.1));
                    float3 toLight = pr.xyz - posWS;
                    float distSq = dot(toLight, toLight);
                    float rangeRatio = distSq * (invRange * invRange);
                    float smoothWin = saturate(1.0 - rangeRatio * rangeRatio);
                    half atten = (half)((smoothWin * smoothWin) / (distSq + 0.28));

                    float invDist = rsqrt(max(distSq, 1e-4));
                    half ndotl = saturate(dot(N, (half3)(toLight * invDist)));
                    lightSum += _AmbilightColor[i].rgb * (atten * ndotl);
                }

                // Early exit before depth fetch or blending on unlit room surfaces (no discard to preserve Adreno Early-Z/LRZ)
                half peak = max(lightSum.r, max(lightSum.g, lightSum.b));
                if (peak < 0.004h) return half4(0.0h, 0.0h, 0.0h, 0.0h);

                half occ = 1.0h;
                #if defined(HARD_OCCLUSION) || defined(SOFT_OCCLUSION)
                    // Single fast 1-tap depth comparison is seamless on soft diffuse room light
                    const float4 depthSpace = mul(_EnvironmentDepthReprojectionMatrices[unity_StereoEyeIndex], float4(posWS, 1.0));
                    const float2 depthUv = (depthSpace.xy / depthSpace.w + 1.0) * 0.5;
                    float linearSceneDepth = (1.0 / ((depthSpace.z / depthSpace.w) + _EnvironmentDepthZBufferParams.y)) * _EnvironmentDepthZBufferParams.x;
                    linearSceneDepth -= _EnvironmentDepthBias * linearSceneDepth * UNITY_NEAR_CLIP_VALUE;
                    occ = (half)CalculateEnvironmentDepthHardOcclusion(depthUv, linearSceneDepth);
                    if (occ <= 0.004h) return half4(0.0h, 0.0h, 0.0h, 0.0h);
                #endif

                // Color-preserving soft highlight rolloff so near-screen colors stay vivid without blowing out to white
                half3 scaled = lightSum * (_HighlightAttenuation * 0.36h);
                half maxC = max(scaled.r, max(scaled.g, scaled.b));
                half tonemapped = maxC / (1.0h + maxC * 1.15h);
                half3 outRgb = scaled * (tonemapped / max(maxC, 1e-4h)) * occ;
                return half4(outRgb, 0.0h);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
