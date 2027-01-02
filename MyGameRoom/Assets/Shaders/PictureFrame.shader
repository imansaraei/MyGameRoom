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
        _FilterMode ("Photo Filter (0-8)", Float) = 0
        _MaterialMode ("Material Mode (0=Photo, 1=Oak)", Float) = 0
        _CornerRadius ("Corner Radius (Height Ratio)", Float) = 0
        _FrameAspect ("Frame Aspect (W/H)", Float) = 1.3333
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
            float4 _MainTex_TexelSize;

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _CropST;
                half4 _BaseColor;
                half4 _AmbientSpillColor;
                half _AmbilightGlow;
                half _HighlightAmount;
                half _FilterMode;
                half _MaterialMode;
                float _CornerRadius;
                float _FrameAspect;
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
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float3 positionOS : TEXCOORD3;
                float2 quadUv : TEXCOORD4;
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
                output.positionOS = input.positionOS.xyz;
                output.quadUv = input.uv;
                output.uv = input.uv * _CropST.xy + _CropST.zw;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                if (_CornerRadius > 0.0001)
                {
                    float aspect = max(_FrameAspect, 0.25);
                    float2 halfExtents = float2(aspect * 0.5, 0.5);
                    float2 p = (input.quadUv - 0.5) * float2(aspect, 1.0);
                    float r = clamp(_CornerRadius, 0.0, min(aspect * 0.45, 0.45));
                    float2 q = abs(p) - (halfExtents - r);
                    float sdf = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
                    if (sdf > 0.0) discard;
                }

                #if defined(HARD_OCCLUSION) || defined(SOFT_OCCLUSION)
                    const float4 depthSpace = mul(_EnvironmentDepthReprojectionMatrices[unity_StereoEyeIndex], float4(input.positionWS, 1.0));
                    const float2 depthUv = (depthSpace.xy / depthSpace.w + 1.0) * 0.5;
                    float linearSceneDepth = (1.0 / ((depthSpace.z / depthSpace.w) + _EnvironmentDepthZBufferParams.y)) * _EnvironmentDepthZBufferParams.x;
                    linearSceneDepth -= _EnvironmentDepthBias * linearSceneDepth * UNITY_NEAR_CLIP_VALUE;
                    if (CalculateEnvironmentDepthHardOcclusion(depthUv, linearSceneDepth) <= 0.01) discard;
                #endif

                half3 texCol = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).rgb * _BaseColor.rgb;
                if (_MaterialMode > 0.5h)
                {
                    // 1: Procedural Warm Oak Wood Grain (ONLY on Oak frame style)
                    float3 p = input.positionWS * float3(12.0, 12.0, 18.0);
                    float warp = sin(p.y * 1.9 + sin(p.x * 2.3) * 1.4) * 0.55;
                    float rings = sin((p.x * 2.8 + p.z * 1.6) * 6.5 + warp * 9.0 + sin(p.y * 14.0) * 0.8);
                    float grain = smoothstep(-0.7, 0.85, rings);
                    float fine = sin((p.x * 22.0 + p.y * 36.0) + warp * 4.0) * 0.5 + 0.5;
                    half3 darkOak = half3(0.32h, 0.20h, 0.10h);
                    half3 lightOak = half3(0.66h, 0.48h, 0.30h);
                    half3 wood = lerp(darkOak, lightOak, (half)(grain * 0.72 + fine * 0.28));
                    half3 N = normalize(input.normalWS);
                    half3 V = normalize(GetWorldSpaceViewDir(input.positionWS));
                    half satin = pow(saturate(dot(N, V)), 3.0h) * 0.08h + 0.94h;
                    texCol = wood * satin;
                }
                half luma = dot(texCol, half3(0.2126h, 0.7152h, 0.0722h));
                if (_FilterMode > 0.5h && _FilterMode < 1.5h)
                {
                    // 1: Vivid
                    texCol = saturate(lerp(luma.xxx, texCol, 1.32h));
                    texCol = saturate((texCol - 0.5h) * 1.12h + 0.5h);
                }
                else if (_FilterMode > 1.5h && _FilterMode < 2.5h)
                {
                    // 2: Warm film
                    texCol = saturate(texCol * half3(1.10h, 1.01h, 0.86h) + half3(0.025h, 0.012h, 0.0h));
                }
                else if (_FilterMode > 2.5h && _FilterMode < 3.5h)
                {
                    // 3: Cool cinema
                    texCol = saturate(texCol * half3(0.88h, 1.00h, 1.14h));
                }
                else if (_FilterMode > 3.5h && _FilterMode < 4.5h)
                {
                    // 4: High-contrast B&W
                    half bw = saturate((luma - 0.5h) * 1.16h + 0.5h);
                    texCol = bw.xxx;
                }
                else if (_FilterMode > 4.5h && _FilterMode < 5.5h)
                {
                    // 5: Sepia
                    texCol = saturate(half3(
                        dot(texCol, half3(0.393h, 0.769h, 0.189h)),
                        dot(texCol, half3(0.349h, 0.686h, 0.168h)),
                        dot(texCol, half3(0.272h, 0.534h, 0.131h))));
                }
                else if (_FilterMode > 5.5h && _FilterMode < 6.5h)
                {
                    // 6: Artistic Vaporwave Duotone (indigo shadows -> magenta mid -> cyan highlights)
                    half3 shadowCol = half3(0.11h, 0.08h, 0.34h);
                    half3 midCol = half3(0.95h, 0.24h, 0.66h);
                    half3 hiCol = half3(0.30h, 0.94h, 1.00h);
                    texCol = luma < 0.5h ? lerp(shadowCol, midCol, luma * 2.0h) : lerp(midCol, hiCol, (luma - 0.5h) * 2.0h);
                }
                else if (_FilterMode > 6.5h && _FilterMode < 7.5h)
                {
                    // 7: Matte Film Fade (lifted shadows, soft rolloff, gentle warm tint)
                    texCol = texCol * 0.84h + half3(0.085h, 0.075h, 0.068h);
                    texCol = saturate(lerp(luma.xxx, texCol, 0.78h));
                }
                else if (_FilterMode > 7.5h)
                {
                    // 8: Painting (F-011) — lightweight 4-quadrant 2x2 Kuwahara oil-brush filter
                    float2 ts = _MainTex_TexelSize.xy * 1.9;
                    half3 m0 = 0, m1 = 0, m2 = 0, m3 = 0;
                    half3 s0 = 0, s1 = 0, s2 = 0, s3 = 0;
                    UNITY_UNROLL
                    for (int dy = 0; dy < 2; dy++)
                    {
                        UNITY_UNROLL
                        for (int dx = 0; dx < 2; dx++)
                        {
                            half3 c0 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv + float2(-dx, -dy) * ts).rgb * _BaseColor.rgb;
                            half3 c1 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv + float2( dx, -dy) * ts).rgb * _BaseColor.rgb;
                            half3 c2 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv + float2(-dx,  dy) * ts).rgb * _BaseColor.rgb;
                            half3 c3 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv + float2( dx,  dy) * ts).rgb * _BaseColor.rgb;
                            m0 += c0; s0 += c0 * c0;
                            m1 += c1; s1 += c1 * c1;
                            m2 += c2; s2 += c2 * c2;
                            m3 += c3; s3 += c3 * c3;
                        }
                    }
                    m0 *= 0.25h; m1 *= 0.25h; m2 *= 0.25h; m3 *= 0.25h;
                    half v0 = dot(abs(s0 * 0.25h - m0 * m0), half3(0.33h, 0.33h, 0.33h));
                    half v1 = dot(abs(s1 * 0.25h - m1 * m1), half3(0.33h, 0.33h, 0.33h));
                    half v2 = dot(abs(s2 * 0.25h - m2 * m2), half3(0.33h, 0.33h, 0.33h));
                    half v3 = dot(abs(s3 * 0.25h - m3 * m3), half3(0.33h, 0.33h, 0.33h));
                    half3 paint = m0; half minV = v0;
                    if (v1 < minV) { minV = v1; paint = m1; }
                    if (v2 < minV) { minV = v2; paint = m2; }
                    if (v3 < minV) { paint = m3; }
                    // Subtle warm painterly saturation lift
                    half pLuma = dot(paint, half3(0.2126h, 0.7152h, 0.0722h));
                    texCol = saturate(lerp(pLuma.xxx, paint, 1.18h) * 1.03h);
                }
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
