Shader "CineHDMI/WallReticle"
{
    Properties
    {
        _Color ("Reticle Color", Color) = (0.14, 0.88, 0.98, 0.95)
        _PulseSpeed ("Pulse Speed", Range(0.5, 8.0)) = 3.2
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+20" }
        LOD 100
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            Name "WallReticleForward"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _PulseSpeed;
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
                output.uv = input.uv;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 p = input.uv - 0.5;
                float2 ap = abs(p);
                float r = length(p);
                float pulse = 0.88 + 0.12 * sin(_Time.y * _PulseSpeed);

                // Soft outer translucent circular halo
                float halo = smoothstep(0.49, 0.12, r) * 0.14;

                // Crisp concentric target ring
                float ringRadius = 0.25 * pulse;
                float ring = 1.0 - smoothstep(0.010, 0.022, abs(r - ringRadius));

                // Soft glowing center dot
                float dotMask = 1.0 - smoothstep(0.032, 0.056, r);

                // Four clean corner brackets
                float bx = 0.43;
                float len = 0.12;
                float thick = 0.018;
                float horizBar = step(abs(ap.y - bx), thick) * step(bx - len, ap.x) * step(ap.x, bx + thick);
                float vertBar  = step(abs(ap.x - bx), thick) * step(bx - len, ap.y) * step(ap.y, bx + thick);
                float brackets = max(horizBar, vertBar);

                half alpha = saturate(halo + ring * 0.90 + dotMask * 0.95 + brackets * 0.92) * _Color.a;
                if (alpha <= 0.004) discard;

                half3 rgb = lerp(_Color.rgb, half3(1.0, 1.0, 1.0), dotMask * 0.45 + ring * 0.18);
                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
