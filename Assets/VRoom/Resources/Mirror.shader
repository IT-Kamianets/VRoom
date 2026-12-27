// The glass of a mirror (MirrorGlass.cs): shows the picture that was drawn from behind the mirror for the eye that looks now.
// Another camera (the reflection in a second mirror, the Scene view) has no picture of its own here and gets plain silver.
// In Resources, so every build has it. URP, single-pass instanced.
Shader "VRoom/Mirror"
{
    Properties
    {
        _LeftTex ("Picture (left eye or the screen)", 2D) = "grey" {}
        _RightTex ("Picture (right eye)", 2D) = "grey" {}
        _LeftEye ("Left eye", Vector) = (0, -10000, 0, 0)
        _RightEye ("Right eye", Vector) = (0, -10000, 0, 0)
        _Tint ("Tint of the glass", Color) = (0.95, 0.97, 0.97, 1)
        _Silver ("Without a picture", Color) = (0.62, 0.65, 0.68, 1)
        _Near ("How near the eye must be", Float) = 0.05
        _Shown ("How much of the picture is seen", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry+10" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Mirror"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_LeftTex);
            TEXTURE2D(_RightTex);
            SAMPLER(sampler_LeftTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _LeftEye;
                float4 _RightEye;
                half4 _Tint;
                half4 _Silver;
                float _Near;
                float _Shown;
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
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                #if defined(USING_STEREO_MATRICES)
                    bool right = unity_StereoEyeIndex == 1;
                #else
                    bool right = false;
                #endif
                float3 eye = right ? _RightEye.xyz : _LeftEye.xyz;
                half3 left = SAMPLE_TEXTURE2D(_LeftTex, sampler_LeftTex, input.uv).rgb;
                half3 other = SAMPLE_TEXTURE2D(_RightTex, sampler_LeftTex, input.uv).rgb;
                half3 picture = (right ? other : left) * _Tint.rgb;
                return half4(distance(GetCurrentViewPosition(), eye) < _Near ? lerp(_Silver.rgb, picture, _Shown) : _Silver.rgb, 1);
            }
            ENDHLSL
        }
    }
}
