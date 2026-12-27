Shader "MyGameRoom/RoomLightOrb"
{
    Properties
    {
        _LightColor ("Light Color", Color) = (1, 0.8, 0.55, 1)
        _GlowStrength ("Glow Strength", Range(0, 3)) = 1.25
        _HoverAmount ("Hover Amount", Range(0, 1)) = 0
        _SelectedAmount ("Selected Amount", Range(0, 1)) = 0
        _EnvironmentDepthBias ("Environment Depth Bias", Range(0.0, 0.25)) = 0.06
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+5" }
        LOD 100
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Back

        Pass
        {
            Name "RoomLightOrbForward"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ HARD_OCCLUSION SOFT_OCCLUSION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.meta.xr.sdk.core/Shaders/EnvironmentDepth/URP/EnvironmentOcclusionURP.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _LightColor;
                half _GlowStrength;
                half _HoverAmount;
                half _SelectedAmount;
                float _EnvironmentDepthBias;
            CBUFFER_END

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

                half3 N = normalize(input.normalWS);
                half3 V = normalize(GetWorldSpaceViewDir(input.positionWS));
                half ndv = saturate(dot(N, V));
                half fresnel = pow(1.0h - ndv, 2.4h);
                half core = pow(ndv, 1.8h);

                half3 baseCol = max(_LightColor.rgb, half3(0.06h, 0.06h, 0.08h));
                half intensity = 0.65h + _GlowStrength * 0.55h + _HoverAmount * 0.35h;

                half3 col = lerp(baseCol * intensity, half3(1.0h, 1.0h, 1.0h), core * 0.52h);
                col += half3(0.75h, 0.62h, 1.0h) * (fresnel * (_SelectedAmount * 0.95h + _HoverAmount * 0.45h));
                col += baseCol * (fresnel * 0.55h);

                half alpha = saturate(0.72h + core * 0.22h + fresnel * 0.25h + _SelectedAmount * 0.12h);

                #if defined(HARD_OCCLUSION) || defined(SOFT_OCCLUSION)
                    const float4 depthSpace = mul(_EnvironmentDepthReprojectionMatrices[unity_StereoEyeIndex], float4(input.positionWS, 1.0));
                    const float2 depthUv = (depthSpace.xy / depthSpace.w + 1.0) * 0.5;
                    float linearSceneDepth = (1.0 / ((depthSpace.z / depthSpace.w) + _EnvironmentDepthZBufferParams.y)) * _EnvironmentDepthZBufferParams.x;
                    linearSceneDepth -= _EnvironmentDepthBias * linearSceneDepth * UNITY_NEAR_CLIP_VALUE;
                    alpha *= (half)CalculateEnvironmentDepthHardOcclusion(depthUv, linearSceneDepth);
                #endif

                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
