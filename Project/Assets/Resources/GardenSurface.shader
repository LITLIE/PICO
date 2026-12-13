Shader "Jiangnan/Garden Surface"
{
    Properties
    {
        _Color ("Preview Tint", Color) = (1, 1, 1, 1)
        _SurfaceDetail ("Meter-space surface detail", Range(0, 1)) = 1
        _GroundMeters ("Ground local-to-metre scale", Vector) = (0, 0, 0, 0)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            CGPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma target 3.0
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "UnityCG.cginc"
            half _SurfaceDetail;

            UNITY_INSTANCING_BUFFER_START(GardenInstances)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Color)
                UNITY_DEFINE_INSTANCED_PROP(float4, _GroundMeters)
            UNITY_INSTANCING_BUFFER_END(GardenInstances)

            struct MeshInput
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                fixed4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct RasterInput
            {
                float4 position : SV_POSITION;
                half3 color : COLOR;
                UNITY_FOG_COORDS(0)
                float3 meterPosition : TEXCOORD1;
                half family : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            RasterInput Vertex(MeshInput input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                RasterInput result;
                UNITY_INITIALIZE_OUTPUT(RasterInput, result);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(result);
                result.position = UnityObjectToClipPos(input.vertex);
                float2 groundScale = UNITY_ACCESS_INSTANCED_PROP(GardenInstances, _GroundMeters).xy;
                result.meterPosition = input.vertex.xyz;
                result.family = input.color.a * 255.0;
                if (groundScale.x > 0.0)
                {
                    result.meterPosition.xz *= groundScale;
                    result.family = 6.0;
                }
                half3 normal = UnityObjectToWorldNormal(input.normal);
                half key = saturate(dot(normal, half3(-0.425, 0.825, -0.374)));
                half sky = saturate(normal.y * 0.5 + 0.5);
                half3 pigment = input.color.rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                    pigment = GammaToLinearSpace(pigment);
                #endif
                half4 tint = UNITY_ACCESS_INSTANCED_PROP(GardenInstances, _Color);
                result.color = lerp(pigment, tint.rgb, saturate((1.0 - tint.a) * 3.2)) * (0.52 + 0.34 * key + 0.14 * sky);
                UNITY_TRANSFER_FOG(result, result.position);
                return result;
            }

            fixed4 Fragment(RasterInput input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 p = input.meterPosition;
                float footprint = max(fwidth(p.x), max(fwidth(p.y), fwidth(p.z)));
                float3 cell = frac(floor(p * 98.0) * float3(0.1031, 0.1030, 0.0973));
                cell += dot(cell, cell.yzx + 33.33);
                float grain = frac((cell.x + cell.y) * cell.z);
                half variation = (grain - 0.5) * 0.07;
                half broadTone = 0.0;
                // Families are baked once into otherwise unused vertex alpha. Ground uses the renderer override.
                if (input.family < 0.5)
                    variation += sin(p.y * 116.0 + sin(p.x * 18.0 + p.z * 12.0) * 2.0) * 0.035;
                else if (input.family < 1.5)
                    variation += (frac(sin(dot(floor(p * 12.0), float3(22.3, 41.7, 17.2))) * 19731.8) - 0.5) * 0.025;
                else if (input.family < 2.5)
                    variation += sin(p.x * 65.0 + p.z * 59.0) * 0.025;
                else if (input.family < 3.5)
                    variation += sin(dot(p, float3(11.0, 26.0, 8.0)) + sin(p.z * 18.0)) * 0.045;
                else if (input.family < 4.5)
                    variation += sin(p.y * 160.0 + p.x * 12.0) * 0.025;
                else if (input.family < 5.5)
                {
                    float ripple = sin(p.z * 34.0 + sin(p.x * 7.5 + p.z * 4.0) * 1.8);
                    variation = 0.085 * smoothstep(0.86, 1.0, ripple) * sin(p.x * 17.0 + p.z * 2.0);
                    broadTone = 0.12 * sin(p.x * 3.7 + p.z * 2.5) * sin(p.z * 5.1 - p.x * 2.1);
                }
                else
                {
                    variation = (grain - 0.5) * 0.16;
                    float mottling = sin(p.x * 0.86 + sin(p.z * 0.55) * 0.5) +
                        sin(p.z * 1.17 - p.x * 0.28) * 0.5;
                    broadTone = 0.035 * mottling;
                }
                half detailFade = 1.0 - smoothstep(0.003, 0.017, footprint);
                fixed4 result = fixed4(input.color * (1.0 + (broadTone + variation * detailFade) * _SurfaceDetail), 1.0);
                UNITY_APPLY_FOG(input.fogCoord, result);
                return result;
            }
            ENDCG
        }
    }
    Fallback Off
}
