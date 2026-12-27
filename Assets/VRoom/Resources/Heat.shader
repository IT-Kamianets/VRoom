// What glows on a stove (FurnitureStove): the red-hot coil under the glass of an electric ring, and the light of a gas flame on the hob
// round it. It only adds light. It lies in Resources because no scene refers to it.
Shader "VRoom/Heat"
{
    Properties
    {
        _Color ("Colour of the full heat", Color) = (1, 0.3, 0.05, 1)
        _Heat ("Heat", Range(0, 1)) = 1
        _Coil ("Coil (1) or a soft spot (0)", Range(0, 1)) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Heat"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Heat;
                half _Coil;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;    // -1..1 across the ring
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
                const float Turns = 7.0;
                float r = length(input.uv);
                float spot = saturate(1.0 - r);
                spot *= spot;

                // one wire that goes round and round from the middle to the edge
                float turn = frac(r * Turns - atan2(input.uv.y, input.uv.x) / TWO_PI);
                float soft = 0.10 + fwidth(r) * Turns;
                float wire = 1.0 - smoothstep(0.27 - soft, 0.27 + soft, abs(turn - 0.5));
                float ring = smoothstep(1.0, 0.95, r) * smoothstep(0.10, 0.17, r);
                float coil = ring * (0.16 + 0.84 * wire);

                // a wire that only begins to glow is dark red
                half3 colour = lerp(half3(_Color.r * 0.55, _Color.g * 0.12, 0), _Color.rgb, lerp(1.0, _Heat, _Coil));
                return half4(colour * lerp(spot, coil, _Coil) * _Heat, 0);
            }
            ENDHLSL
        }
    }
}
