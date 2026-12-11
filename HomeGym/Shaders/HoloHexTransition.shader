// The world transition into the boxing ring arena: a sphere of hexagonal tiles around the viewer (centred on the
// camera, sized by the object scale; RingWorldTransition drives it), drawn on top of everything. _Fade takes the view to black, _Grid lights the hex seams so the
// black reads as an empty virtual space, then _Progress sends a wave out from _Origin: each tile it reaches flips over
// on its own axis, shows its holographic cyan back for a moment and dissolves, uncovering the world behind it, so the
// arena looks like it is being built tile by tile. Expects the mesh from BoxingRingTransitionBuilder: unit sphere
// positions with front faces turned inward, uv0 = (0 at the tile centre .. 1 on its rim, per-tile random), uv1 = tile
// centre.
Shader "HomeGym/HoloHexTransition"
{
    Properties
    {
        [HDR] _Color ("Holo Color", Color) = (0.2, 0.85, 1, 1)
        _Fade ("Black Fade", Range(0, 1)) = 0
        _Grid ("Seam Glow", Range(0, 1)) = 0
        _Progress ("Build Progress", Range(0, 1)) = 0
        _Origin ("Wave Origin (world direction)", Vector) = (0, -0.5, 1, 0)
        _FlipWidth ("Flip Duration (fraction of build)", Range(0.02, 0.6)) = 0.16
        _Jitter ("Delay Jitter", Range(0, 0.3)) = 0.06
        _Lead ("Wavefront Glow Lead", Range(0.01, 0.5)) = 0.12
        _EdgeWidth ("Seam Width", Range(0.01, 0.4)) = 0.09
        _Lift ("Flip Lift", Range(0, 0.3)) = 0.06
        _ScanDensity ("Scan Lines per Tile", Float) = 7
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Overlay+10"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "DisableBatching" = "True"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest Always
        // premultiplied, so the seams and the flipping backs can glow on top without covering what is behind them
        Blend One OneMinusSrcAlpha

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
                float4 uv0 : TEXCOORD0;
                float4 uv1 : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float rim : TEXCOORD0;
                float flip : TEXCOORD1;   // 0 untouched .. 1 gone
                float near : TEXCOORD2;   // 0 far from the wave .. 1 at the wavefront
                float2 face : TEXCOORD3;  // tile-local coordinates for the scan lines
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _Color;
            float _Fade;
            float _Grid;
            float _Progress;
            float4 _Origin;
            float _FlipWidth;
            float _Jitter;
            float _Lead;
            float _EdgeWidth;
            float _Lift;
            float _ScanDensity;

            float3 Rotate(float3 p, float3 axis, float angle)
            {
                float s, c;
                sincos(angle, s, c);
                return p * c + cross(axis, p) * s + axis * dot(axis, p) * (1.0 - c);
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 centre = normalize(v.uv1.xyz);
                // the shell is never rotated, so the world direction is the object direction too
                float3 origin = normalize(_Origin.xyz + float3(0, 0, 1e-4));

                // when the wave reaches this tile: by angle from the origin, 0 there .. 1 on the far side
                float delay = acos(clamp(dot(centre, origin), -1.0, 1.0)) / UNITY_PI;
                delay = delay * (1.0 - _Jitter) + v.uv0.y * _Jitter;
                float front = _Progress * (1.0 + _FlipWidth);
                float t = saturate((front - delay) / _FlipWidth);
                o.flip = t;
                o.near = saturate(1.0 - (delay - front) / _Lead) * step(t, 0.0001);

                // flips away from the wave about the tile's own tangent axis, lifting slightly toward the viewer and
                // shrinking away as it turns over
                float3 axis = cross(centre, origin);
                float len = length(axis);
                axis = len > 1e-3 ? axis / len : normalize(cross(centre, abs(centre.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0)));
                float eased = t * t * (3.0 - 2.0 * t);
                float3 local = v.vertex.xyz - centre;
                o.face = float2(dot(local, axis), dot(local, normalize(cross(axis, centre)))) * 12.0;
                local = Rotate(local, axis, eased * UNITY_PI);
                local *= 1.0 - smoothstep(0.55, 1.0, t);
                float3 p = centre * (1.0 - _Lift * sin(eased * UNITY_PI)) + local;

                // centred on the camera here rather than by the transform, so the frame of a teleport (when the
                // script's head position can lag a frame) never shows the outside of the sphere; between the eyes
                // in VR, so both eyes see the same shell
                #if defined(USING_STEREO_MATRICES)
                float3 eye = (unity_StereoWorldSpaceCameraPos[0] + unity_StereoWorldSpaceCameraPos[1]) * 0.5;
                #else
                float3 eye = _WorldSpaceCameraPos;
                #endif
                float radius = length(unity_ObjectToWorld._m00_m10_m20);
                o.pos = mul(UNITY_MATRIX_VP, float4(eye + p * radius, 1.0));
                o.rim = v.uv0.x;
                return o;
            }

            fixed4 frag(v2f i, fixed facing : VFACE) : SV_Target
            {
                if (i.flip >= 0.999) discard;

                float seam = smoothstep(1.0 - _EdgeWidth, 1.0 - _EdgeWidth * 0.35, i.rim);
                float3 holo = _Color.rgb;

                if (facing > 0)
                {
                    // the dark side: black, with glowing seams that brighten as the wave closes in and the whole tile
                    // charging up cyan while it starts to turn
                    float glow = (seam * (0.35 + i.near * 1.6) + i.near * i.near * 0.12) * _Grid;
                    float charge = i.flip * 0.8;
                    float3 rgb = holo * (glow + charge * (0.3 + seam));
                    return fixed4(rgb * _Fade, _Fade);
                }

                // the holographic back: a see-through cyan pane with a bright rim and scan lines, fading out
                float fadeOut = 1.0 - smoothstep(0.6, 1.0, i.flip);
                float scan = 0.5 + 0.5 * sin(i.face.y * _ScanDensity * UNITY_PI - _Time.y * 12.0);
                float fill = (0.25 + 0.2 * scan) * fadeOut;
                float3 rgb = holo * (fill + seam * 2.0 * fadeOut);
                return fixed4(rgb * _Fade, fill * 0.8 * _Fade);
            }
            ENDCG
        }
    }
}
