// The patchiness of grassland, shared by the ground and the tufts standing on it so the two agree.
#ifndef PLANECRASH_GRASS_TINT
#define PLANECRASH_GRASS_TINT

float GHash(float2 p)
{
    float3 q = frac(float3(p.xyx) * 0.1031);
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

float GNoise(float2 x)
{
    float2 i = floor(x), f = frac(x);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(GHash(i), GHash(i + float2(1, 0)), f.x), lerp(GHash(i + float2(0, 1)), GHash(i + float2(1, 1)), f.x), f.y);
}

// albedo in linear space; fine is 1 close up and 0 where the small clumps would only shimmer
float3 GrassTint(float3 albedo, float2 p, float fine)
{
    // dry, straw-coloured patches
    float dry = smoothstep(0.50, 0.80, GNoise(p / 19.0) * 0.62 + GNoise(p / 5.3 + 7.0) * 0.38);
    albedo = lerp(albedo, albedo * float3(1.75, 1.22, 0.62), dry * 0.8);
    // darker, thicker ones
    float lush = smoothstep(0.52, 0.80, GNoise(p / 11.0 + 37.0) * 0.66 + GNoise(p / 2.9 + 3.0) * 0.34);
    albedo *= lerp(float3(1, 1, 1), float3(0.62, 0.78, 0.60), lush);
    albedo *= 1.0 + (GNoise(p * 1.1 + 19.0) - 0.5) * 0.34 * fine;
    return albedo;
}

#endif
