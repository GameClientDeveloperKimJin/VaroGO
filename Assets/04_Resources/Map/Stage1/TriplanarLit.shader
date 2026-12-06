// 상자·원기둥 같은 기본 도형에 월드 기준으로 텍스처를 입힌다 (늘어나지 않음). URP Lit 조명, 위/옆면 3방향 투영
Shader "VAROGO/TriplanarLit"
{
    Properties
    {
        _BaseMap ("색 텍스처", 2D) = "white" {}
        _BumpMap ("노멀", 2D) = "bump" {}
        _Tint ("색", Color) = (1, 1, 1, 1)
        _Tile ("텍스처 한 장 크기 (m)", Float) = 3
        _Smoothness ("매끈함", Range(0, 1)) = 0.1
        [Header(Top Layer (moss on upward faces))]
        _TopMap ("윗면 텍스처 (이끼)", 2D) = "white" {}
        _TopTint ("윗면 색", Color) = (1, 1, 1, 1)
        _TopTile ("윗면 텍스처 한 장 크기 (m)", Float) = 4
        _TopAmount ("윗면 덮는 양 (0 = 끔)", Range(0, 1)) = 0
        _TopSharpness ("윗면 경계 선명도", Range(1, 20)) = 6
        _SideAmount ("옆면 이끼 얼룩 양 (0 = 끔)", Range(0, 1)) = 0
        _SidePatch ("옆면 이끼 얼룩 크기 (m)", Float) = 6
        [Toggle] _UseInnerMask ("메시 정점색으로 안쪽 면 구분 (빨강 0 = 안쪽)", Float) = 0
        _InnerMoss ("안쪽 면 이끼 양 (0 = 없음)", Range(0, 1)) = 0
        _InnerDarken ("안쪽 면 밝기", Range(0, 1)) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST, _BumpMap_ST;
            half4 _Tint;
            float _Tile;
            half _Smoothness;
            float4 _TopMap_ST;
            half4 _TopTint;
            float _TopTile, _TopAmount, _TopSharpness, _SideAmount, _SidePatch;
            float _UseInnerMask, _InnerMoss, _InnerDarken;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP // Forward+ 렌더러에서 점광원(횃불 등)을 받으려면 필요
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);
            TEXTURE2D(_TopMap);

            // 월드 좌표 기반 값 노이즈 (0~1) — 옆면 이끼 얼룩 모양
            float Hash3(float3 p) { p = frac(p * 0.3183099 + 0.1); p *= 17.0; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }
            float Noise3(float3 x)
            {
                float3 i = floor(x); float3 f = frac(x); f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(Hash3(i), Hash3(i + float3(1,0,0)), f.x), lerp(Hash3(i + float3(0,1,0)), Hash3(i + float3(1,1,0)), f.x), f.y),
                            lerp(lerp(Hash3(i + float3(0,0,1)), Hash3(i + float3(1,0,1)), f.x), lerp(Hash3(i + float3(0,1,1)), Hash3(i + float3(1,1,1)), f.x), f.y), f.z);
            }

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half fogFactor : TEXCOORD2;
                half outer : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                o.outer = _UseInnerMask > 0.5 ? v.color.r : 1;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float3 N = normalize(i.normalWS);
                float3 w = pow(abs(N), 4);
                w /= (w.x + w.y + w.z + 1e-5);
                float3 p = i.positionWS / _Tile;

                half3 cx = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, p.zy).rgb;
                half3 cy = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, p.xz).rgb;
                half3 cz = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, p.xy).rgb;
                half3 albedo = (cx * w.x + cy * w.y + cz * w.z) * _Tint.rgb;

                half3 tx = UnpackNormal(SAMPLE_TEXTURE2D(_BumpMap, sampler_BaseMap, p.zy));
                half3 ty = UnpackNormal(SAMPLE_TEXTURE2D(_BumpMap, sampler_BaseMap, p.xz));
                half3 tz = UnpackNormal(SAMPLE_TEXTURE2D(_BumpMap, sampler_BaseMap, p.xy));
                // 월드 노멀에 각 방향 노멀맵의 기울기만 더한다 (UDN 방식)
                float3 nx = float3(0, tx.y, tx.x) * sign(N.x) ;
                float3 ny = float3(ty.x, 0, ty.y) * sign(N.y);
                float3 nz = float3(tz.x, tz.y, 0) * sign(N.z);
                float3 normalWS = normalize(N + nx * w.x + ny * w.y + nz * w.z);

                // 윗면(위를 향한 면)에 이끼를 덮는다. _TopAmount 0이면 꺼짐
                half topMask = saturate((normalWS.y - (1.0 - _TopAmount)) * _TopSharpness);
                // 옆면에는 얼룩진 이끼 (아래를 향한 면 제외). _SideAmount 0이면 꺼짐
                if (_SideAmount > 0)
                {
                    float n = Noise3(i.positionWS / _SidePatch) * 0.65 + Noise3(i.positionWS / (_SidePatch * 0.35)) * 0.35;
                    half sideMask = saturate((n - (1.0 - _SideAmount)) * 6.0) * saturate(normalWS.y * 3.0 + 1.0);
                    topMask = max(topMask, sideMask);
                }
                if (_TopAmount > 0 || _SideAmount > 0)
                {
                    half3 top = (SAMPLE_TEXTURE2D(_TopMap, sampler_BaseMap, i.positionWS.xz / _TopTile).rgb * w.y
                                + SAMPLE_TEXTURE2D(_TopMap, sampler_BaseMap, p.zy * _Tile / _TopTile).rgb * w.x
                                + SAMPLE_TEXTURE2D(_TopMap, sampler_BaseMap, p.xy * _Tile / _TopTile).rgb * w.z) * _TopTint.rgb;
                    // 안쪽 면(정점색 빨강 0)은 이끼를 줄인다
                    topMask *= lerp(_InnerMoss, 1, saturate(i.outer));
                    albedo = lerp(albedo, top, topMask);
                }
                albedo *= lerp(_InnerDarken, 1, saturate(i.outer));

                InputData input = (InputData)0;
                input.positionWS = i.positionWS;
                input.normalWS = normalWS;
                input.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
                input.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                input.fogCoord = i.fogFactor;
                input.bakedGI = SampleSH(normalWS);
                input.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                input.shadowMask = half4(1, 1, 1, 1);

                SurfaceData s = (SurfaceData)0;
                s.albedo = albedo;
                s.alpha = 1;
                s.smoothness = _Smoothness;
                s.occlusion = 1;
                s.normalTS = half3(0, 0, 1);

                half4 c = UniversalFragmentPBR(input, s);
                c.rgb = MixFog(c.rgb, input.fogCoord);
                return c;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            float3 _LightDirection;
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            float4 vert(Attributes v) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(v);
                float3 p = TransformObjectToWorld(v.positionOS.xyz);
                float3 n = TransformObjectToWorldNormal(v.normalOS);
                float4 c = TransformWorldToHClip(ApplyShadowBias(p, n, _LightDirection));
                #if UNITY_REVERSED_Z
                c.z = min(c.z, UNITY_NEAR_CLIP_VALUE);
                #else
                c.z = max(c.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                return c;
            }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            float4 vert(Attributes v) : SV_POSITION { UNITY_SETUP_INSTANCE_ID(v); return TransformObjectToHClip(v.positionOS.xyz); }
            half frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; };
            Varyings vert(Attributes v)
            {
                Varyings o; UNITY_SETUP_INSTANCE_ID(v);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { return half4(normalize(i.normalWS), 0); }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
