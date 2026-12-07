Shader "HomeGym/HoloUI"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _ScanDensity ("Scanlines Per Metre", Float) = 260
        _ScanSpeed ("Scanline Drift (m/s)", Float) = 0.004
        _ScanStrength ("Scanline Strength", Range(0, 1)) = 0.22
        _SweepStrength ("Sweep Strength", Range(0, 3)) = 0.8
        _SweepSpeed ("Sweep Speed", Float) = 0.3
        _Flicker ("Flicker", Range(0, 1)) = 0.05
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 10
        // LessEqual like a normal world canvas; head-locked HUDs set Always so they draw over the room.
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [_ZTest]
        Blend [_SrcBlend] [_DstBlend]
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float3 world : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            float _ScanDensity;
            float _ScanSpeed;
            float _ScanStrength;
            float _SweepStrength;
            float _SweepSpeed;
            float _Flicker;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.color = v.color * _Color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv) * i.color;

                // World-space so neighbouring canvases share the same lines and the sweep crosses the whole menu.
                float y = i.world.y;
                float scan = 0.5 + 0.5 * sin((y + _Time.y * _ScanSpeed) * _ScanDensity * 6.2831853);
                float sweep = pow(frac(y * 1.5 - _Time.y * _SweepSpeed), 30.0) * _SweepStrength;
                float flicker = 1.0 - _Flicker * (0.5 + 0.5 * sin(_Time.y * 61.0)) * (0.5 + 0.5 * sin(_Time.y * 7.3));

                c.rgb *= (1.0 - _ScanStrength * scan) * flicker * (1.0 + sweep);
                c.a *= 1.0 - _ScanStrength * 0.5 * scan;
                return c;
            }
            ENDCG
        }
    }
}
