// Stage2 Z6 용암 (반실사 카툰풍): 월드 좌표 노이즈 두 겹이 천천히 흐르고, 색을 몇 단계로 끊어 굳은 껍질(어두움)·녹은 부분(주황)·뜨거운 줄기(노랑)를 나눈다.
// 빛을 받지 않고 스스로 빛난다(Unlit). 안개 지원. 깊이·노멀 패스 포함(SSAO 등).
Shader "VAROGO/Lava"
{
    Properties
    {
        _CrustColor ("굳은 껍질 색", Color) = (0.16, 0.03, 0.02, 1)
        _MidColor ("녹은 색", Color) = (0.95, 0.24, 0.03, 1)
        _HotColor ("뜨거운 색", Color) = (1.0, 0.8, 0.28, 1)
        _Glow ("발광 세기", Range(0, 6)) = 2.2
        _Scale ("무늬 크기 (값이 작을수록 크게)", Float) = 0.16
        _FlowSpeed ("흐름 속도 (x, z)", Vector) = (0.035, 0.09, 0, 0)
        _Steps ("색 단계 수", Range(2, 6)) = 4
        _Crust ("껍질 비율", Range(0, 1)) = 0.42
        _PulseSpeed ("맥동 빠르기", Float) = 0.7
        _PulseAmount ("맥동 세기", Range(0, 0.5)) = 0.12
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _CrustColor, _MidColor, _HotColor;
            half _Glow, _Steps, _Crust, _PulseSpeed, _PulseAmount;
            float _Scale;
            float4 _FlowSpeed;
        CBUFFER_END

        float Hash(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
        float Noise(float2 p)
        {
            float2 i = floor(p), f = frac(p);
            float2 u = f * f * (3.0 - 2.0 * f);
            return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), u.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), u.x), u.y);
        }
        float Fbm(float2 p) { return Noise(p) * 0.55 + Noise(p * 2.03 + 7.1) * 0.3 + Noise(p * 4.07 + 3.7) * 0.15; }
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half fog : TEXCOORD1; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float t = _Time.y;
                float2 uv = i.positionWS.xz * _Scale;
                float a = Fbm(uv + t * _FlowSpeed.xy);
                float b = Fbm(uv * 1.7 - t * _FlowSpeed.yx * 0.8 + a * 1.6);
                float h = saturate(b * 1.15 - 0.08 + sin(t * _PulseSpeed + a * 6.2831) * _PulseAmount);
                // 카툰 단계: 껍질 / 녹은 부분 / 뜨거운 줄기
                float steps = max(2.0, _Steps);
                float q = floor(h * steps) / (steps - 1.0);
                half3 col;
                if (h < _Crust) col = _CrustColor.rgb * (0.7 + 0.6 * q);
                else
                {
                    float k = saturate((h - _Crust) / max(0.001, 1.0 - _Crust));
                    k = floor(k * (steps - 1.0) + 0.5) / (steps - 1.0);
                    col = lerp(_MidColor.rgb, _HotColor.rgb, k) * _Glow;
                }
                col = MixFog(col, i.fog);
                return half4(col, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings Vert(Attributes v) { Varyings o; o.positionCS = TransformObjectToHClip(v.positionOS.xyz); return o; }
            half Frag(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; };
            Varyings Vert(Attributes v) { Varyings o; o.positionCS = TransformObjectToHClip(v.positionOS.xyz); o.normalWS = TransformObjectToWorldNormal(v.normalOS); return o; }
            half4 Frag(Varyings i) : SV_Target { return half4(NormalizeNormalPerPixel(i.normalWS), 0); }
            ENDHLSL
        }
    }
    FallBack Off
}
