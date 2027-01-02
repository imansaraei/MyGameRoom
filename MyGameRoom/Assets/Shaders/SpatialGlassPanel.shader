Shader "CineHDMI/SpatialGlassPanel"
{
    Properties
    {
        _GlassTint ("Clear Glass Tint", Color) = (0.94, 0.96, 1.0, 1.0)
        _EdgeTint ("Polished Edge Glint", Color) = (1.0, 1.0, 1.0, 1.0)
        _BaseOpacity ("Front Glass Opacity", Range(0.04, 0.50)) = 0.16
        _EdgeOpacity ("Edge Fresnel Opacity", Range(0.20, 0.95)) = 0.72
        _Roughness ("Glass Polish Roughness", Range(0.02, 0.40)) = 0.06
        _EnvironmentDepthBias ("Environment Depth Bias", Range(0.0, 0.25)) = 0.06
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent-20" }
        LOD 100
        Cull Back
        ZWrite Off
        ZTest LEqual
        Blend One OneMinusSrcAlpha, One OneMinusSrcAlpha

        Pass
        {
            Name "FluidGlassPanelForward"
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
                half _BaseOpacity;
                half _EdgeOpacity;
                half _Roughness;
                float _EnvironmentDepthBias;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float3 normalOS : TEXCOORD3;
                META_DEPTH_VERTEX_OUTPUT(4)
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
                output.uv = input.uv;
                output.normalOS = input.normalOS;
                META_DEPTH_INITIALIZE_VERTEX_OUTPUT(output, input.positionOS.xyz);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half3 N = normalize(input.normalWS);
                half3 V = normalize(GetWorldSpaceViewDir(input.positionWS));

                half fresnel = pow(1.0h - saturate(dot(N, V)), 2.5h);
                half sideFactor = saturate(1.0h - abs((half)input.normalOS.z));
                half faceFactor = 1.0h - sideFactor;

                // Dual studio specular highlights for crisp Fluid Glass sheen
                half3 L1 = normalize(half3(-0.32h, 0.85h, -0.42h));
                half3 L2 = normalize(half3(0.45h, -0.35h, -0.82h));
                half3 H1 = normalize(L1 + V);
                half3 H2 = normalize(L2 + V);

                half shininess = lerp(240.0h, 28.0h, _Roughness);
                half spec1 = pow(saturate(dot(N, H1)), shininess) * 1.05h;
                half spec2 = pow(saturate(dot(N, H2)), shininess * 0.55h) * 0.35h;
                half spec = spec1 + spec2;

                // F-005: Apple visionOS frosted glass panel — crisp bevel, subtle frost grain,
                // balanced dark-neutral readability scrim so text stays razor-sharp in bright & dark rooms.
                float2 edgeDist = min(input.uv, 1.0 - input.uv);
                float minEdge = min(edgeDist.x, edgeDist.y);

                // Subtle static frost micro-grain (zero cost, breaks up banding)
                float grain = frac(sin(dot(floor(input.uv * 420.0), float2(12.9898, 78.233))) * 43758.5453) - 0.5;
                half frost = (half)grain * 0.018h;

                half diagSheen = saturate(input.uv.y * 0.62h + (1.0h - input.uv.x) * 0.38h);
                half sheenBand = smoothstep(0.42h, 0.99h, diagSheen) * 0.16h;
                half innerSoftDepth = smoothstep(0.0, 0.22, minEdge);

                // VisionOS top-weighted specular hairline + outer separation contour
                half topBias = lerp(0.42h, 1.35h, input.uv.y);
                half whiteInnerRim = smoothstep(0.015, 0.0020, minEdge) * smoothstep(0.0002, 0.0028, minEdge) * faceFactor * topBias;
                half outerContour = smoothstep(0.0055, 0.0, minEdge) * faceFactor;

                // Subtle prismatic dispersion whisper on the polished 1.0 cm chamfer edge
                half3 prism = lerp(half3(0.84h, 0.80h, 0.98h), half3(0.76h, 0.95h, 0.92h), input.uv.x);
                half edgePrismMask = smoothstep(0.022, 0.0, minEdge) * 0.22h;

                // Cool slate-frost body ensures crisp contrast for light & muted controls over sunlit walls
                half3 frostBody = lerp(half3(0.11h, 0.125h, 0.165h), _GlassTint.rgb * 0.38h, 0.32h + sheenBand);
                half3 faceRgb = frostBody * (0.94h + innerSoftDepth * 0.12h + frost)
                              + _EdgeTint.rgb * (whiteInnerRim * 0.88h + fresnel * 0.14h)
                              + prism * (edgePrismMask * sideFactor);

                half3 edgeBase = lerp(_GlassTint.rgb * 0.82h, prism, 0.28h);
                half3 edgeRgb = edgeBase * (0.68h + 0.30h * fresnel) + _EdgeTint.rgb * spec * 1.15h;

                half faceAlpha = saturate(max(_BaseOpacity, 0.56h) + sheenBand * 0.18h + fresnel * 0.16h + whiteInnerRim * 0.42h);
                half3 contourRgb = half3(0.04h, 0.05h, 0.08h);
                half contourA = outerContour * 0.28h;

                half edgeAlpha = saturate(lerp(0.54h, max(_EdgeOpacity, 0.80h), saturate(fresnel * 0.78h + sideFactor * 0.50h)) + spec * 0.55h);
                half alpha = saturate(lerp(faceAlpha, edgeAlpha, sideFactor) + contourA);

                half3 rgb = lerp(faceRgb * faceAlpha, edgeRgb * edgeAlpha, sideFactor)
                          + contourRgb * contourA
                          + spec * 0.38h * _EdgeTint.rgb;

                half4 finalColor = half4(rgb, alpha);
                META_DEPTH_OCCLUDE_OUTPUT_PREMULTIPLY(input, finalColor, _EnvironmentDepthBias);
                if (finalColor.a <= 0.004h) discard;
                return finalColor;
            }
            ENDHLSL
        }
    }
    FallBack Off
}
