// Stage2 Z8 둘레 선돌 → 마법의 돌 빛줄기 (2026-12-10 팀 피드백: 빛 연출 퀄리티).
// 가산(Additive)·HDR이라 Bloom에 번진다. LineRenderer(textureMode Stretch: uv.x = 길이 0..1, uv.y = 폭 0..1)와 섬광 사각형(_Radial = 1) 겸용.
// 정점 색(LineRenderer 색) × _Color × _Intensity, 정점 알파는 밝기 배율(페이드)로 쓴다.
Shader "VAROGO/Beam"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (1, 1, 1, 1)
        _Intensity ("Intensity", Float) = 4
        _Softness ("Edge Softness (power)", Range(0.3, 8)) = 1.6
        _FlowTiling ("Flow Tiling (along beam)", Float) = 5
        _FlowSpeed ("Flow Speed", Float) = 2.5
        _FlowAmount ("Flow Amount", Range(0, 1)) = 0.35
        _HeadBoost ("Head Boost (end of beam)", Float) = 1.2
        _Radial ("Radial Flare (0 = beam, 1 = flare quad)", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+10" "IgnoreProjector"="True" }
        Pass
        {
            Name "Beam"
            Tags { "LightMode"="UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Intensity, _Softness, _FlowTiling, _FlowSpeed, _FlowAmount, _HeadBoost, _Radial;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half shape;
                if (_Radial > 0.5)
                {
                    // 둥근 섬광 + 가는 십자 빛살
                    float2 d = i.uv * 2.0 - 1.0;
                    float r = saturate(1.0 - length(d));
                    float star = saturate(1.0 - abs(d.x) * 10.0) * saturate(1.0 - abs(d.y)) + saturate(1.0 - abs(d.y) * 10.0) * saturate(1.0 - abs(d.x));
                    shape = pow(r, _Softness) + star * 0.45 * r;
                }
                else
                {
                    // 폭 방향 부드러운 가장자리 × 길이 방향으로 흐르는 무늬 × 끝(닿는 쪽) 밝게
                    float across = saturate(1.0 - abs(i.uv.y * 2.0 - 1.0));
                    float u = i.uv.x * _FlowTiling - _Time.y * _FlowSpeed;
                    float flow = 0.5 + 0.5 * (0.6 * sin(u * 6.2832) + 0.4 * sin(u * 15.7 + 1.7));
                    float head = 1.0 + _HeadBoost * smoothstep(0.88, 1.0, i.uv.x);
                    float tail = smoothstep(0.0, 0.04, i.uv.x); // 시작점은 섬광이 덮으므로 살짝 흐리게
                    shape = pow(across, _Softness) * lerp(1.0, flow, _FlowAmount) * head * tail;
                }
                half3 c = _Color.rgb * i.color.rgb * (_Intensity * shape * i.color.a);
                return half4(c, 0);
            }
            ENDHLSL
        }
    }
}
