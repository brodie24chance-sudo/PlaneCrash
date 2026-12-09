using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace PlaneCrash
{
    /// <summary>How far each node has turned, found from where its neighbours have gone (shape matching).</summary>
    [BurstCompile]
    struct RotationJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<double3> pos;
        [ReadOnly] public NativeArray<float3> rest;
        [ReadOnly] public NativeArray<Beam> beams;
        [ReadOnly] public NativeArray<int> start, other, via;
        public NativeArray<quaternion> rotation;

        public void Execute(int i)
        {
            float3 c0 = 0, c1 = 0, c2 = 0;
            int used = 0;
            for (int k = start[i]; k < start[i + 1]; k++)
            {
                if (beams[via[k]].broken != 0) continue;
                int j = other[k];
                float3 now = (float3)(pos[j] - pos[i]);
                float3 was = rest[j] - rest[i];
                c0 += now * was.x;
                c1 += now * was.y;
                c2 += now * was.z;
                used++;
            }
            if (used < 3) return;

            // Mueller et al. 2016, "A robust method to extract the rotational part of deformations"
            quaternion q = rotation[i];
            for (int it = 0; it < 5; it++)
            {
                float3x3 r = new float3x3(q);
                float3 omega = (math.cross(r.c0, c0) + math.cross(r.c1, c1) + math.cross(r.c2, c2))
                               / (math.abs(math.dot(r.c0, c0) + math.dot(r.c1, c1) + math.dot(r.c2, c2)) + 1e-9f);
                float angle = math.length(omega);
                if (angle < 1e-5f) break;
                q = math.normalize(math.mul(quaternion.AxisAngle(omega / angle, math.min(angle, 1f)), q));
            }
            rotation[i] = q;
        }
    }

    /// <summary>Drapes the visible mesh over the moving nodes, crumpling it where the structure has bent.</summary>
    [BurstCompile]
    struct SkinJob : IJobParallelFor
    {
        public double3 origin;
        [ReadOnly] public NativeArray<float3> restVertex, restNormal, restNode;
        [ReadOnly] public NativeArray<int4> bones;
        [ReadOnly] public NativeArray<float4> weights;
        [ReadOnly] public NativeArray<int> anim;
        [ReadOnly] public NativeArray<float4x4> anims;
        [ReadOnly] public NativeArray<double3> pos;
        [ReadOnly] public NativeArray<quaternion> rotation;
        [ReadOnly] public NativeArray<float> damage, burnt, aflame, dirt;
        [ReadOnly] public NativeArray<int> component;
        [WriteOnly] public NativeArray<float3> vertex, normal;
        [WriteOnly] public NativeArray<Color32> colour;

        public void Execute(int i)
        {
            float3 r = restVertex[i], n = restNormal[i];
            int a = anim[i];
            if (a > 0)
            {
                r = math.transform(anims[a], r);
                n = math.rotate(anims[a], n);
            }

            int4 b = bones[i];
            float4 w = weights[i];
            int main = b.x;
            double3 mainPos = pos[main];
            float3 mainRest = restNode[main];

            float3 p = 0, nn = 0;
            float hurt = 0, charred = 0, alight = 0, muddy = 0, total = 0;
            for (int k = 0; k < 4; k++)
            {
                float wk = w[k];
                if (wk <= 0f) continue;
                int j = b[k];
                if (k > 0)
                {
                    // a node that has been torn away no longer drags this vertex with it
                    if (component[j] != component[main]) continue;
                    float now = (float)math.distance(pos[j], mainPos);
                    if (now > math.distance(restNode[j], mainRest) * 1.4f + 0.3f) continue;
                }
                p += wk * ((float3)(pos[j] - origin) + math.rotate(rotation[j], r - restNode[j]));
                nn += wk * math.rotate(rotation[j], n);
                hurt += wk * damage[j];
                charred += wk * burnt[j];
                alight += wk * aflame[j];
                muddy += wk * dirt[j];
                total += wk;
            }
            p /= total;
            hurt /= total;
            charred /= total;
            alight /= total;
            muddy /= total;

            float d = math.saturate(hurt * 0.8f - 0.04f);
            if (d > 0f)
            {
                float3 s = restVertex[i] * 1.7f;
                float3 wrinkle = new float3(noise.snoise(s), noise.snoise(s + 19.1f), noise.snoise(s + 47.3f));
                p += wrinkle * (0.09f * d + 0.06f * math.saturate(hurt - 0.8f));
            }

            vertex[i] = p;
            normal[i] = math.normalizesafe(nn, n);
            colour[i] = new Color32((byte)(d * 255f), (byte)(math.saturate(charred) * 255f), (byte)(math.saturate(alight) * 255f), (byte)(math.saturate(muddy) * 255f));
        }
    }

    /// <summary>Opens the skin: a triangle stretched across a break is dropped.</summary>
    [BurstCompile]
    struct TearJob : IJob
    {
        [ReadOnly] public NativeArray<int3> tris;
        [ReadOnly] public NativeArray<float3> restEdge;
        [ReadOnly] public NativeArray<int> triMesh;
        [ReadOnly] public NativeArray<float3> vertex;
        [ReadOnly] public NativeArray<int4> bones;
        [ReadOnly] public NativeArray<int> component;
        [ReadOnly] public NativeArray<byte> fragile;      // nodes whose surroundings have shattered
        public NativeArray<byte> hidden;
        public NativeArray<byte> dirty;
        public NativeList<int> fresh;                     // triangles lost this time

        public void Execute()
        {
            for (int t = 0; t < tris.Length; t++)
            {
                if (hidden[t] != 0) continue;
                int3 v = tris[t];
                int a = component[bones[v.x].x], b = component[bones[v.y].x], c = component[bones[v.z].x];
                bool torn = a != b || b != c;
                // shattered skin loses chips all over, not only along the breaks
                if (!torn && fragile[bones[v.x].x] != 0 && fragile[bones[v.y].x] != 0) torn = (math.hash(new int2(t, 7)) & 15) < 3;
                if (!torn)
                {
                    float3 p = vertex[v.x], q = vertex[v.y], r = vertex[v.z];
                    float3 limit = restEdge[t] * 1.65f + 0.28f;
                    torn = math.distancesq(p, q) > limit.x * limit.x
                           || math.distancesq(q, r) > limit.y * limit.y
                           || math.distancesq(r, p) > limit.z * limit.z;
                }
                if (torn)
                {
                    hidden[t] = 1;
                    dirty[triMesh[t]] = 1;
                    if (fresh.Length < fresh.Capacity) fresh.AddNoResize(t);
                }
            }
        }
    }
}
