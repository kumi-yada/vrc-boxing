// Holographic grid laid over the room's floor, wall panels and the ring canvas: thin cell lines with brighter major
// lines, a glowing frame around the quad's edge, a scan band sweeping across it and, on the floor, a ring wave
// rippling out from _WaveCenter (world xz). Additive, so it sits on top of the dark surface under it.
Shader "HomeGym/HoloRoomGrid"
{
    Properties
    {
        _Color ("Color", Color) = (0.2, 0.85, 1, 0.35)
        _Cells ("Cells (x, y)", Vector) = (8, 8, 0, 0)
        _MajorEvery ("Major Line Every N Cells", Float) = 4
        _LineWidth ("Line Width (cells)", Range(0.001, 0.2)) = 0.02
        _GridAlpha ("Grid Strength", Range(0, 1)) = 0.35
        _FrameWidth ("Frame Width (uv)", Range(0, 0.2)) = 0.01
        _FrameAlpha ("Frame Strength", Range(0, 2)) = 1
        _ScanSpeed ("Scan Sweeps Per Second", Float) = 0.12
        _ScanAlpha ("Scan Strength", Range(0, 1)) = 0.4
        _WaveCenter ("Wave Centre (world xz)", Vector) = (0, 0, 0, 0)
        _WaveSpeed ("Wave Speed (m/s)", Float) = 1.2
        _WaveSpacing ("Wave Spacing (m)", Float) = 6
        _WaveAlpha ("Wave Strength", Range(0, 1)) = 0
        _EdgeFade ("Fade Toward Edges (uv)", Range(0, 0.5)) = 0
        _Gain ("Gain (scales _Color alpha)", Float) = 1
        _BoundaryReveal ("Boundary Wall Reveal", Range(0, 1)) = 1
        _BoundaryFloorHeight ("Boundary Floor Line Height (uv)", Float) = 0.007
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
        }

        Cull Back
        Lighting Off
        ZWrite Off
        Blend SrcAlpha One
        Offset -1, -1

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
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 world : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _Color;
            float4 _Cells;
            float _MajorEvery;
            float _LineWidth;
            float _GridAlpha;
            float _FrameWidth;
            float _FrameAlpha;
            float _ScanSpeed;
            float _ScanAlpha;
            float4 _WaveCenter;
            float _WaveSpeed;
            float _WaveSpacing;
            float _WaveAlpha;
            float _EdgeFade;
            float _Gain;
            float _BoundaryReveal;
            float _BoundaryFloorHeight;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            // anti-aliased line at every integer of p, `width` wide in p units
            float Lines(float2 p, float width)
            {
                float2 d = abs(frac(p - 0.5) - 0.5);
                float2 aa = max(fwidth(p), 0.0001);
                float2 l = saturate(1.0 - (d - width * 0.5) / aa);
                return max(l.x, l.y);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 cell = i.uv * _Cells.xy;
                float minor = Lines(cell, _LineWidth);
                float major = Lines(cell / max(_MajorEvery, 1.0), _LineWidth / max(_MajorEvery, 1.0) * 1.8);
                float grid = max(minor * 0.45, major) * _GridAlpha;

                float2 edge = min(i.uv, 1.0 - i.uv);
                float edgeDist = min(edge.x, edge.y);
                float frameAa = max(fwidth(edgeDist), 0.0001);
                float frame = saturate(1.0 - (edgeDist - _FrameWidth) / frameAa) * _FrameAlpha;
                // soft inner glow just inside the frame
                frame += exp(-max(edgeDist - _FrameWidth, 0.0) * 60.0) * 0.25 * _FrameAlpha;

                float sweep = frac(i.uv.y - _Time.y * _ScanSpeed);
                float scan = pow(saturate(1.0 - abs(sweep - 0.5) * 2.0), 24.0) * _ScanAlpha;

                float r = distance(i.world.xz, _WaveCenter.xy);
                float phase = frac((r - _Time.y * _WaveSpeed) / max(_WaveSpacing, 0.01));
                float wave = pow(saturate(1.0 - phase), 10.0) * exp(-r * 0.25) * _WaveAlpha;

                float fade = _EdgeFade > 0.0 ? smoothstep(0.0, _EdgeFade, edgeDist) : 1.0;
                float alpha = (grid * (1.0 + scan * 3.0 + wave * 4.0) + scan * 0.15 + wave * 0.3) * fade + frame;
                // Boundary walls keep only their bottom edge at rest: no side/top frame, grid or scan above it.
                // Default reveal is 1 so the room floors, panels and ring canvas keep their usual appearance.
                float floorAa = max(fwidth(i.uv.y), 0.0001);
                float floorLine = saturate(1.0 - (i.uv.y - _BoundaryFloorHeight) / floorAa) * _FrameAlpha;
                alpha = lerp(floorLine, alpha, _BoundaryReveal);
                return fixed4(_Color.rgb, saturate(alpha * _Color.a * _Gain));
            }
            ENDCG
        }
    }
}
