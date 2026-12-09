// Where a blade of grass stands this frame: swaying, and sunk into the ground towards the edge of the patch.
#ifndef PLANECRASH_GRASS_COMMON
#define PLANECRASH_GRASS_COMMON

float _GrassReach;

struct BladeIn
{
    float4 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float4 color : COLOR;
    float2 uv : TEXCOORD0;
};

float3 Stand(BladeIn v)
{
    float3 world = TransformObjectToWorld(v.positionOS.xyz);
    float up = v.color.a;
    float wave = sin(_Time.y * 1.9 + world.x * 0.37 + world.z * 0.23) + sin(_Time.y * 3.1 + world.x * 0.11 - world.z * 0.41) * 0.5;
    world.xz += wave * 0.03 * up * saturate(v.uv.y * 4.0);
    float away = distance(world.xz, _WorldSpaceCameraPos.xz);
    world.y -= (1.0 - saturate((_GrassReach - away) / 18.0)) * up * v.uv.y;
    return world;
}

#endif
