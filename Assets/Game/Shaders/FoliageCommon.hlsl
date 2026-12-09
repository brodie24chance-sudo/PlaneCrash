// Shared by every pass that writes depth, so they all cut the same holes. Needs GrassTint.hlsl.
#ifndef PC_FOLIAGE_COMMON
#define PC_FOLIAGE_COMMON

// Breaks up the outline of a crown: where its surface turns away from the eye, gaps open between
// the leaf clusters. Far off, where the gaps would only shimmer, the crown stays solid.
void RaggedClip(float3 local, float3 positionWS, float3 normalWS, float leaf)
{
    if (leaf < 0.8) return;      // bark, and the loose sprigs, which are ragged already
    float3 to = _WorldSpaceCameraPos - positionWS;
    float far = length(to);
    float near = saturate((230.0 - far) / 110.0);
    if (near <= 0.0) return;
    float edge = 1.0 - abs(dot(normalize(normalWS), to / far));
    float3 p = local * 3.4;
    float gaps = GNoise(p.xz + p.y * 1.3) * 0.55 + GNoise(p.xy * 1.9 - p.z * 1.1) * 0.45;
    clip(gaps - saturate((edge - 0.3) * 1.5) * 0.66 * near);
}
#endif
