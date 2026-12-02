// 터레인용 3방향 투영 셰이더 (레이어 4장). 가파른 절벽에서도 텍스처가 세로로 늘어나지 않는다.
// 터레인의 레이어 0~3을 그대로 쓴다 (스플랫맵 _Control). 구멍(Holes) 지원. Draw Instanced는 끄고 쓴다.
Shader "VAROGO/TerrainTriplanar"
{
    Properties
    {
        [HideInInspector] _Control ("Control", 2D) = "red" {}
        [HideInInspector] _Splat0 ("Layer 0", 2D) = "grey" {}
        [HideInInspector] _Splat1 ("Layer 1", 2D) = "grey" {}
        [HideInInspector] _Splat2 ("Layer 2", 2D) = "grey" {}
        [HideInInspector] _Splat3 ("Layer 3", 2D) = "grey" {}
        [HideInInspector] _Normal0 ("Normal 0", 2D) = "bump" {}
        [HideInInspector] _Normal1 ("Normal 1", 2D) = "bump" {}
        [HideInInspector] _Normal2 ("Normal 2", 2D) = "bump" {}
        [HideInInspector] _Normal3 ("Normal 3", 2D) = "bump" {}
        [HideInInspector] _TerrainHolesTexture ("Holes", 2D) = "white" {}

        _Tile0 ("레이어0 텍스처 한 장 크기 (m)", Float) = 8
        _Tile1 ("레이어1 텍스처 한 장 크기 (m)", Float) = 6
        _Tile2 ("레이어2 텍스처 한 장 크기 (m)", Float) = 5
        _Tile3 ("레이어3 텍스처 한 장 크기 (m)", Float) = 5
        _MacroScale ("큰 얼룩 배율 (반복 무늬 깨기)", Float) = 0.23
        _MacroMix ("큰 얼룩 섞는 양", Range(0, 1)) = 0.35
        _NormalStrength ("노멀 세기", Range(0, 2)) = 1
        _Tint ("전체 색", Color) = (1, 1, 1, 1)
        _Smoothness ("매끈함", Range(0, 1)) = 0.05
        _Sharpness ("면 방향 경계 선명도", Range(1, 16)) = 6
        [HideInInspector] _Debug ("Debug", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry-100" "TerrainCompatible" = "True" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _Control_ST;
            float4 _Splat0_ST, _Splat1_ST, _Splat2_ST, _Splat3_ST;
            float _Tile0, _Tile1, _Tile2, _Tile3;
            float _MacroScale, _MacroMix, _NormalStrength, _Sharpness;
            half4 _Tint;
            half _Smoothness;
            float _Debug;
        CBUFFER_END
        TEXTURE2D(_TerrainHolesTexture); SAMPLER(sampler_TerrainHolesTexture);
        void ClipHoles(float2 uv)
        {
            clip(SAMPLE_TEXTURE2D(_TerrainHolesTexture, sampler_TerrainHolesTexture, uv).r - 0.5);
        }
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
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_Control); SAMPLER(sampler_Control);
            TEXTURE2D(_Splat0); SAMPLER(sampler_Splat0);
            TEXTURE2D(_Splat1); TEXTURE2D(_Splat2); TEXTURE2D(_Splat3);
            TEXTURE2D(_Normal0); SAMPLER(sampler_Normal0);
            TEXTURE2D(_Normal1); TEXTURE2D(_Normal2); TEXTURE2D(_Normal3);

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                half fogFactor : TEXCOORD3;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.uv = v.uv;
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            // 한 레이어를 3방향으로 투영해 색과 노멀 기울기를 구한다
            #define TRI_LAYER(TEX, NTEX, TILE, OUTC, OUTN) \
            { \
                float3 p = i.positionWS / TILE; \
                half3 cx = SAMPLE_TEXTURE2D(TEX, sampler_Splat0, p.zy).rgb; \
                half3 cy = SAMPLE_TEXTURE2D(TEX, sampler_Splat0, p.xz).rgb; \
                half3 cz = SAMPLE_TEXTURE2D(TEX, sampler_Splat0, p.xy).rgb; \
                float3 pm = p * _MacroScale; \
                half3 mx = SAMPLE_TEXTURE2D(TEX, sampler_Splat0, pm.zy + 0.37).rgb; \
                half3 my = SAMPLE_TEXTURE2D(TEX, sampler_Splat0, pm.xz + 0.37).rgb; \
                half3 mz = SAMPLE_TEXTURE2D(TEX, sampler_Splat0, pm.xy + 0.37).rgb; \
                half3 c = cx * w.x + cy * w.y + cz * w.z; \
                half3 m = mx * w.x + my * w.y + mz * w.z; \
                OUTC = lerp(c, c * (m / max(dot(m, 0.333), 0.05)) * 0.5 + c * 0.5, _MacroMix); \
                half3 tx = UnpackNormalScale(SAMPLE_TEXTURE2D(NTEX, sampler_Normal0, p.zy), _NormalStrength); \
                half3 ty = UnpackNormalScale(SAMPLE_TEXTURE2D(NTEX, sampler_Normal0, p.xz), _NormalStrength); \
                half3 tz = UnpackNormalScale(SAMPLE_TEXTURE2D(NTEX, sampler_Normal0, p.xy), _NormalStrength); \
                OUTN = float3(0, tx.y, tx.x) * sN.x * w.x + float3(ty.x, 0, ty.y) * sN.y * w.y + float3(tz.x, tz.y, 0) * sN.z * w.z; \
            }

            half4 frag(Varyings i) : SV_Target
            {
                ClipHoles(i.uv);
                float3 N = normalize(i.normalWS);
                float3 w = pow(abs(N), _Sharpness);
                w /= (w.x + w.y + w.z + 1e-5);
                float3 sN = sign(N);

                half4 ctrl = SAMPLE_TEXTURE2D(_Control, sampler_Control, i.uv);
                ctrl /= max(ctrl.r + ctrl.g + ctrl.b + ctrl.a, 1e-3);

                half3 c0 = 0, c1 = 0, c2 = 0, c3 = 0;
                float3 n0 = 0, n1 = 0, n2 = 0, n3 = 0;
                if (ctrl.r > 0.003) TRI_LAYER(_Splat0, _Normal0, _Tile0, c0, n0)
                if (ctrl.g > 0.003) TRI_LAYER(_Splat1, _Normal1, _Tile1, c1, n1)
                if (ctrl.b > 0.003) TRI_LAYER(_Splat2, _Normal2, _Tile2, c2, n2)
                if (ctrl.a > 0.003) TRI_LAYER(_Splat3, _Normal3, _Tile3, c3, n3)

                half3 albedo = (c0 * ctrl.r + c1 * ctrl.g + c2 * ctrl.b + c3 * ctrl.a) * _Tint.rgb;
                float3 normalWS = normalize(N + n0 * ctrl.r + n1 * ctrl.g + n2 * ctrl.b + n3 * ctrl.a);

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

                // 인스턴싱 없이 그리는 터레인은 unity_LightData(해 세기)가 0으로 들어오는 경우가 있어 해 조명을 직접 계산한다
                BRDFData brdf;
                InitializeBRDFData(s.albedo, 0, half3(0, 0, 0), s.smoothness, s.alpha, brdf);
                Light ml = GetMainLight(input.shadowCoord, input.positionWS, input.shadowMask);
                ml.distanceAttenuation = 1;
                half4 col;
                col.rgb = GlobalIllumination(brdf, input.bakedGI, 1, input.positionWS, input.normalWS, input.viewDirectionWS);
                col.rgb += LightingPhysicallyBased(brdf, ml, input.normalWS, input.viewDirectionWS);
                col.a = 1;
                if (_Debug > 0.5) return half4(N * 0.5 + 0.5, 1);
                if (_Debug > 0.25) return half4(albedo, 1);
                col.rgb = MixFog(col.rgb, input.fogCoord);
                return col;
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            float3 _LightDirection;
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 p = TransformObjectToWorld(v.positionOS.xyz);
                float3 n = TransformObjectToWorldNormal(v.normalOS);
                float4 c = TransformWorldToHClip(ApplyShadowBias(p, n, _LightDirection));
                #if UNITY_REVERSED_Z
                c.z = min(c.z, UNITY_NEAR_CLIP_VALUE);
                #else
                c.z = max(c.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                o.positionCS = c; o.uv = v.uv;
                return o;
            }
            half4 frag(Varyings i) : SV_Target { ClipHoles(i.uv); return 0; }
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
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings vert(Attributes v) { Varyings o; o.positionCS = TransformObjectToHClip(v.positionOS.xyz); o.uv = v.uv; return o; }
            half frag(Varyings i) : SV_Target { ClipHoles(i.uv); return 0; }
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
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float2 uv : TEXCOORD1; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
                return o;
            }
            half4 frag(Varyings i) : SV_Target { ClipHoles(i.uv); return half4(normalize(i.normalWS), 0); }
            ENDHLSL
        }
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
