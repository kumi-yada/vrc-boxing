// Where-to-hit marker on the sparring dummy: a fixed sight ring with a second ring that keeps closing in on it.
// ZTest Always so the dummy's own guard can never hide the spot the player is asked to hit.
Shader "HomeGym/HitMarker"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0.55, 0.15, 1)
        _PulseRate ("Pulses Per Second", Float) = 1.8
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Overlay"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest Always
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
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _Color;
            float _PulseRate;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv * 2.0 - 1.0;
                return o;
            }

            float Band(float r, float center, float halfWidth, float aa)
            {
                return saturate(1.0 - (abs(r - center) - halfWidth) / aa);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float r = length(i.uv);
                float aa = max(fwidth(r), 0.001);
                float phase = frac(_Time.y * _PulseRate);

                float sight = Band(r, 0.48, 0.03, aa);
                float closing = Band(r, lerp(0.95, 0.48, phase), 0.025, aa) * phase;
                float core = saturate(1.0 - (r - 0.1) / aa);
                float2 a = abs(i.uv);
                float ticks = (min(a.x, a.y) < 0.025 && r > 0.58 && r < 0.78) ? 0.9 : 0.0;
                float glow = 0.35 * exp(-r * 5.0);

                float alpha = saturate(max(max(sight, closing), max(core, ticks)) + glow) * step(r, 1.0);
                return fixed4(_Color.rgb, alpha * _Color.a);
            }
            ENDCG
        }
    }
}
