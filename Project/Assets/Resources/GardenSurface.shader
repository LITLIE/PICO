Shader "Jiangnan/Garden Surface"
{
    Properties
    {
        _Color ("Preview Tint", Color) = (1, 1, 1, 1)
        _SurfaceDetail ("Meter-space surface detail", Range(0, 1)) = 1
        _GroundMeters ("Ground local-to-metre scale", Vector) = (0, 0, 0, 0)
        _GardenShade ("Courtyard contact shade", 2D) = "white" {}
        _ShadeWindow ("Local shade center and span", Vector) = (0,0,12,0)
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
            sampler2D _GardenShade;
            float4 _ShadeWindow;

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
                half glazeHighlight : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            RasterInput Vertex(MeshInput input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                RasterInput result;
                UNITY_INITIALIZE_OUTPUT(RasterInput, result);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(result);
                result.position = UnityObjectToClipPos(input.vertex);
                float4 groundScale = UNITY_ACCESS_INSTANCED_PROP(GardenInstances, _GroundMeters);
                result.meterPosition = input.vertex.xyz;
                result.family = input.color.a * 255.0;
                if (groundScale.x > 0.0)
                {
                    result.meterPosition.xz = result.meterPosition.xz * groundScale.xy + groundScale.zw;
                    result.family = 6.0;
                }
                half3 normal = UnityObjectToWorldNormal(input.normal);
                result.glazeHighlight = 0.0;
                if (abs(result.family - 7.0) < 0.5)
                {
                    half3 viewDir = normalize(WorldSpaceViewDir(input.vertex));
                    half3 halfway = normalize(viewDir + half3(-0.425, 0.825, -0.374));
                    result.glazeHighlight = 0.36 * pow(saturate(dot(normal, halfway)), 27.0);
                }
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
                half shade = 1.0;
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
                else if (input.family < 6.5)
                {
                    variation = (grain - 0.5) * 0.12;
                    float mottling = sin(p.x * 0.86 + sin(p.z * 0.55) * 0.5) +
                        sin(p.z * 1.17 - p.x * 0.28) * 0.5;
                    // A staggered ashlar bond in physical metres, filtered at miniature scale.
                    float2 courses = p.xz / float2(0.56, 0.28);
                    courses.x += 0.5 * fmod(abs(floor(courses.y)), 2.0);
                    float2 border = (0.5 - abs(frac(courses) - 0.5)) * float2(0.56, 0.28);
                    float joint = 1.0 - smoothstep(0.002, 0.004 + footprint, min(border.x, border.y));
                    float tile = frac(dot(floor(courses), float2(0.382, 0.791)));
                    broadTone = 0.045 * mottling + 0.075 * (tile - 0.5) - 0.19 * joint *
                        (1.0 - smoothstep(0.008, 0.04, footprint));
                    float2 maskUV = (p.xz - _ShadeWindow.xy) / _ShadeWindow.z + 0.5;
                    shade = tex2D(_GardenShade, maskUV).a;
                    shade = lerp(shade, 1.0, smoothstep(0.47, 0.5, max(abs(maskUV.x-0.5), abs(maskUV.y-0.5))));
                }
                else if (input.family < 7.5)
                {
                    // Celadon glaze and two wave bands around the belly of the vessel.
                    float wave = sin(atan2(p.z, p.x) * 12.0);
                    float band = abs(abs(p.y - 0.445 - 0.018 * wave) - 0.056);
                    broadTone = 0.07 * sin(19.0 * p.y + wave * 0.3) - 0.34 * (1.0 - smoothstep(0.003, 0.007 + footprint, band));
                    float trim = min(abs(p.y - 0.045), abs(p.y - 0.735));
                    broadTone -= 0.45 * (1.0 - smoothstep(0.007, 0.011 + footprint, trim));
                    float gold = min(abs(p.y - 0.757), abs(p.y - 1.135));
                    input.color = lerp(input.color, half3(0.58, 0.36, 0.11), 1.0 - smoothstep(0.004, 0.007 + footprint, gold));
                    variation *= 0.26;
                }
                else
                {
                    broadTone = 0.65 + 0.25 * sin((p.y - 0.86) * 8.0);
                    variation *= 0.15;
                }
                half detailFade = 1.0 - smoothstep(0.003, 0.017, footprint);
                fixed4 result = fixed4(input.color * shade * (1.0 + (broadTone + variation * detailFade) * _SurfaceDetail) + input.glazeHighlight, 1.0);
                UNITY_APPLY_FOG(input.fogCoord, result);
                return result;
            }
            ENDCG
        }
    }
    Fallback Off
}
