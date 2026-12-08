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
