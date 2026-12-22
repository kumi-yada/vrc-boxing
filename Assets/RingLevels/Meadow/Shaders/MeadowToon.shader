// Vertex-coloured props: color.rgb = albedo, color.a = baked light (0 in shadow), uv1.x = wind weight in metres.
Shader "RingLevels/Meadow/Toon"
{
    Properties
    {
        _RampCenter ("Ramp Center", Range(-1, 1)) = 0.05
        _RampSoftness ("Ramp Softness", Range(0.001, 1)) = 0.1
        _RimColor ("Rim Color", Color) = (1, 0.97, 0.85, 1)
        _RimStrength ("Rim Strength", Range(0, 1)) = 0.25
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
        _SunDir ("Sun Direction", Vector) = (0.5, 0.7, -0.4, 0)
        _SunColor ("Sun Color", Color) = (1, 0.97, 0.88, 1)
        _ShadowColor ("Shadow Color", Color) = (0.5, 0.58, 0.78, 1)
        _HazeColor ("Haze Color", Color) = (0.68, 0.83, 0.95, 1)
        _HazeStart ("Haze Start", Float) = 30
        _HazeDensity ("Haze Density", Float) = 0.004
        _HazeMax ("Haze Max", Range(0, 1)) = 0.85
        _WindDir ("Wind Direction (xz)", Vector) = (1, 0.4, 0, 0)
        _GustScale ("Gust Scale", Float) = 0.06
        _GustSpeed ("Gust Speed", Float) = 0.35
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Cull [_Cull]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "MeadowCommon.cginc"

            float _RampCenter;
            float _RampSoftness;
            float4 _RimColor;
            float _RimStrength;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 color : COLOR;
                float2 uv1 : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                float2 dir = normalize(_WindDir.xy);
                float gust = MeadowGust(wp.xz);
                float wobble = sin(_Time.y * 1.7 + dot(wp.xz, float2(0.31, 0.23)) + wp.y * 0.4);
                wp.xz += dir * v.uv1.x * (wobble * 0.6 + gust * 1.2);
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1));
                o.worldPos = wp;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.color = v.color;
                return o;
            }

            float4 frag(v2f i, float facing : VFACE) : SV_Target
            {
                float3 n = normalize(i.worldNormal) * (facing > 0 ? 1.0 : -1.0);
                float lit = MeadowLit(n, _RampCenter, _RampSoftness) * i.color.a;
                float3 col = MeadowToon(i.color.rgb, lit);
                float3 v = normalize(_WorldSpaceCameraPos - i.worldPos);
                float rim = pow(1.0 - saturate(dot(n, v)), 4.0) * _RimStrength * (0.35 + 0.65 * lit);
                col += _RimColor.rgb * rim;
                col = MeadowHaze(col, i.worldPos);
                return float4(col, 1);
            }
            ENDCG
        }
    }
    Fallback "Legacy Shaders/VertexLit"
}
