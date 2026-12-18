// Solid light strip for the room's trim: an unlit HDR colour (bloom picks it up) with bright pulses running along
// world _PulseAxis, so the light chases around the room. Opaque, so it can stand in for any lit surface.
Shader "HomeGym/HoloRoomStrip"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (0.2, 0.85, 1, 1)
        _Intensity ("Intensity", Float) = 1.6
        _PulseAxis ("Pulse Axis (world)", Vector) = (1, 0, 0, 0)
        _PulseSpacing ("Pulse Spacing (m)", Float) = 4
        _PulseSpeed ("Pulse Speed (m/s)", Float) = 1.5
        _PulseBoost ("Pulse Brightness", Float) = 1.5
        _Breathe ("Breathing Depth", Range(0, 1)) = 0.15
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
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float along : TEXCOORD0;
                UNITY_FOG_COORDS(1)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _Color;
            float _Intensity;
            float4 _PulseAxis;
            float _PulseSpacing;
            float _PulseSpeed;
            float _PulseBoost;
            float _Breathe;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                float3 world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.along = dot(world, _PulseAxis.xyz);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float phase = frac((i.along - _Time.y * _PulseSpeed) / max(_PulseSpacing, 0.01));
                float pulse = pow(saturate(1.0 - abs(phase - 0.5) * 2.0), 12.0) * _PulseBoost;
                float breathe = 1.0 - _Breathe * (0.5 + 0.5 * sin(_Time.y * 1.3));
                fixed4 c = fixed4(_Color.rgb * _Intensity * (breathe + pulse), 1);
                UNITY_APPLY_FOG(i.fogCoord, c);
                return c;
            }
            ENDCG
        }
    }
}
