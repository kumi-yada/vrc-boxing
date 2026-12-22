#ifndef MEADOW_COMMON_INCLUDED
#define MEADOW_COMMON_INCLUDED

#include "UnityCG.cginc"

// The level is lit by these instead of the scene's lights, so the gym below keeps its own lighting.
float4 _SunDir;
float4 _SunColor;
float4 _ShadowColor;
float4 _HazeColor;
float _HazeStart;
float _HazeDensity;
float _HazeMax;

float4 _GrassDark;
float4 _GrassLight;
float4 _GrassDry;

float4 _WindDir;
float _WindStrength;
float _GustScale;
float _GustSpeed;

float MeadowHash(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float MeadowNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    float a = MeadowHash(i);
    float b = MeadowHash(i + float2(1, 0));
    float c = MeadowHash(i + float2(0, 1));
    float d = MeadowHash(i + float2(1, 1));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

float MeadowFbm(float2 p)
{
    float sum = 0.0;
    float amp = 0.5;
    for (int k = 0; k < 4; k++)
    {
        sum += amp * MeadowNoise(p);
        p = p * 2.03 + 17.1;
        amp *= 0.5;
    }
    return sum / 0.9375;
}

// Shared by the ground and the grass roots so blades blend into the field under them.
float3 MeadowGrassColor(float2 xz)
{
    float big = MeadowFbm(xz * 0.035);
    float mid = MeadowNoise(xz * 0.18);
    float3 c = lerp(_GrassDark.rgb, _GrassLight.rgb, smoothstep(0.3, 0.7, big));
    c = lerp(c, _GrassDry.rgb, smoothstep(0.6, 0.8, MeadowNoise(xz * 0.05 + 31.7)) * 0.6);
    return c * (0.93 + 0.14 * mid);
}

float MeadowGust(float2 xz)
{
    float2 dir = normalize(_WindDir.xy);
    return MeadowNoise(xz * _GustScale - dir * _Time.y * _GustSpeed);
}

float MeadowLit(float3 n, float center, float softness)
{
    float ndl = dot(normalize(n), _SunDir.xyz);
    return smoothstep(center - softness, center + softness, ndl);
}

float3 MeadowToon(float3 albedo, float lit)
{
    return albedo * lerp(_ShadowColor.rgb, _SunColor.rgb, lit);
}

float3 MeadowHaze(float3 col, float3 worldPos)
{
    float d = distance(worldPos, _WorldSpaceCameraPos);
    float f = (1.0 - exp(-max(d - _HazeStart, 0.0) * _HazeDensity)) * _HazeMax;
    return lerp(col, _HazeColor.rgb, f);
}

#endif
