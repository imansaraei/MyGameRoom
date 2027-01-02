Shader "CineHDMI/AmbilightScreenOccluded"
{
    Properties
    {
        _MainTex ("Video Texture", 2D) = "black" {}
        _FlipY ("Flip Y (1 = UVC top-down)", Float) = 0.0
        _UvcYuy2SwapUV ("YUY2 Format (0=YUYV, 1=UYVY)", Float) = 0.0
        _Brightness ("Brightness", Range(0.2, 1.5)) = 1.0
        _Sharpness ("Contrast Sharpening", Range(0.0, 1.0)) = 0.62
        _EnvironmentDepthBias ("Environment Depth Bias", Range(0.0, 0.25)) = 0.06
        _CornerRadius ("Corner Radius (Height Fraction)", Range(0.0, 0.12)) = 0.018
        _ScreenAspect ("Screen Aspect", Float) = 1.777778
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 100
        Cull Off
        ZWrite On
        ZTest LEqual
        // Premultiplied alpha blending against transparent Passthrough background
        Blend One OneMinusSrcAlpha, One OneMinusSrcAlpha

        Pass
        {
            Name "OccludedScreenForward"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ HARD_OCCLUSION SOFT_OCCLUSION
            #pragma multi_compile _ UVC_YUY2_PACKED
            #pragma multi_compile _ LIGHTWEIGHT_SCREEN

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.meta.xr.sdk.core/Shaders/EnvironmentDepth/URP/EnvironmentOcclusionURP.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float4 _MainTex_TexelSize;

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float _FlipY;
                float _UvcYuy2SwapUV;
                float _Brightness;
                float _Sharpness;
                float _EnvironmentDepthBias;
                float _CornerRadius;
                float _ScreenAspect;
            CBUFFER_END

            half3 DecodeYuvToLinearRgb(half y, half u, half v)
            {
                // BT.709 limited-range YUV (standard HDMI / PS5) -> sRGB -> linear
                half yAdj = (y - 0.062745h) * 1.164384h;
                half uAdj = u - 0.501961h;
                half vAdj = v - 0.501961h;
                half3 srgb = saturate(half3(
                    yAdj + 1.792741h * vAdj,
                    yAdj - 0.213249h * uAdj - 0.532909h * vAdj,
                    yAdj + 2.112402h * uAdj));
                // Fast accurate sRGB -> Linear (matches Unity Linear color space)
                return srgb * (srgb * (srgb * 0.305306011h + 0.682171111h) + 0.012522878h);
            }

            half3 SampleVideo(float2 uv)
            {
                #if defined(UVC_YUY2_PACKED)
                    float2 clamped = saturate(uv);
                    float pairW = max(_MainTex_TexelSize.z, 1.0);
                    float px = clamped.x * (pairW * 2.0) - 0.5;
                    float pairIdx = floor(max(px, 0.0) * 0.5);
                    float maxPair = pairW - 1.0;
                    float uCoord = (clamp(pairIdx, 0.0, maxPair) + 0.5) * _MainTex_TexelSize.x;
                    half4 packed0 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, float2(uCoord, clamped.y));

                    half y0 = (_UvcYuy2SwapUV > 0.5) ? packed0.g : packed0.r;
                    half u0 = (_UvcYuy2SwapUV > 0.5) ? packed0.r : packed0.g;
                    half y1 = (_UvcYuy2SwapUV > 0.5) ? packed0.a : packed0.b;
                    half v0 = (_UvcYuy2SwapUV > 0.5) ? packed0.b : packed0.a;

                    float fracInPair = frac(max(px, 0.0) * 0.5) * 2.0; // 0..2
                    if (fracInPair <= 1.0)
                    {
                        return lerp(DecodeYuvToLinearRgb(y0, u0, v0), DecodeYuvToLinearRgb(y1, u0, v0), (half)fracInPair);
                    }
                    else
                    {
                        float uNext = (clamp(pairIdx + 1.0, 0.0, maxPair) + 0.5) * _MainTex_TexelSize.x;
                        half4 packed1 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, float2(uNext, clamped.y));
                        half ny0 = (_UvcYuy2SwapUV > 0.5) ? packed1.g : packed1.r;
                        half nu0 = (_UvcYuy2SwapUV > 0.5) ? packed1.r : packed1.g;
                        half nv0 = (_UvcYuy2SwapUV > 0.5) ? packed1.b : packed1.a;
                        return lerp(DecodeYuvToLinearRgb(y1, u0, v0), DecodeYuvToLinearRgb(ny0, nu0, nv0), (half)(fracInPair - 1.0));
                    }
                #else
                    return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv).rgb;
                #endif
            }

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
                META_DEPTH_VERTEX_OUTPUT(1)
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                META_DEPTH_INITIALIZE_VERTEX_OUTPUT(output, input.positionOS.xyz);
                return output;
            }

            half3 SampleCatmullRom5Tap(float2 uv, float2 texSize, float2 texel)
            {
                float2 samplePos = uv * texSize;
                float2 texPos1 = floor(samplePos - 0.5) + 0.5;
                float2 f = samplePos - texPos1;
                float2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f));
                float2 w1 = 1.0 + f * f * (-2.5 + 1.5 * f);
                float2 w2 = f * (0.5 + f * (2.0 - 1.5 * f));
                float2 w3 = f * f * (-0.5 + 0.5 * f);

                float2 w12 = w1 + w2;
                float2 offset12 = w2 / max(w12, 1e-5);

                float2 texPos0 = (texPos1 - 1.0) * texel;
                float2 texPos3 = (texPos1 + 2.0) * texel;
                float2 texPos12 = (texPos1 + offset12) * texel;

                half3 result = 0;
                result += SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, float2(texPos12.x, texPos0.y)).rgb * (w12.x * w0.y);
                result += SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, float2(texPos0.x,  texPos12.y)).rgb * (w0.x * w12.y);
                result += SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, float2(texPos12.x, texPos12.y)).rgb * (w12.x * w12.y);
                result += SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, float2(texPos3.x,  texPos12.y)).rgb * (w3.x * w12.y);
                result += SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, float2(texPos12.x, texPos3.y)).rgb * (w12.x * w3.y);

                half weightSum = (w12.x * w0.y) + (w0.x * w12.y) + (w12.x * w12.y) + (w3.x * w12.y) + (w12.x * w3.y);
                return max(0.0h, result / max(weightSum, 1e-4h));
            }

            half3 SampleSupersampledTight(float2 uv, float2 dx, float2 dy)
            {
                float2 o1 = 0.10 * dx + 0.28 * dy;
                float2 o2 = 0.28 * dx - 0.10 * dy;
                half3 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv + o1).rgb;
                c += SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv - o1).rgb;
                c += SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv + o2).rgb;
                c += SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv - o2).rgb;
                return c * 0.25h;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 uv = input.uv;
                if (_FlipY > 0.5)
                {
                    uv.y = 1.0 - uv.y;
                }

                half3 center;
                #if defined(LIGHTWEIGHT_SCREEN) || defined(UVC_YUY2_PACKED)
                    #if defined(LIGHTWEIGHT_SCREEN)
                        center = SampleVideo(uv);
                    #else
                        float2 fullTexel = float2(_MainTex_TexelSize.x * 0.5, _MainTex_TexelSize.y);
                        center = SampleVideo(uv);
                        if (_Sharpness > 0.001)
                        {
                            half3 n = SampleVideo(uv + float2(0.0, fullTexel.y));
                            half3 s = SampleVideo(uv - float2(0.0, fullTexel.y));
                            half3 e = SampleVideo(uv + float2(fullTexel.x, 0.0));
                            half3 w = SampleVideo(uv - float2(fullTexel.x, 0.0));
                            half3 minCol = min(center, min(min(n, s), min(e, w)));
                            half3 maxCol = max(center, max(max(n, s), max(e, w)));
                            half3 lumW = half3(0.299h, 0.587h, 0.114h);
                            half contrast = dot(maxCol - minCol, lumW);
                            half weight = -(_Sharpness * 0.34h) * saturate(1.0h - contrast * 0.35h);
                            half3 sharp = (center + (n + s + e + w) * weight) / (1.0h + 4.0h * weight);
                            center = clamp(sharp, minCol, maxCol);
                        }
                    #endif
                #else
                    float2 dx = ddx(uv);
                    float2 dy = ddy(uv);
                    float2 texel = _MainTex_TexelSize.xy;
                    float2 texSize = _MainTex_TexelSize.zw;

                    float footprint = max(length(dx / max(texel, 1e-6)), length(dy / max(texel, 1e-6)));
                    center = footprint <= 1.25
                        ? SampleCatmullRom5Tap(uv, texSize, texel)
                        : SampleSupersampledTight(uv, dx, dy);

                    if (_Sharpness > 0.001)
                    {
                        half3 n = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv + float2(0.0, texel.y)).rgb;
                        half3 s = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv - float2(0.0, texel.y)).rgb;
                        half3 e = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv + float2(texel.x, 0.0)).rgb;
                        half3 w = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv - float2(texel.x, 0.0)).rgb;

                        half3 minCol = min(center, min(min(n, s), min(e, w)));
                        half3 maxCol = max(center, max(max(n, s), max(e, w)));
                        half3 lumW = half3(0.299h, 0.587h, 0.114h);
                        half contrast = dot(maxCol - minCol, lumW);
                        half weight = -(_Sharpness * 0.36h) * saturate(1.0h - contrast * 0.35h);
                        half3 sharp = (center + (n + s + e + w) * weight) / (1.0h + 4.0h * weight);
                        center = clamp(sharp, minCol, maxCol);
                    }
                #endif

                // Aspect-correct anti-aliased rounded-rectangle SDF clip for frameless glass panel
                float2 halfExtents = float2(_ScreenAspect * 0.5, 0.5);
                float2 p = (input.uv - 0.5) * float2(_ScreenAspect, 1.0);
                float r = clamp(_CornerRadius, 0.0, 0.12);
                float2 q = abs(p) - (halfExtents - r);
                float sdf = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
                float aa = max(fwidth(sdf), 0.0004);
                half cornerAlpha = (half)saturate(0.5 - sdf / aa);
                if (cornerAlpha <= 0.004h) discard;

                // Whisper-subtle optical glass front-edge rim sheen along the rounded perimeter
                half rimGlint = smoothstep(-0.004, -0.0005, sdf) * 0.12h;
                center += half3(0.78h, 0.90h, 1.0h) * rimGlint;

                half4 finalColor = half4(center * _Brightness * cornerAlpha, cornerAlpha);
                META_DEPTH_OCCLUDE_OUTPUT_PREMULTIPLY(input, finalColor, _EnvironmentDepthBias);
                if (finalColor.a <= 0.004h) discard;
                return finalColor;
            }
            ENDHLSL
        }
    }
    FallBack Off
}
