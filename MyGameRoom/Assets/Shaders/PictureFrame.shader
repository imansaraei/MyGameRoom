Shader "MyGameRoom/PictureFrame"
{
    Properties
    {
        _MainTex ("Photo Texture", 2D) = "white" {}
        _CropST ("Crop Scale/Offset", Vector) = (1, 1, 0, 0)
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _AmbientSpillColor ("Room Light Spill", Color) = (0, 0, 0, 1)
        _AmbilightGlow ("Ambilight Spill Amount", Range(0, 1)) = 0.55
        _HighlightAmount ("Hover/Select Highlight", Range(0, 1)) = 0
        _EnvironmentDepthBias ("Environment Depth Bias", Range(0.0, 0.25)) = 0.06
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry+5" }
        LOD 100
        ZWrite On
        Cull Back

        Pass
        {
            Name "PictureFrameForward"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ HARD_OCCLUSION SOFT_OCCLUSION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.meta.xr.sdk.core/Shaders/EnvironmentDepth/URP/EnvironmentOcclusionURP.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _CropST;
                half4 _BaseColor;
                half4 _AmbientSpillColor;
                half _AmbilightGlow;
                half _HighlightAmount;
                float _EnvironmentDepthBias;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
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
                output.uv = input.uv * _CropST.xy + _CropST.zw;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                #if defined(HARD_OCCLUSION) || defined(SOFT_OCCLUSION)
                    const float4 depthSpace = mul(_EnvironmentDepthReprojectionMatrices[unity_StereoEyeIndex], float4(input.positionWS, 1.0));
                    const float2 depthUv = (depthSpace.xy / depthSpace.w + 1.0) * 0.5;
                    float linearSceneDepth = (1.0 / ((depthSpace.z / depthSpace.w) + _EnvironmentDepthZBufferParams.y)) * _EnvironmentDepthZBufferParams.x;
                    linearSceneDepth -= _EnvironmentDepthBias * linearSceneDepth * UNITY_NEAR_CLIP_VALUE;
                    if (CalculateEnvironmentDepthHardOcclusion(depthUv, linearSceneDepth) <= 0.01) discard;
                #endif

                half3 texCol = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).rgb * _BaseColor.rgb;
                // Physically tinted by CPU-sampled room Ambilight spill (zero extra GPU light-loop overhead)
                half3 lit = texCol * (half3(1.0h, 1.0h, 1.0h) + _AmbientSpillColor.rgb * (_AmbilightGlow * 0.85h));
                lit += _AmbientSpillColor.rgb * (_AmbilightGlow * 0.08h);
                lit = lerp(lit, half3(0.75h, 0.68h, 1.0h), _HighlightAmount * 0.16h);
                return half4(lit, 1.0h);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
