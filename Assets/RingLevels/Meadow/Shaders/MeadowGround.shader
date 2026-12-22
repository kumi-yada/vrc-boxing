// _Mask: R = signed distance to the road edge (0.5 at the edge, _MaskRange metres per unit), G = baked tree shadow.
Shader "RingLevels/Meadow/Ground"
{
    Properties
    {
        _Mask ("Road (R) Shadow (G)", 2D) = "black" {}
        _MaskRange ("Mask Range (m)", Float) = 8
        _RoadHalfWidth ("Road Half Width (m)", Float) = 2
        _DirtColor ("Dirt", Color) = (0.7, 0.55, 0.38, 1)
        _DirtLight ("Dirt Worn", Color) = (0.84, 0.7, 0.5, 1)
        _DirtDark ("Dirt Edge", Color) = (0.5, 0.37, 0.25, 1)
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
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "MeadowCommon.cginc"

            sampler2D _Mask;
            float _MaskRange;
            float _RoadHalfWidth;
            float4 _DirtColor;
            float4 _DirtLight;
            float4 _DirtDark;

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
                float3 worldPos : TEXCOORD1;
                float3 worldNormal : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 xz = i.worldPos.xz;
                float4 m = tex2D(_Mask, i.uv);
                float edgeM = (m.r - 0.5) * _MaskRange;
                edgeM += (MeadowNoise(xz * 1.3) - 0.5) * 0.5 + (MeadowNoise(xz * 4.7) - 0.5) * 0.18;
                float aa = max(fwidth(edgeM), 0.01);
                float road = smoothstep(-aa, aa, edgeM);

                float centre = saturate(edgeM / _RoadHalfWidth);
                float3 dirt = lerp(_DirtDark.rgb, _DirtColor.rgb, smoothstep(0.0, 0.25, centre));
                // two worn wheel tracks either side of a grassy middle
                float tracks = smoothstep(0.18, 0.0, abs(centre - 0.45));
                dirt = lerp(dirt, _DirtLight.rgb, tracks * 0.8);
                float2 cell = floor(xz * 9.0);
                float pebbleCell = MeadowHash(cell);
                float2 jitter = float2(MeadowHash(cell + 3.7), MeadowHash(cell + 9.1)) * 0.5 + 0.25;
                float pebble = step(0.975, pebbleCell) * step(length(frac(xz * 9.0) - jitter), 0.12 + 0.08 * MeadowHash(cell + 1.3));
                float3 pebbleCol = MeadowHash(cell + 5.5) > 0.5 ? _DirtLight.rgb * 1.05 : _DirtDark.rgb;
                dirt = lerp(dirt, pebbleCol, pebble * 0.6);
                dirt *= 0.94 + 0.12 * MeadowNoise(xz * 2.3);

                float3 grass = MeadowGrassColor(xz);
                float middleStrip = smoothstep(0.82, 0.95, centre) * smoothstep(0.35, 0.65, MeadowNoise(xz * 0.9));
                dirt = lerp(dirt, grass * 0.9, middleStrip * 0.35);
                // grass darkens where it meets the dirt, like the contact shading on a painted path
                float lip = smoothstep(-0.7, 0.0, edgeM) * (1.0 - road);
                grass *= 1.0 - lip * 0.22;

                float3 albedo = lerp(grass, dirt, road);
                float lit = MeadowLit(i.worldNormal, 0.05, 0.12) * (1.0 - m.g);
                float3 col = MeadowToon(albedo, lit);
                col = MeadowHaze(col, i.worldPos);
                return float4(col, 1);
            }
            ENDCG
        }
    }
    Fallback "Legacy Shaders/VertexLit"
}
