// Holographic glove for the sparring dummy. Unlike the faint body holo, the rim is drawn near-solid in _Color so a
// telegraph tint still reads at a glance; _Color.a scales how much the see-through core fills in.
Shader "HomeGym/HoloGlove"
{
    Properties
    {
        _Color ("Color", Color) = (0.25, 0.25, 0.25, 1)
        _EmissionColor ("Emission (unused, set by SlipGateDummy)", Color) = (0, 0, 0, 1)
        _CoreAlpha ("Core Alpha", Range(0, 1)) = 0.35
        _RimPower ("Rim Power", Range(0.5, 8)) = 2.5
        _Brightness ("Brightness", Range(0.5, 4)) = 1.6
        _ScanDensity ("Scan Bands Per Metre", Float) = 90
        _ScanSpeed ("Scan Speed", Float) = 1.5
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+1"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
        }

        Cull Back
        Lighting Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 normal : TEXCOORD0;
                float3 viewDir : TEXCOORD1;
                float worldY : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _Color;
            float _CoreAlpha;
            float _RimPower;
            float _Brightness;
            float _ScanDensity;
            float _ScanSpeed;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.viewDir = WorldSpaceViewDir(v.vertex);
                o.worldY = mul(unity_ObjectToWorld, v.vertex).y;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float facing = saturate(dot(normalize(i.normal), normalize(i.viewDir)));
                float rim = pow(1.0 - facing, _RimPower);
                float scan = pow(0.5 + 0.5 * sin((i.worldY * _ScanDensity - _Time.y * _ScanSpeed) * 6.2831853), 8.0);

                float alpha = saturate(_CoreAlpha * _Color.a + rim + scan * 0.25);
                float3 rgb = _Color.rgb * _Brightness * (1.0 + rim + scan * 0.4);
                return fixed4(rgb, alpha);
            }
            ENDCG
        }
    }
}
