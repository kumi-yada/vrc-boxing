// A hard-light tube for the holo ring's ropes and corner posts. Drawn on Unity's cylinder primitive, whose object
// space runs y -1..1 along its length: bright silhouette rim, a faint core, and energy dashes flowing along it.
Shader "HomeGym/HoloRope"
{
    Properties
    {
        _Color ("Color", Color) = (0.2, 0.85, 1, 0.8)
        _Core ("Core Strength", Range(0, 1)) = 0.35
        _DashCount ("Dashes Along Length", Float) = 6
        _DashSpeed ("Dash Speed", Float) = 0.4
        _DashBoost ("Dash Brightness", Float) = 0.8
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
        }

        Cull Back
        Lighting Off
        ZWrite Off
        Blend SrcAlpha One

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
                float along : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 viewDir : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _Color;
            float _Core;
            float _DashCount;
            float _DashSpeed;
            float _DashBoost;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.along = v.vertex.y * 0.5 + 0.5;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.viewDir = WorldSpaceViewDir(v.vertex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float facing = abs(dot(normalize(i.normal), normalize(i.viewDir)));
                float rim = pow(1.0 - facing, 1.5);
                float dash = frac(i.along * _DashCount - _Time.y * _DashSpeed);
                float energy = pow(saturate(1.0 - abs(dash - 0.5) * 2.0), 8.0) * _DashBoost;
                float flicker = 0.95 + 0.05 * sin(_Time.y * 23.0 + i.along * 40.0);
                float alpha = (_Core + rim + energy) * flicker;
                return fixed4(_Color.rgb, saturate(alpha * _Color.a));
            }
            ENDCG
        }
    }
}
