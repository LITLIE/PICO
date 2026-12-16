Shader "Jiangnan/World Panorama"
{
    Properties { _MainTex ("Sky", 2D) = "white" {} }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            struct Input
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varying
            {
                float4 position : SV_POSITION;
                float3 direction : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varying Vertex(Input input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varying output;
                UNITY_INITIALIZE_OUTPUT(Varying, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.position = UnityObjectToClipPos(input.vertex);
                output.direction = input.vertex.xyz;
                return output;
            }
            fixed4 Fragment(Varying input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 d = normalize(input.direction);
                float2 uv = float2(atan2(d.x,d.z) / (2.0 * UNITY_PI), asin(clamp(d.y,-1.0,1.0)) / UNITY_PI) + 0.5;
                float2 dx = ddx(uv), dy = ddy(uv);
                dx.x -= round(dx.x);
                dy.x -= round(dy.x);
                return tex2Dgrad(_MainTex, uv, dx, dy);
            }
            ENDCG
        }
    }
}
