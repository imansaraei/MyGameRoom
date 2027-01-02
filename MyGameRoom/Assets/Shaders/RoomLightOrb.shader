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
                half fresnel = pow(1.0h - ndv, 2.2h);
                half core = pow(ndv, 1.6h);

                // F-008: Color-synced glass fixture — preserve rich saturated hue instead of washing to white
                half3 rawCol = max(_LightColor.rgb, half3(0.03h, 0.03h, 0.05h));
                half peak = max(rawCol.r, max(rawCol.g, rawCol.b));
                half3 vividHue = rawCol / max(peak, 0.08h);
                half3 saturatedTint = lerp(rawCol, vividHue, 0.65h);

                half intensity = 0.52h + _GlowStrength * 0.42h + _HoverAmount * 0.25h;
                // Luminous colored inner glass core + subtle bright center tint (not pure white blowout)
                half3 innerCore = saturatedTint * (intensity * (0.85h + core * 0.45h));
                half3 edgeGlass = vividHue * (0.48h + intensity * 0.52h);

                // Dual specular catchlights for polished Apple-glass orb/stick surface
                half3 L1 = normalize(half3(-0.35h, 0.85h, -0.45h));
                half3 L2 = normalize(half3(0.45h, -0.40h, -0.78h));
                half spec1 = pow(saturate(dot(N, normalize(L1 + V))), 96.0h) * 0.42h;
                half spec2 = pow(saturate(dot(N, normalize(L2 + V))), 28.0h) * 0.14h;

                half3 col = lerp(edgeGlass, innerCore, core);
                // Soft color-preserving HDR rolloff keeps reds/blues/cyans deeply colored even at high glow
                half colMax = max(col.r, max(col.g, col.b));
                col *= (colMax / (1.0h + colMax * 0.65h)) / max(colMax, 1e-4h);
                col += (half3(0.95h, 0.97h, 1.0h) * 0.45h + vividHue * 0.55h) * (spec1 + spec2);
                col += lerp(vividHue, half3(0.75h, 0.62h, 1.0h), 0.45h) * (fresnel * (_SelectedAmount * 0.85h + _HoverAmount * 0.40h));

                half alpha = saturate(0.76h + core * 0.18h + fresnel * 0.22h + _SelectedAmount * 0.10h);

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
