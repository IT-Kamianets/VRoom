// The gas flame of a stove (FurnitureStove): every tongue is a small bent cone that trembles by itself. It lies in Resources because no
// scene refers to it: otherwise an installed build would not have it.
Shader "VRoom/Flame"
{
    Properties
    {
        _Level ("How far it burns", Range(0, 1)) = 1
        _Port ("Radius of the holes", Float) = 0.033
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Flame"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Level;
                float _Port;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;    // x: the place round the burner, 0..1; y: along the tongue, 0..1
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float3 viewWS : TEXCOORD1;
                half4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float angle = input.uv.x * TWO_PI, along = input.uv.y, t = _Time.y;
                float3 port = float3(cos(angle) * _Port, 0, sin(angle) * _Port);
                // the fire runs round the burner when it is lit
                float lit = saturate(_Level * 2.0 - input.uv.x);
                float seed = input.uv.x * 91.7;
                float breath = 0.93 + 0.07 * sin(t * 17.0 + seed * 3.1) + 0.05 * sin(t * 31.0 + seed * 7.7);
                float3 p = port + (input.positionOS.xyz - port) * lit * lerp(1.0, breath, along);
                float sway = along * along * 0.0016;
                p.x += sin(t * 13.0 + seed * 5.3) * sway;
                p.z += cos(t * 11.0 + seed * 4.1) * sway;
                VertexPositionInputs at = GetVertexPositionInputs(p);
                output.positionCS = at.positionCS;
                output.viewWS = GetWorldSpaceViewDir(at.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.color = input.color * lit;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half facing = abs(dot(normalize(input.normalWS), normalize(input.viewWS)));
                half a = input.color.a * facing * sqrt(facing);   // no hard edge: fire is a gas
                return half4(input.color.rgb * a, a * 0.45);
            }
            ENDHLSL
        }
    }
}
