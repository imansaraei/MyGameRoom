Shader "CineHDMI/TestPatternVideo"
{
    Properties
    {
        _Speed ("Animation Speed", Float) = 0.35
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        LOD 100

        Pass
        {
            Name "TestPattern"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Speed;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            float3 HsvToRgb(float3 c)
            {
                float4 K = float4(1.0, 2.0 / 3.0, 1.0 / 3.0, 3.0);
                float3 p = abs(frac(c.xxx + K.xyz) * 6.0 - K.www);
                return c.z * lerp(K.xxx, clamp(p - K.xxx, 0.0, 1.0), c.y);
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 uv = input.uv;
                float t = _Time.y * _Speed;

                // Dark cinema center with vibrant cycling perimeter (great for Ambilight later)
                float edgeDist = min(min(uv.x, 1.0 - uv.x), min(uv.y, 1.0 - uv.y));
                float borderMask = smoothstep(0.18, 0.0, edgeDist);
                float angleHue = frac(atan2(uv.y - 0.5, uv.x - 0.5) / 6.2831853 + t);
                float3 neonBorder = HsvToRgb(float3(angleHue, 0.95, 1.0));

                // SMPTE-inspired color bars inside center region
                float barIdx = floor(uv.x * 7.0);
                float3 barColor = float3(0.85, 0.85, 0.85);
                if (barIdx == 1.0) barColor = float3(0.95, 0.85, 0.12);
                else if (barIdx == 2.0) barColor = float3(0.10, 0.88, 0.92);
                else if (barIdx == 3.0) barColor = float3(0.12, 0.85, 0.25);
                else if (barIdx == 4.0) barColor = float3(0.90, 0.18, 0.85);
                else if (barIdx == 5.0) barColor = float3(0.95, 0.16, 0.18);
                else if (barIdx == 6.0) barColor = float3(0.12, 0.35, 0.98);

                float midBand = smoothstep(0.24, 0.26, uv.y) * smoothstep(0.76, 0.74, uv.y);
                float3 color = lerp(float3(0.06, 0.07, 0.10), barColor * 0.75, midBand);

                // Moving horizontal scan marker to verify smooth 60/90 Hz playback
                float scanX = frac(t * 0.8);
                float scanLine = exp(-abs(uv.x - scanX) * 65.0);
                color += float3(1.0, 1.0, 1.0) * scanLine * 0.55;

                // Subtle 16:9 alignment grid
                float gx = smoothstep(0.008, 0.0, abs(frac(uv.x * 16.0) - 0.5));
                float gy = smoothstep(0.012, 0.0, abs(frac(uv.y * 9.0) - 0.5));
                color = lerp(color, color + 0.12, max(gx, gy) * 0.35);

                // Blend neon border
                color = lerp(color, neonBorder, borderMask);

                return half4(color, 1.0);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
