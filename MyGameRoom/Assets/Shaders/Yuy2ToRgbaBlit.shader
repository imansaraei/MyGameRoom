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
                float px = uv.x * (pairW * 2.0) - 0.5;
                float pairIdx = clamp(floor(max(px, 0.0) * 0.5), 0.0, pairW - 1.0);
                float uCoord = (pairIdx + 0.5) * _MainTex_TexelSize.x;
                half4 p = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, float2(uCoord, uv.y));
                half y0 = (_UvcYuy2SwapUV > 0.5) ? p.g : p.r;
                half u0 = (_UvcYuy2SwapUV > 0.5) ? p.r : p.g;
                half y1 = (_UvcYuy2SwapUV > 0.5) ? p.a : p.b;
                half v0 = (_UvcYuy2SwapUV > 0.5) ? p.b : p.a;
                half y = (frac(max(px, 0.0) * 0.5) < 0.5) ? y0 : y1;
                half3 srgb = DecodeYuvSrgb(y, u0, v0);
                half3 lin = srgb * (srgb * (srgb * 0.305306011h + 0.682171111h) + 0.012522878h);
                return half4(lin, 1.0h);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
