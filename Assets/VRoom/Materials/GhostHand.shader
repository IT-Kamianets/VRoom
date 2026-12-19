// The hands in the headset, like the hands of the Meta Quest home: a dark, half-clear fill and a bright outline along the
// silhouette. A hand is one mesh of overlapping capsules; the first pass writes only its depth, so the second pass draws
// just the surface nearest the eye and the fill never doubles where the capsules overlap. URP, unlit, single-pass instanced.
Shader "VRoom/GhostHand"
{
    Properties
    {
        _Color ("Fill", Color) = (0.08, 0.08, 0.10, 0.45)
        _RimColor ("Outline", Color) = (1.0, 1.0, 1.0, 1.0)
        _RimStart ("Outline width", Range(0.2, 0.95)) = 0.62
        _GlowColor ("Glow", Color) = (0.85, 0.88, 1.0, 0.35)
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _Color;
            half4 _RimColor;
            half _RimStart;
            half4 _GlowColor;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 normalWS : TEXCOORD0;
            float3 viewWS : TEXCOORD1;
            UNITY_VERTEX_OUTPUT_STEREO
        };

        Varyings Vert(Attributes input)
        {
            Varyings output;
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
            float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
            output.positionCS = TransformWorldToHClip(positionWS);
            output.normalWS = TransformObjectToWorldNormal(input.normalOS);
            output.viewWS = GetWorldSpaceViewDir(positionWS);
            return output;
        }
        ENDHLSL

        // 1: depth only, so only the front surface of the whole hand gets colour
        Pass
        {
            Name "HandDepth"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ZWrite On
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDepth
            #pragma multi_compile_instancing

            half4 FragDepth(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                return 0;
            }
            ENDHLSL
        }

        // 2: the fill and the outline
        Pass
        {
            Name "HandColour"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half facing = saturate(dot(normalize(input.normalWS), normalize(input.viewWS)));
                half edge = 1.0h - facing;
                half outline = smoothstep(_RimStart, min(_RimStart + 0.18h, 1.0h), edge);   // the crisp outline
                half glow = smoothstep(_RimStart - 0.25h, _RimStart, edge);              // a soft light just inside it
                half4 colour = lerp(_Color, _GlowColor, glow * (1.0h - outline));
                return lerp(colour, _RimColor, outline);
            }
            ENDHLSL
        }
    }
}
