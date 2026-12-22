// Mesh layout per vertex: color.r = height along the blade (0 root, 1 tip), color.g = per-blade random,
// color.b = baked light (0 in tree shadow), uv0 = root xz and uv1 = (root y, blade height) in object space.
// The normal is the ground's, so the field shades as one soft surface instead of thousands of flat cards.
Shader "RingLevels/Meadow/Grass"
{
    Properties
    {
        _TipColor ("Tip Color", Color) = (0.8, 0.9, 0.4, 1)
        _RootDarken ("Root Darken", Range(0, 1)) = 0.72
        _GustTint ("Gust Highlight", Color) = (0.9, 0.95, 0.6, 1)
        _FadeStart ("Fade Start (m)", Float) = 20
        _FadeEnd ("Fade End (m)", Float) = 31
        _Sway ("Sway (m)", Float) = 0.05
        _SunDir ("Sun Direction", Vector) = (0.5, 0.7, -0.4, 0)
        _SunColor ("Sun Color", Color) = (1, 0.97, 0.88, 1)
        _ShadowColor ("Shadow Color", Color) = (0.5, 0.58, 0.78, 1)
        _HazeColor ("Haze Color", Color) = (0.68, 0.83, 0.95, 1)
        _HazeStart ("Haze Start", Float) = 30
        _HazeDensity ("Haze Density", Float) = 0.004
        _HazeMax ("Haze Max", Range(0, 1)) = 0.85
        _GrassDark ("Grass Dark", Color) = (0.2, 0.48, 0.14, 1)
        _GrassLight ("Grass Light", Color) = (0.42, 0.68, 0.2, 1)
        _GrassDry ("Grass Dry", Color) = (0.66, 0.7, 0.28, 1)
        _WindDir ("Wind Direction (xz)", Vector) = (1, 0.4, 0, 0)
        _WindStrength ("Wind Strength", Float) = 0.35
        _GustScale ("Gust Scale", Float) = 0.06
        _GustSpeed ("Gust Speed", Float) = 0.35
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "MeadowCommon.cginc"

            float4 _TipColor;
            float _RootDarken;
            float4 _GustTint;
            float _FadeStart;
            float _FadeEnd;
            float _Sway;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 color : COLOR;
                float2 uv0 : TEXCOORD0;
                float2 uv1 : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float2 rootXZ : TEXCOORD2;
                // x = height along blade, y = random, z = baked light, w = gust
                float4 data : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float h = v.color.r;
                float bladeHeight = v.uv1.y;
                float3 rootW = mul(unity_ObjectToWorld, float4(v.uv0.x, v.uv1.x, v.uv0.y, 1)).xyz;
                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;

                float fade = saturate((_FadeEnd - distance(rootW, _WorldSpaceCameraPos)) / max(_FadeEnd - _FadeStart, 0.01));
                wp = rootW + (wp - rootW) * fade;

                float2 dir = normalize(_WindDir.xy);
                float gust = MeadowGust(rootW.xz);
                float sway = sin(_Time.y * 2.1 + v.color.g * 6.283 + dot(rootW.xz, dir) * 0.6);
                float bend = (_WindStrength * (0.25 + gust * gust * 1.6) * bladeHeight + sway * _Sway) * h * h * fade;
                wp.xz += dir * bend;
                wp.y -= abs(bend) * 0.35 * h;

                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1));
                o.worldPos = wp;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.rootXZ = rootW.xz;
                o.data = float4(h, v.color.g, v.color.b, gust);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float h = i.data.x;
                float3 ground = MeadowGrassColor(i.rootXZ);
                float3 tip = lerp(ground * 1.3, _TipColor.rgb, 0.45);
                float3 albedo = lerp(ground * _RootDarken, tip, pow(h, 1.3));
                albedo *= 0.9 + 0.2 * i.data.y;
                // gusts sweep across the field as brighter bands, the way wind reads on painted grass
                albedo = lerp(albedo, _GustTint.rgb, smoothstep(0.55, 0.9, i.data.w) * h * 0.35);

                float lit = MeadowLit(i.worldNormal, 0.05, 0.12) * i.data.z;
                float3 col = MeadowToon(albedo, lit);
                col = MeadowHaze(col, i.worldPos);
                return float4(col, 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
