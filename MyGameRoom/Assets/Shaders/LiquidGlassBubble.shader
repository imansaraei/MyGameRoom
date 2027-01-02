Shader "CineHDMI/LiquidGlassBubble"
{
    Properties
    {
        _GlassTint ("Clear Glass Tint", Color) = (0.94, 0.96, 1.0, 1.0)
        _EdgeTint ("Polished Edge Glint", Color) = (1.0, 1.0, 1.0, 1.0)
        _HoverColor ("Hover Lavender Tint", Color) = (0.72, 0.56, 0.98, 1.0)
        _ActiveColor ("Active Mint Tint", Color) = (0.44, 0.88, 0.58, 1.0)
        _HoverAmount ("Hover Amount", Range(0.0, 1.0)) = 0.0
        _ActiveAmount ("Active Amount", Range(0.0, 1.0)) = 0.0
        _EnvironmentDepthBias ("Environment Depth Bias", Range(0.0, 0.25)) = 0.06
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+5" }
        LOD 100
        Cull Back
        ZWrite Off
        ZTest LEqual
        Blend One OneMinusSrcAlpha, One OneMinusSrcAlpha

        Pass
        {
            Name "FluidGlassBubbleForward"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ HARD_OCCLUSION SOFT_OCCLUSION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.meta.xr.sdk.core/Shaders/EnvironmentDepth/URP/EnvironmentOcclusionURP.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _GlassTint;
                half4 _EdgeTint;
                half4 _ActiveColor;
                float _EnvironmentDepthBias;
            CBUFFER_END

            UNITY_INSTANCING_BUFFER_START(BubbleProps)
                UNITY_DEFINE_INSTANCED_PROP(half4, _HoverColor)
                UNITY_DEFINE_INSTANCED_PROP(half, _HoverAmount)
                UNITY_DEFINE_INSTANCED_PROP(half, _ActiveAmount)
            UNITY_INSTANCING_BUFFER_END(BubbleProps)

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
                META_DEPTH_VERTEX_OUTPUT(2)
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
                META_DEPTH_INITIALIZE_VERTEX_OUTPUT(output, input.positionOS.xyz);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half hover = UNITY_ACCESS_INSTANCED_PROP(BubbleProps, _HoverAmount);
                half active = UNITY_ACCESS_INSTANCED_PROP(BubbleProps, _ActiveAmount);
                half4 hoverCol = UNITY_ACCESS_INSTANCED_PROP(BubbleProps, _HoverColor);

                half3 N = normalize(input.normalWS);
                half3 V = normalize(GetWorldSpaceViewDir(input.positionWS));
                half ndv = saturate(dot(N, V));

                // Crystal-clear Fluid Glass meniscus + delicate outer contour
                half fresnel = pow(1.0h - ndv, 2.1h);
                half outerEdge = smoothstep(0.32h, 0.0h, ndv);
                half lowerPool = smoothstep(0.25h, -0.85h, N.y);

                // Crisp top-left Fluid Glass crescent highlight + soft lower caustic bounce
                half3 L1 = normalize(half3(-0.34h, 0.82h, -0.46h));
                half3 L2 = normalize(half3(0.42h, -0.62h, -0.66h));
                half spec1 = pow(saturate(dot(N, normalize(L1 + V))), 110.0h) * 1.35h;
                half spec2 = pow(saturate(dot(N, normalize(L2 + V))), 24.0h) * 0.42h;

                half tintStrength = saturate(hover * 0.82h + active * 0.90h);
                half3 stateColor = lerp(hoverCol.rgb, _ActiveColor.rgb, active);
                half3 bodyTint = lerp(_GlassTint.rgb, stateColor, tintStrength * lerp(0.55h, 1.0h, lowerPool));

                half baseAlpha = lerp(0.14h, 0.42h, tintStrength * lerp(0.45h, 1.0h, lowerPool));
                half rimAlpha = lerp(0.70h, 0.92h, tintStrength * 0.65h);
                half alpha = saturate(lerp(baseAlpha, rimAlpha, fresnel) + (spec1 + spec2) * 0.42h);

                half3 rimTint = lerp(_EdgeTint.rgb, stateColor, tintStrength * 0.35h);
                half3 contourRgb = half3(0.24h, 0.27h, 0.35h);
                half3 rgb = lerp(bodyTint, rimTint, saturate(fresnel * 0.82h)) * alpha
                          + contourRgb * (outerEdge * 0.16h)
                          + _EdgeTint.rgb * (spec1 * 0.92h + spec2 * 0.32h);

                half4 finalColor = half4(rgb, saturate(alpha + outerEdge * 0.14h));
                META_DEPTH_OCCLUDE_OUTPUT_PREMULTIPLY(input, finalColor, _EnvironmentDepthBias);
                if (finalColor.a <= 0.004h) discard;
                return finalColor;
            }
            ENDHLSL
        }
    }
    FallBack Off
}
