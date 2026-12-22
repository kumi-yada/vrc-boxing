// A sky dome around the level rather than the scene skybox, which would also show in the gym.
// _MainTex is an equirectangular panorama with the horizon across the middle.
Shader "RingLevels/Meadow/Sky"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("Panorama (equirectangular)", 2D) = "grey" {}
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Exposure ("Exposure", Range(0, 4)) = 1
        _Rotation ("Rotation (degrees)", Range(0, 360)) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Background" "Queue" = "Background" "PreviewType" = "Skybox" }
        Cull Front
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _Tint;
            float _Exposure;
            float _Rotation;

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 dir : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                float s, c;
                sincos(radians(_Rotation), s, c);
                o.dir = float3(c * v.vertex.x - s * v.vertex.z, v.vertex.y, s * v.vertex.x + c * v.vertex.z);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float2 uv = float2(atan2(d.x, d.z) / (2.0 * UNITY_PI) + 0.5, asin(clamp(d.y, -1.0, 1.0)) / UNITY_PI + 0.5);
                // the wrap in u jumps from 1 to 0; derivatives taken there would pick the smallest mip and draw a seam
                float2 dx = ddx(uv);
                float2 dy = ddy(uv);
                dx.x -= round(dx.x);
                dy.x -= round(dy.x);
                float3 col = tex2Dgrad(_MainTex, uv, dx, dy).rgb * _Tint.rgb * _Exposure;
                return float4(col, 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
