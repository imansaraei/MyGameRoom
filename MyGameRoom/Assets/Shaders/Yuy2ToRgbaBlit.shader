Shader "MyCave/Yuy2ToRgbaBlit"
{
    Properties
    {
        _MainTex ("Packed YUY2 Texture", 2D) = "black" {}
        _UvcYuy2SwapUV ("0=YUYV, 1=UYVY", Float) = 0.0
        _FlipY ("Flip Y", Float) = 0.0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float4 _MainTex_TexelSize;

            CBUFFER_START(UnityPerMaterial)
                float _UvcYuy2SwapUV;
                float _FlipY;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                return o;
            }

            half3 DecodeYuvSrgb(half y, half u, half v)
            {
                half yAdj = (y - 0.062745h) * 1.164384h;
                half uAdj = u - 0.501961h;
                half vAdj = v - 0.501961h;
                return saturate(half3(
                    yAdj + 1.792741h * vAdj,
                    yAdj - 0.213249h * uAdj - 0.532909h * vAdj,
                    yAdj + 2.112402h * uAdj));
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 uv = saturate(i.uv);
                if (_FlipY > 0.5) uv.y = 1.0 - uv.y;

                float pairW = max(_MainTex_TexelSize.z, 1.0);
                float maxPair = pairW - 1.0;
                float px = uv.x * (pairW * 2.0) - 0.5;
                float pairIdx = clamp(floor(max(px, 0.0) * 0.5), 0.0, maxPair);
                float uCoord = (pairIdx + 0.5) * _MainTex_TexelSize.x;
                half4 p0 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, float2(uCoord, uv.y));

                half y0 = (_UvcYuy2SwapUV > 0.5) ? p0.g : p0.r;
                half u0 = (_UvcYuy2SwapUV > 0.5) ? p0.r : p0.g;
                half y1 = (_UvcYuy2SwapUV > 0.5) ? p0.a : p0.b;
                half v0 = (_UvcYuy2SwapUV > 0.5) ? p0.b : p0.a;

                float fracInPair = frac(max(px, 0.0) * 0.5);
                half y, u, v;
                if (fracInPair < 0.5)
                {
                    y = y0;
                    u = u0;
                    v = v0;
                }
                else
                {
                    // Smooth 4:2:2 chroma interpolation on odd pixels prevents 2-px color fringes on fine text
                    float uNext = (clamp(pairIdx + 1.0, 0.0, maxPair) + 0.5) * _MainTex_TexelSize.x;
                    half4 p1 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, float2(uNext, uv.y));
                    half u1 = (_UvcYuy2SwapUV > 0.5) ? p1.r : p1.g;
                    half v1 = (_UvcYuy2SwapUV > 0.5) ? p1.b : p1.a;
                    y = y1;
                    u = lerp(u0, u1, 0.5h);
                    v = lerp(v0, v1, 0.5h);
                }

                half3 srgb = DecodeYuvSrgb(y, u, v);
                half3 lin = srgb * (srgb * (srgb * 0.305306011h + 0.682171111h) + 0.012522878h);
                return half4(lin, 1.0h);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
