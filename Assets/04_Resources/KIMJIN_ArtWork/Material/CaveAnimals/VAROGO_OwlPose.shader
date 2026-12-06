// VAROGO owl pose (URP, lit-lite). Vertex deformation only, no bones: head yaw/tilt, wing flap, breathing, bob.
// Object space (Unity-visible): front = +Z, up = +Y, pivot = feet centre, height 0.9 m. Drive values from code with MaterialPropertyBlock.
Shader "VAROGO/OwlPose"
{
    Properties
    {
        _BaseMap   ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _HeadYaw   ("Head Yaw (degrees, + = turn toward +X side)", Float) = 0
        _HeadTilt  ("Head Tilt (degrees, roll)", Float) = 0
        _WingFlap  ("Wing Raise (degrees, + = out/up, - = tucked tighter)", Float) = 0
        _Breath    ("Breath (0..1, scales chest/height slightly)", Float) = 0
        _Bob       ("Vertical Bob (metres)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            float _HeadYaw, _HeadTilt, _WingFlap, _Breath, _Bob;
        CBUFFER_END

        float3 Swim(float3 p)
        {
            float side = p.x >= 0 ? 1.0 : -1.0;
            // wings: rotate the side parts about the shoulder (axis along Z)
            float ww = smoothstep(0.1347, 0.2155, abs(p.x)) * (1.0 - smoothstep(0.5417, 0.6315, p.y)) * smoothstep(0.0928, 0.2005, p.y);
            float a = radians(_WingFlap) * ww;
            float dx = abs(p.x) - 0.1796;
            float dy = p.y - 0.5597;
            float cs = cos(a), sn = sin(a);
            float nx = dx * cs - dy * sn;
            float ny = dx * sn + dy * cs;
            p.x = side * (0.1796 + nx);
            p.y = 0.5597 + ny;
            // head: yaw about the neck, then tilt (roll)
            float hw = smoothstep(0.5597, 0.6495, p.y);
            float t = radians(_HeadYaw) * hw;
            float dzh = p.z - 0.2263;
            float x2 = p.x * cos(t) + dzh * sin(t);
            float z2 = -p.x * sin(t) + dzh * cos(t);
            p.x = x2; p.z = z2 + 0.2263;
            t = radians(_HeadTilt) * hw;
            float dyh = p.y - 0.6046;
            x2 = p.x * cos(t) - dyh * sin(t);
            float y2 = p.x * sin(t) + dyh * cos(t);
            p.x = x2; p.y = y2 + 0.6046;
            // breathing + bob
            p.y *= 1.0 + _Breath * 0.02;
            float s = 1.0 + _Breath * 0.012 * smoothstep(0.0, 0.5417, p.y);
            p.xz *= s;
            p.y += _Bob;
            return p;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                half fogFactor : TEXCOORD3;
            };

            Varyings vert(Attributes i)
            {
                Varyings o;
                float3 p = Swim(i.positionOS.xyz);
                o.positionWS = TransformObjectToWorld(p);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                half4 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor;
                float3 n = normalize(i.normalWS);
                n = IS_FRONT_VFACE(facing, n, -n);
                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                Light l = GetMainLight(shadowCoord);
                half ndl = saturate(dot(n, l.direction));
                half3 gi = SampleSH(n);
                half3 c = albedo.rgb * (gi + l.color * ndl * l.shadowAttenuation * l.distanceAttenuation);
                c = MixFog(c, i.fogFactor);
                return half4(c, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                float3 p = Swim(i.positionOS.xyz);
                float3 positionWS = TransformObjectToWorld(p);
                float3 normalWS = TransformObjectToWorldNormal(i.normalOS);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
            #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                o.positionCS = positionCS;
                return o;
            }

            half4 frag(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(Swim(i.positionOS.xyz));
                return o;
            }

            half4 frag(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
    FallBack Off
}
