// Stage2 Z6 용암 (반실사 카툰풍): 월드 좌표 노이즈 두 겹이 천천히 흐르고, 색을 몇 단계로 끊어 굳은 껍질(어두움)·녹은 부분(주황)·뜨거운 줄기(노랑)를 나눈다.
// 빛을 받지 않고 스스로 빛난다(Unlit). 안개 지원. 깊이·노멀 패스 포함(SSAO 등).
// 2026-12-05 3차: 더 붉게 (녹은 색 진한 빨강, 뜨거운 색 주황, 거품 반짝임도 주황).
// 2026-12-04 2차: 껍질이 검게 보임 → 식어 가는 붉은 돌(약한 발광) + 빛나는 균열, 거품 테두리 어두운 주황, 색 경계 살짝 부드럽게.
// 2026-12-04: 끓는 모습 — 칸(셀)마다 거품이 부풀다(밝은 속·어두운 테두리·반짝임) 터지며 고리가 번진다.
Shader "VAROGO/Lava"
{
    Properties
    {
        _CrustColor ("굳은 껍질 색", Color) = (0.38, 0.05, 0.03, 1)
        _CrustGlow ("껍질 발광 세기", Range(0, 2)) = 0.55
        _CrackScale ("균열 칸 크기 (값이 클수록 잘다)", Float) = 0.9
        _CrackWidth ("균열 굵기", Range(0, 0.3)) = 0.09
        _Softness ("색 경계 부드러움", Range(0, 0.5)) = 0.18
        _MidColor ("녹은 색", Color) = (0.85, 0.10, 0.02, 1)
        _HotColor ("뜨거운 색", Color) = (1.0, 0.42, 0.08, 1)
        _Glow ("발광 세기", Range(0, 6)) = 2.2
        _Scale ("무늬 크기 (값이 작을수록 크게)", Float) = 0.16
        _FlowSpeed ("흐름 속도 (x, z)", Vector) = (0.035, 0.09, 0, 0)
        _Steps ("색 단계 수", Range(2, 6)) = 4
        _Crust ("껍질 비율", Range(0, 1)) = 0.42
        _PulseSpeed ("맥동 빠르기", Float) = 0.7
        _PulseAmount ("맥동 세기", Range(0, 0.5)) = 0.16
        _BubbleScale ("거품 칸 크기 (값이 클수록 작고 많다)", Float) = 0.4
        _BubbleSpeed ("거품 주기 빠르기", Float) = 0.55
        _BubbleAmount ("거품 있는 칸 비율", Range(0, 1)) = 0.35
        _BubbleSize ("거품 최대 크기 (칸 대비)", Range(0.1, 0.45)) = 0.32
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _CrustColor, _MidColor, _HotColor;
            half _Glow, _Steps, _Crust, _PulseSpeed, _PulseAmount, _CrustGlow, _CrackWidth, _Softness;
            float _CrackScale;
            float _Scale, _BubbleScale, _BubbleSpeed, _BubbleAmount, _BubbleSize;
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

        // 균열: 셀(보로노이) 경계까지 거리 (0 = 경계 위)
        float CellEdge(float2 p)
        {
            float2 i = floor(p), f = frac(p);
            float d1 = 8, d2 = 8;
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                float2 g = float2(x, y);
                float2 o = float2(Hash(i + g), Hash(i + g + 19.1)) * 0.8 + 0.1;
                float d = length(g + o - f);
                if (d < d1) { d2 = d1; d1 = d; } else if (d < d2) d2 = d;
            }
            return d2 - d1;
        }

        // 거품: 칸마다 하나. x=몸통(0~1), y=테두리, z=반짝임, w=터지는 고리
        float4 Bubble(float2 p, float t)
        {
            float2 cell = floor(p), f = frac(p) - 0.5;
            float h1 = Hash(cell), h2 = Hash(cell + 17.3), h3 = Hash(cell + 41.9);
            if (h1 > _BubbleAmount) return 0;
            float2 c = (float2(h2, h3) - 0.5) * (1.0 - 2.0 * _BubbleSize) * 0.9; // 칸 안에서 위치
            float ph = frac(t * _BubbleSpeed * (0.6 + 0.8 * h2) + h3);           // 0 → 부풂 → 0.82 터짐 → 1
            float d = length(f - c);
            float4 o = 0;
            if (ph < 0.82)
            {
                float r = _BubbleSize * smoothstep(0.0, 0.75, ph);
                float aa = 0.02;
                o.x = 1.0 - smoothstep(r - aa, r, d);
                o.y = o.x * smoothstep(r * 0.72, r * 0.86, d);
                o.z = 1.0 - smoothstep(r * 0.16, r * 0.24, length(f - c - float2(-0.35, 0.35) * r));
                o.z *= o.x;
            }
            else
            {
                float k = (ph - 0.82) / 0.18;
                float rr = _BubbleSize * (1.0 + k * 0.45);
                o.w = (1.0 - smoothstep(0.0, 0.035, abs(d - rr))) * (1.0 - k);
            }
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma editor_sync_compilation // 에디터에서 처음 그릴 때 뒤에서 컴파일하느라 잠깐 검게 보이는 것 방지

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
                // 녹은 부분: 단계로 끊되 경계만 살짝 부드럽게
                float k = saturate((h - _Crust) / max(0.001, 1.0 - _Crust)) * (steps - 1.0);
                float kf = floor(k);
                k = (kf + smoothstep(0.5 - _Softness, 0.5 + _Softness, k - kf)) / (steps - 1.0);
                half3 molten = lerp(_MidColor.rgb, _HotColor.rgb, saturate(k) * saturate(k)) * _Glow; // 3차: 더 붉게 (뜨거운 색은 가장 높은 곳에만)
                // 굳은 껍질: 식어 가는 붉은 돌 (약하게 빛남) + 녹은 쪽에 가까울수록 달아오름 + 빛나는 균열
                float warm = saturate(h / max(0.001, _Crust));
                half3 crust = _CrustColor.rgb * (0.75 + 0.5 * warm) * (1.0 + _CrustGlow);
                crust = lerp(crust, _MidColor.rgb * _Glow * 0.55, smoothstep(0.6, 1.0, warm) * 0.6);
                float edge = CellEdge(i.positionWS.xz * _CrackScale + a * 0.6);
                float crack = 1.0 - smoothstep(_CrackWidth * 0.5, _CrackWidth, edge);
                crack *= 0.65 + 0.35 * sin(t * _PulseSpeed * 2.0 + a * 9.0);
                crust = lerp(crust, _MidColor.rgb * _Glow * 0.9, crack);
                // 껍질 ↔ 녹은 부분 경계도 부드럽게
                half3 col = lerp(crust, molten, smoothstep(_Crust - 0.03, _Crust + 0.03, h));
                // 끓는 거품 (두 크기)
                float4 bb = Bubble(i.positionWS.xz * _BubbleScale, t);
                float4 bs = Bubble(i.positionWS.xz * _BubbleScale * 2.1 + 31.7, t * 1.35) * float4(0.8, 0.6, 0.0, 0.5);
                // 거품은 녹은 곳에서만 (굳은 껍질 위에는 드물게)
                float4 bub = max(bb, bs) * smoothstep(_Crust - 0.12, _Crust + 0.06, h);
                half3 hot = _HotColor.rgb * _Glow;
                half3 body = lerp(hot, _MidColor.rgb * _Glow, saturate(bub.y * 1.5));
                col = lerp(col, body, bub.x);
                col = lerp(col, _MidColor.rgb * _Glow * 0.6, bub.y * 0.8); // 테두리: 어두운 주황 (검정 아님)
                col = lerp(col, lerp(_HotColor.rgb, half3(1.0, 0.75, 0.45), 0.4) * _Glow, bub.z);
                col += hot * bub.w * 0.6;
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
