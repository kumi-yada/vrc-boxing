// Hard-light punch bag: a dark, glossy lit shell quilted with glowing seams, a scan band climbing the bag, a bright
// silhouette rim, and an impact ripple that runs out from the last hit. PunchBagFx feeds the hit in through a
// MaterialPropertyBlock (_HitTime in level time like _Time.y, _HitPoint in world space, _HitPower 0..1).
// Heights and angles come from object space, with the bag's long axis along _UpAxis.
Shader "HomeGym/HoloBag"
{
    Properties
    {
        _Color ("Shell Color", Color) = (0.03, 0.04, 0.06, 1)
        _Metallic ("Metallic", Range(0, 1)) = 0.5
        _Glossiness ("Smoothness", Range(0, 1)) = 0.8
        [HDR] _HoloColor ("Holo Color", Color) = (0.2, 0.85, 1, 1)
        _UpAxis ("Up Axis (object)", Vector) = (0, 0, 1, 0)
        _Rings ("Seam Rings Per Metre", Float) = 7
        _Ribs ("Seam Ribs Around", Float) = 16
        _SeamWidth ("Seam Width", Range(0.005, 0.2)) = 0.05
        _SeamGlow ("Seam Glow", Range(0, 2)) = 0.45
        _RimGlow ("Rim Glow", Range(0, 4)) = 1.4
        _ScanGlow ("Scan Glow", Range(0, 4)) = 1.2
        _ScanSpeed ("Scan Speed (m/s)", Float) = 0.45
        [HDR] _HitColor ("Hit Color", Color) = (0.7, 1, 1, 1)
        [HideInInspector] _HitTime ("Hit Time", Float) = -100
        [HideInInspector] _HitPoint ("Hit Point", Vector) = (0, -100, 0, 0)
        [HideInInspector] _HitPower ("Hit Power", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows vertex:vert
        #pragma target 3.0
        #pragma multi_compile_instancing

        struct Input
        {
            float3 objPos;
            float3 worldPos;
            float3 viewDir;
            float3 worldNormal;
        };

        fixed4 _Color;
        half _Metallic;
        half _Glossiness;
        fixed4 _HoloColor;
        float4 _UpAxis;
        float _Rings;
        float _Ribs;
        float _SeamWidth;
        float _SeamGlow;
        float _RimGlow;
        float _ScanGlow;
        float _ScanSpeed;
        fixed4 _HitColor;
        float _HitTime;
        float4 _HitPoint;
        float _HitPower;

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.objPos = v.vertex.xyz;
        }

        float Seam(float x, float width)
        {
            float d = abs(frac(x - 0.5) - 0.5);
            float aa = max(fwidth(x), 0.0001);
            return saturate(1.0 - (d - width * 0.5) / aa);
        }

        void surf(Input i, inout SurfaceOutputStandard o)
        {
            float3 up = normalize(_UpAxis.xyz);
            float h = dot(i.objPos, up);
            float3 flat = i.objPos - up * h;
            // any axis at right angles to up works as the angle's zero
            float3 side = normalize(cross(up, abs(up.x) < 0.9 ? float3(1, 0, 0) : float3(0, 1, 0)));
            float angle = atan2(dot(flat, cross(up, side)), dot(flat, side)) / 6.2831853;

            float seams = max(Seam(h * _Rings, _SeamWidth), Seam(angle * _Ribs, _SeamWidth));

            float scanPhase = frac(h * 0.8 - _Time.y * _ScanSpeed * 0.8);
            float scan = pow(saturate(1.0 - abs(scanPhase - 0.5) * 2.0), 30.0);

            float facing = saturate(dot(normalize(i.viewDir), normalize(i.worldNormal)));
            float rim = pow(1.0 - facing, 3.0);

            float dt = _Time.y - _HitTime;
            float live = dt >= 0.0 ? exp(-dt * 3.5) : 0.0;
            float d = distance(i.worldPos, _HitPoint.xyz);
            float front = d - dt * 2.2;
            float ripple = exp(-front * front / 0.0012) * live;
            float flash = exp(-d * 9.0) * exp(-dt * 12.0) * (dt >= 0.0 ? 1.0 : 0.0);
            float hit = (ripple * 1.6 + flash * 2.5) * lerp(0.4, 1.0, saturate(_HitPower));

            float breathe = 0.85 + 0.15 * sin(_Time.y * 1.7);
            float holo = seams * _SeamGlow * breathe * (1.0 + scan * 3.0) + scan * _ScanGlow * 0.25 + rim * _RimGlow;
            holo += seams * ripple * 2.0;

            o.Albedo = _Color.rgb;
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            o.Emission = _HoloColor.rgb * holo + _HitColor.rgb * hit;
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Standard"
}
