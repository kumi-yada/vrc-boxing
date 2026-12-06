// The light cone a floor projector throws up into the holo dummy. Expects a cone mesh with uv.y running 0 at the
// emitter to 1 at the figure and uv.x around the circumference; the silhouette edges read brightest, like a lit volume.
Shader "HomeGym/HoloBeam"
{
    Properties
    {
        _Color ("Color", Color) = (0.2, 0.85, 1, 0.5)
        _TopFade ("Top Fade Length", Range(0.01, 1)) = 0.35
        _ScanDensity ("Scan Bands", Float) = 9
        _ScanSpeed ("Scan Speed", Float) = 0.6
        _Rays ("Ray Count", Float) = 28
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
        }

        Cull Off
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
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 viewDir : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _Color;
            float _TopFade;
            float _ScanDensity;
            float _ScanSpeed;
            float _Rays;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.viewDir = WorldSpaceViewDir(v.vertex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float h = i.uv.y;
                float facing = abs(dot(normalize(i.normal), normalize(i.viewDir)));
                float edge = lerp(0.25, 1.0, pow(1.0 - facing, 2.0));

                float height = lerp(1.0, 0.45, h) * smoothstep(1.0, 1.0 - _TopFade, h) * smoothstep(0.0, 0.04, h);
                float scan = 0.75 + 0.25 * pow(0.5 + 0.5 * sin((h * _ScanDensity - _Time.y * _ScanSpeed) * 6.2831853), 6.0);
                float rays = 0.8 + 0.2 * sin(i.uv.x * _Rays * 6.2831853 + _Time.y * 0.7);
                float flicker = 0.94 + 0.06 * sin(_Time.y * 31.0) * sin(_Time.y * 7.3);

                return fixed4(_Color.rgb, saturate(_Color.a * edge * height * scan * rays * flicker));
            }
            ENDCG
        }
    }
}
