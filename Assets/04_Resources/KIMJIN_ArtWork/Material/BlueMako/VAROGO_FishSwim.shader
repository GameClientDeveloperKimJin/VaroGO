// VAROGO fish swim (URP, lit-lite). Bends the whole mesh along Z like a swimming fish (the wave grows toward the tail)
// and flaps the pectoral fins. No bones needed. Object space: nose = +Z, up = +Y, body length ~3 (scales with the object).
// Drive the speed from code with MaterialPropertyBlock (_Speed = cycles per second, _Phase = offset so sharks do not swim in sync).
Shader "VAROGO/FishSwim"
{
    Properties
    {
        _BaseMap   ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _Speed     ("Swim Speed (cycles/sec)", Float) = 0.8
        _Amplitude ("Tail Sway (object units)", Float) = 0.45
        _Waves     ("Waves Along The Body", Float) = 0.9
        _FinAmp    ("Pectoral Fin Flap", Float) = 0.12
        _Twist     ("Body Twist (degrees at the tail)", Float) = 0
        _Curl      ("Constant Side Bend At The Tail (object units)", Float) = 0
        _Fold      ("Constant Vertical Bend At The Tail (object units)", Float) = 0
        _JawClose  ("Jaw Close (degrees, 0 = modeled open, ~38 closed)", Float) = 0
        _NoseZ     ("Nose Z", Float) = 1.5
        _BodyLen   ("Body Length", Float) = 3.0
        _Phase     ("Phase Offset (cycles)", Float) = 0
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
            float _Speed, _Amplitude, _Waves, _FinAmp, _Twist, _Curl, _Fold, _JawClose, _NoseZ, _BodyLen, _Phase;
        CBUFFER_END

        // lower jaw: smooth weight by position (no mesh split), rotated about the jaw hinge in the Y-Z plane
        float3 Jaw(float3 p)
        {
            float wj = smoothstep(0.55, 0.75, p.z) * (1.0 - smoothstep(-0.10, -0.02, p.y)) * (1.0 - smoothstep(1.30, 1.40, p.z));
            float a = radians(_JawClose) * wj;
            float dz = p.z - 0.62;
            float dy = p.y + 0.02;
            float cs = cos(a), sn = sin(a);
            p.z = 0.62 + dz * cs - dy * sn;
            p.y = -0.02 + dz * sn + dy * cs;
            return p;
        }

        float3 Swim(float3 p)
        {
            p = Jaw(p);
            float u = saturate((_NoseZ - p.z) / max(_BodyLen, 0.01));            // 0 at the nose, 1 at the tail tip
            float w = pow(u, 1.7);                                                // sway grows toward the tail
            float t = _Time.y * _Speed + _Phase;
            float ph = 6.2831853 * (u * _Waves - t);
            float3 o = p;
            // pectoral fins: lateral vertices below the body line in front of the middle
            float fin = saturate((abs(p.x) - 0.30) / 0.8) * step(p.y, 0.0) * step(-0.3, p.z) * step(p.z, 1.0);
            o.y += _FinAmp * fin * sin(6.2831853 * t + 0.6);
            // corkscrew twist around the body axis (thrashing); grows toward the tail like the sway
            float tw = radians(_Twist) * w * sin(ph + 1.5707963);
            float cs = cos(tw), sn = sin(tw);
            float2 xy = float2(o.x * cs - o.y * sn, o.x * sn + o.y * cs);
            o.x = xy.x; o.y = xy.y;
            o.x += _Amplitude * w * sin(ph) + _Curl * u * u;
            o.y += _Fold * u * u;
            return o;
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
