using Unity.Mathematics;
using UnityEngine;
using Random = UnityEngine.Random;

namespace PlaneCrash
{
    /// <summary>Spray thrown up where the aircraft meets a lake or the sea, and the wake it drags through it.</summary>
    public partial class Effects
    {
        bool[] wet;

        static Color Spray(float alpha) => new Color(0.86f + Random.value * 0.08f, 0.91f + Random.value * 0.05f, 0.95f, alpha);

        void Splashes()
        {
            int n = aircraft.pos.Length;
            if (wet == null || wet.Length != n) wet = new bool[n];
            float level = GroundField.WaterLevel;
            int budget = 36;
            for (int i = 0; i < n; i++)
            {
                var p = (Vector3)(float3)aircraft.pos[i];
                if (p.y > level + 1.2f) { wet[i] = false; continue; }
                bool inWater = p.y < level + 0.15f && GroundField.BaseHeight(p.x, p.z) < level - 0.2f;
                var v = (Vector3)(float3)aircraft.vel[i];
                float speed = v.magnitude;
                var at = new Vector3(p.x, level + 0.25f, p.z);
                if (inWater && !wet[i] && speed > 5f && budget > 0)
                {
                    // going in: a crown of water, and heavier spray the harder it hits
                    float force = Mathf.Clamp(speed / 45f, 0.15f, 2.2f);
                    int count = Mathf.Min(2 + (int)(speed * 0.1f), 9);
                    for (int k = 0; k < count && budget > 0; k++, budget--)
                        Emit(dust, at + Random.insideUnitSphere * 1.5f,
                            new Vector3(Random.Range(-6f, 6f) + v.x * 0.15f, Random.Range(3f, 7f + speed * 0.22f), Random.Range(-6f, 6f) + v.z * 0.15f) * force,
                            Random.Range(2.4f, 5.2f) * (0.5f + force) * lift, Random.Range(1.6f, 3.6f), Spray(0.4f));
                }
                else if (inWater && speed > 12f && Random.value < 0.16f && budget > 0)
                {
                    // ploughing through: a wake of spray behind it
                    budget--;
                    float force = Mathf.Clamp(speed / 60f, 0.2f, 1.5f);
                    Emit(dust, at + Random.insideUnitSphere, new Vector3(-v.x * 0.1f + Random.Range(-3f, 3f), Random.Range(2f, 5f) * force, -v.z * 0.1f + Random.Range(-3f, 3f)),
                        Random.Range(1.6f, 3.6f) * (0.5f + force) * lift, Random.Range(1.4f, 3f), Spray(0.3f));
                }
                wet[i] = inWater;
            }
        }
    }
}
