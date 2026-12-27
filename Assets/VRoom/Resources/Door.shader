// The room doors (DoorPaint). A door brings its own light, fixed to the leaf and the same on both faces: a flat face shows exactly the
// colour of the model on every wall, by the window and in a corner, so a door looks in the apartment as it does in the catalog, whose
// pictures are taken with this shader too (Editor/DoorPictures). It lies in Resources because no scene refers to it.
Shader "VRoom/Door"
{
    Properties
    {
        _BaseColor ("Colour", Color) = (1, 1, 1, 1)
        [NoScaleOffset] _BaseMap ("Picture", 2D) = "white" {}
        _Metallic ("Metal", Range(0, 1)) = 0
        _Smoothness ("Smoothness", Range(0, 1)) = 0.5
        [HideInInspector] _SrcBlend ("", Float) = 1
        [HideInInspector] _DstBlend ("", Float) = 0
        [HideInInspector] _ZWrite ("", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half _Metallic, _Smoothness, _SrcBlend, _DstBlend, _ZWrite;
        CBUFFER_END

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
            float3 normalOS : TEXCOORD1;
            float3 viewOS : TEXCOORD2;
            UNITY_VERTEX_OUTPUT_STEREO
        };

        Varyings Vert(Attributes input)
        {
            Varyings output;
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
            float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
            output.positionCS = TransformWorldToHClip(positionWS);
            output.uv = input.uv;
            output.normalOS = input.normalOS;
            output.viewOS = TransformWorldToObjectDir(GetCameraPositionWS() - positionWS, false);
            return output;
        }
        ENDHLSL

        Pass
        {
            Name "Door"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            // x is across the leaf, y is up, z runs away from the hinge
            static const half3 Lamp = half3(0.66, 0.60, -0.452);

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half4 color = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;
                half3 n = normalize(input.normalOS);
                half3 v = normalize(input.viewOS);
                if (dot(n, v) < 0) n = -n;                      // a face seen from behind
                half side = n.x < 0 ? -1 : 1;                   // both faces of the leaf have the lamp in front of them
                n.x *= side;
                v.x *= side;

                half slope = 1 - n.x * n.x;                     // 0 on the flat of the door, 1 across it
                half light = 0.42 + 0.58 * saturate(dot(n, Lamp)) / Lamp.x + 0.10 * n.y;

                // the sheen lies on the edges and the mouldings only: on the flat it would change the colour with every step
                half sheen = pow(saturate(dot(n, normalize(Lamp + v))), exp2(3 + 6 * _Smoothness)) * _Smoothness * slope;
                half3 paint = color.rgb * light + sheen * 0.35;

                // metal mirrors a bright room above and a dark floor below
                half up = reflect(-v, n).y;
                half room = 0.50 + 0.75 * smoothstep(-0.25, 0.75, up) - 0.25 * smoothstep(-0.2, -0.8, up);
                half3 metal = color.rgb * lerp(1, room, saturate(slope * 1.4)) + sheen * (color.rgb + 0.25);
                return half4(lerp(paint, metal, _Metallic), color.a);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            half Frag(Varyings input) : SV_Target { return input.positionCS.z; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            half4 Frag(Varyings input) : SV_Target { return half4(TransformObjectToWorldNormal(normalize(input.normalOS)), 0); }
            ENDHLSL
        }
    }
}
