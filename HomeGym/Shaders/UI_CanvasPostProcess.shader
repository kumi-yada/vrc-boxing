Shader "UI/CanvasPostProcess"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        _Intensity ("Color Intensity", Range(0, 4)) = 1.0
        _OverlayAlpha ("Overlay Alpha", Range(0, 1)) = 1.0

        _ChromaticAberration ("Chromatic Aberration", Range(0, 1)) = 0.2
        _BloomThreshold ("Bloom Threshold", Range(0, 2)) = 0.8
        _BloomStrength ("Bloom Strength", Range(0, 3)) = 1.2
        _BlurSize ("Bloom Blur Size", Range(0, 4)) = 1.0

        _ScanlineStrength ("Scanline Strength", Range(0, 1)) = 0.08
        _ScanlineDensity ("Scanline Density", Range(8, 256)) = 110

        _Vignette ("Vignette", Range(0, 1)) = 0.2
        _Saturation ("Saturation", Range(0, 2)) = 1.15
        _Contrast ("Contrast", Range(0.5, 2)) = 1.08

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
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
            "CanUseSpriteAtlas"="True"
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
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        GrabPass
        {
            "_CanvasGrabTex"
        }

        Pass
        {
            Name "CanvasPostProcess"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            struct appdata_t
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float4 screenPos : TEXCOORD1;
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;

            sampler2D _CanvasGrabTex;

            half _Intensity;
            half _OverlayAlpha;
            half _ChromaticAberration;
            half _BloomThreshold;
            half _BloomStrength;
            half _BlurSize;
            half _ScanlineStrength;
            half _ScanlineDensity;
            half _Vignette;
            half _Saturation;
            half _Contrast;

            v2f vert(appdata_t v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.color = v.color * _Color;
                o.screenPos = ComputeScreenPos(o.vertex);
                return o;
            }

            fixed3 ApplyGrading(fixed3 c)
            {
                fixed luma = dot(c, fixed3(0.2126, 0.7152, 0.0722));
                c = lerp(luma.xxx, c, _Saturation);
                c = (c - 0.5) * _Contrast + 0.5;
                return saturate(c);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 uv = i.screenPos.xy / max(i.screenPos.w, 0.0001);
                float2 centered = uv * 2.0 - 1.0;
                float dist = saturate(length(centered));
                float2 dir = normalize(centered + 1e-5);

                float2 texel = _ScreenParams.zw - 1.0;
                float2 aberr = dir * _ChromaticAberration * (0.0015 + dist * 0.0025);

                fixed3 baseCol;
                baseCol.r = tex2D(_CanvasGrabTex, uv + aberr).r;
                baseCol.g = tex2D(_CanvasGrabTex, uv).g;
                baseCol.b = tex2D(_CanvasGrabTex, uv - aberr).b;

                fixed3 bloomSrc = max(baseCol - _BloomThreshold.xxx, 0.0);
                float2 blur = texel * _BlurSize * 1.75;
                fixed3 bloom =
                    tex2D(_CanvasGrabTex, uv + float2( blur.x, 0)).rgb +
                    tex2D(_CanvasGrabTex, uv + float2(-blur.x, 0)).rgb +
                    tex2D(_CanvasGrabTex, uv + float2(0,  blur.y)).rgb +
                    tex2D(_CanvasGrabTex, uv + float2(0, -blur.y)).rgb;
                bloom = max((bloom * 0.25) - _BloomThreshold.xxx, 0.0);
                baseCol += (bloom + bloomSrc) * _BloomStrength;

                half scan = sin((uv.y + _Time.y * 0.35) * (_ScanlineDensity * 6.2831853)) * 0.5 + 0.5;
                baseCol += scan * _ScanlineStrength;

                half vig = 1.0 - smoothstep(0.35, 1.0, dist) * _Vignette;
                baseCol *= vig;

                baseCol = ApplyGrading(baseCol) * _Intensity;

                fixed spriteAlpha = tex2D(_MainTex, i.uv).a;
                fixed alpha = saturate(_OverlayAlpha * i.color.a * spriteAlpha);
                return fixed4(baseCol, alpha);
            }
            ENDCG
        }
    }
}
