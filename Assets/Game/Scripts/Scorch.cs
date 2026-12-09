using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace PlaneCrash
{
    /// <summary>Black, smouldering patches that explosions and fires leave on the ground.</summary>
    public class Scorch
    {
        const int Max = 48;
        readonly Vector4[] spots = new Vector4[Max];   // x, z, radius, when
        int count, next;

        public Scorch() => Upload();

        /// <summary>The burnt spots (x, z, radius) for a job to read; the caller disposes of it.</summary>
        public NativeArray<float4> Burnt(Allocator allocator)
        {
            var burnt = new NativeArray<float4>(count, allocator);
            for (int i = 0; i < count; i++) burnt[i] = spots[i];
            return burnt;
        }

        /// <summary>A number that changes when the burning over a square of ground does.</summary>
        public int Stamp(float x, float z, float size)
        {
            int stamp = 0;
            for (int i = 0; i < count; i++)
            {
                float dx = Mathf.Max(x - spots[i].x, 0f, spots[i].x - x - size), dz = Mathf.Max(z - spots[i].y, 0f, spots[i].y - z - size);
                if (dx * dx + dz * dz < spots[i].z * spots[i].z) stamp = stamp * 31 + (int)(spots[i].z * 2f) + 1;
            }
            return stamp;
        }

        public void Add(Vector3 at, float radius)
        {
            for (int i = 0; i < count; i++)
            {
                float dx = spots[i].x - at.x, dz = spots[i].y - at.z;
                if (dx * dx + dz * dz > spots[i].z * spots[i].z * 0.25f) continue;
                spots[i].z = Mathf.Max(spots[i].z, radius);
                spots[i].w = Time.time;
                Upload();
                return;
            }
            spots[next] = new Vector4(at.x, at.z, radius, Time.time);
            next = (next + 1) % Max;
            count = Mathf.Min(count + 1, Max);
            Upload();
        }

        public void Clear()
        {
            count = next = 0;
            Upload();
        }

        void Upload()
        {
            Shader.SetGlobalVectorArray("_ScorchSpots", spots);
            Shader.SetGlobalFloat("_ScorchCount", count);
        }
    }
}
