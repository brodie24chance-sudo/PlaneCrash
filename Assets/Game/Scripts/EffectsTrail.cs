using System.Collections.Generic;
using UnityEngine;

namespace PlaneCrash
{
    /// <summary>
    /// What a slide leaves behind it: clods and scraps lying along the gouge, dust that hangs over it for
    /// a good while, and burning fuel where a wing or an engine has been ground along.
    /// </summary>
    public partial class Effects
    {
        class Smoulder
        {
            public Vector3 at;
            public float time, clock, size;
        }

        const int MaxSmoulders = 90, MaxLitter = 500, MaxTrailFires = 8;

        readonly ParticleSystem haze;
        readonly List<Smoulder> smoulders = new List<Smoulder>();
        readonly HashSet<long> trodden = new HashSet<long>();
        readonly List<Vector3> trailFires = new List<Vector3>();
        int litter, oldest;

        void Furrows(float dt)
        {
            foreach (Unity.Mathematics.float4 f in aircraft.furrows)
            {
                var at = new Vector3(f.x, f.y, f.z);
                float speed = Mathf.Abs(f.w);
                bool fuelled = f.w < 0f;
                if (speed < 8f) continue;
                if (fuelled && speed > 28f) TrailFire(at);

                // each few metres of ground gets its share once
                long square = ((long)Mathf.FloorToInt(f.x / 5f) << 32) ^ (uint)Mathf.FloorToInt(f.z / 5f);
                if (!trodden.Add(square)) continue;
                Litter(at, speed);
                if (Random.value < 0.75f) Hang(at);
            }

            foreach (Smoulder s in smoulders)
            {
                if (s.time <= 0f) continue;
                s.time -= dt;
                s.clock -= dt;
                if (s.clock > 0f) continue;
                s.clock += 0.85f;
                Color colour = Soil(Random.Range(0.1f, 0.17f) * Mathf.Clamp01(s.time / 15f));
                Emit(haze, s.at + new Vector3(Random.Range(-2.5f, 2.5f), Random.Range(0.4f, 1.4f), Random.Range(-2.5f, 2.5f)),
                    new Vector3(Random.Range(-0.6f, 0.6f), Random.Range(0.15f, 0.7f), Random.Range(-0.6f, 0.6f)),
                    s.size * Random.Range(0.8f, 1.25f), Random.Range(8f, 11f), colour);
            }
        }

        void Litter(Vector3 at, float speed)
        {
            if (litter >= MaxLitter) return;
            Vector3 along = (Vector3)aircraft.velocity * 0.12f;
            along.y = 0f;
            for (int i = 0; i < 3; i++, litter++)
            {
                bool scrap = i == 2 && speed > 20f && Random.value < 0.6f;
                shrapnel.Add(at + new Vector3(Random.Range(-1.5f, 1.5f), 0.4f, Random.Range(-1.5f, 1.5f)),
                    along * Random.value + new Vector3(Random.Range(-7f, 7f), Random.Range(2f, 7f), Random.Range(-7f, 7f)),
                    scrap ? Random.Range(0.18f, 0.55f) : Random.Range(0.2f, 0.75f), scrap ? Scrap() : Shrapnel.Kind.Earth);
            }
        }

        void Hang(Vector3 at)
        {
            var s = new Smoulder { at = at, time = Random.Range(40f, 70f), clock = Random.Range(0f, 0.85f), size = Random.Range(3.5f, 6f) };
            if (smoulders.Count < MaxSmoulders) smoulders.Add(s);
            else smoulders[oldest = (oldest + 1) % MaxSmoulders] = s;
        }

        /// <summary>Fuel ground out of a wing or an engine and set off by its own sparks.</summary>
        void TrailFire(Vector3 at)
        {
            if (trailFires.Count >= MaxTrailFires) return;
            foreach (Vector3 other in trailFires)
                if ((other - at).sqrMagnitude < 48f * 48f) return;
            trailFires.Add(at);
            Ignite(-1, at + Vector3.up * 0.2f, Random.Range(0.55f, 1.05f), Random.Range(45f, 80f), true, 0.35f);
            scorch.Add(at, Random.Range(2.2f, 3.6f) * lift);
        }
    }
}
