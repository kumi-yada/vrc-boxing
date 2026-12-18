// Floor glow around a holo projector: a soft pool of light plus a slowly turning segmented ring, on a flat quad.
Shader "HomeGym/HoloProjectorGlow"
{
    Properties
    {
        _Color ("Color", Color) = (0.2, 0.85, 1, 0.6)
        _RingRadius ("Ring Radius", Range(0, 1)) = 0.42
        _Segments ("Ring Segments", Float) = 12
        _SpinRate ("Spin Turns Per Second", Float) = 0.08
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

        Cull Off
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
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _Color;
            float _RingRadius;
            float _Segments;
            float _SpinRate;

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

            fixed4 frag(v2f i) : SV_Target
            {
                float r = length(i.uv);
                float aa = max(fwidth(r), 0.001);
                float pool = 0.45 * exp(-r * r * 9.0);

                float turn = atan2(i.uv.y, i.uv.x) / 6.2831853 + _Time.y * _SpinRate;
                float gap = step(0.18, frac(turn * _Segments));
                float ring = saturate(1.0 - (abs(r - _RingRadius) - 0.012) / aa) * gap * 0.8;

                float alpha = (pool + ring) * step(r, 1.0);
                return fixed4(_Color.rgb, saturate(alpha * _Color.a));
            }
            ENDCG
        }
    }
}
