using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using Random = UnityEngine.Random;

namespace PlaneCrash
{
    /// <summary>The bang, sparks and debris of an engine coming apart, surging or losing its inlet.</summary>
    public partial class Effects
    {
        struct Flung { public Vector3 at, velocity; public float time; }
        struct Fog { public int node; public Vector3 outward; public float time; }

        readonly List<Flung> flung = new List<Flung>();
        readonly List<Fog> fogs = new List<Fog>();
        int rupturesSeen;
        int burst, inletsSeen;                       // one bit per engine
        readonly float[] surgeClock = new float[4];

        /// <summary>A model-space direction or offset as it lies in the world now.</summary>
        Vector3 World(float3 model) => aircraft.right * model.x + aircraft.up * model.y + aircraft.forward * model.z;

        void Engines(float dt)
        {
            for (; rupturesSeen < aircraft.ruptures.Count; rupturesSeen++) Ruptured(aircraft.ruptures[rupturesSeen]);

            for (int e = 0; e < engineSeen.Length; e++)
            {
                EngineSpec spec = aircraft.frame.engines[e];
                Vector3 front = At(spec.front), back = At(spec.back), v = aircraft.vel[spec.front];
                Vector3 axis = (front - back).normalized;

                if (aircraft.InletGone(e) && (inletsSeen & (1 << e)) == 0)
                {
                    inletsSeen |= 1 << e;
                    booms.Add(new Boom { at = front, size = 0.14f, sound = "metal_tear" });
                    jolt = Mathf.Max(jolt, 22f);
                    for (int i = 0; i < 30; i++)
                        shrapnel.Add(front + Random.insideUnitSphere, v * Random.Range(0.7f, 0.95f) + Random.insideUnitSphere * 9f,
                            Random.Range(0.15f, 0.7f), i % 3 == 0 ? Shrapnel.Kind.Metal : Shrapnel.Kind.Paint);
                }

                if (!aircraft.Surging(e) || aircraft.EngineGone(e))
                {
                    surgeClock[e] = 0f;
                    continue;
                }
                surgeClock[e] -= dt;
                if (surgeClock[e] > 0f) continue;
                surgeClock[e] = Random.Range(0.28f, 0.55f);
                booms.Add(new Boom { at = back, size = 0.12f, sound = "engine_surge" });
                flashes.Add(new Flash { at = back, size = 0.06f });
                jolt = Mathf.Max(jolt, 9f);
                Emit(glow, back, v, 4.5f * few, 0.12f, new Color(1f, 0.65f, 0.3f, 0.85f));
                for (int i = 0; i < 9; i++)
                    Emit(flame, back - axis * Random.Range(0f, 2.2f), v * 0.92f - axis * Random.Range(4f, 22f) + Random.insideUnitSphere * 2f,
                        Random.Range(1.1f, 2.4f) * few, Random.Range(0.12f, 0.3f), Blaze());
                for (int i = 0; i < 4; i++)
                    Emit(flame, front + axis * Random.Range(0f, 0.9f), v * 0.95f + axis * Random.Range(2f, 8f) + Random.insideUnitSphere * 2f,
                        Random.Range(0.8f, 1.6f) * few, Random.Range(0.1f, 0.2f), Blaze());
                for (int i = 0; i < 5; i++)
                    Emit(smoke, back, v * 0.4f - axis * 6f + Random.insideUnitSphere * 3f, Random.Range(1.6f, 2.8f) * few, Random.Range(0.8f, 1.6f), Soot(0.55f));
            }

            // the pieces that left, trailing sparks for as long as the eye can follow them
            for (int i = flung.Count - 1; i >= 0; i--)
            {
                Flung piece = flung[i];
                piece.time -= dt;
                piece.at += piece.velocity * dt;
                for (int k = 0; k < 4; k++)
                    Emit(sparks, piece.at - piece.velocity * (dt * k * 0.25f), piece.velocity * 0.85f + Random.insideUnitSphere * 3f,
                        Random.Range(0.12f, 0.26f), Random.Range(0.1f, 0.35f), Spark());
                if (piece.time <= 0f) flung.RemoveAt(i);
                else flung[i] = piece;
            }

            // cabin air rushing out of a hole, misting as it goes
            for (int i = fogs.Count - 1; i >= 0; i--)
            {
                Fog fog = fogs[i];
                fog.time -= dt;
                Vector3 at = At(fog.node), v = aircraft.vel[fog.node];
                for (int k = 0; k < 2; k++)
                    Emit(vapour, at + Random.insideUnitSphere * 0.4f, v * 0.7f + fog.outward * Random.Range(4f, 11f) + Random.insideUnitSphere * 2f,
                        Random.Range(0.8f, 1.8f), Random.Range(0.25f, 0.7f), White(0.5f * Mathf.Clamp01(fog.time)));
                if (fog.time <= 0f) fogs.RemoveAt(i);
                else fogs[i] = fog;
            }
        }

        void Ruptured(Aircraft.Rupture r)
        {
            EngineSpec spec = aircraft.frame.engines[r.engine];
            Vector3 front = At(spec.front), v = aircraft.vel[spec.front];
            Vector3 hub = front - (front - At(spec.back)).normalized * 0.55f;
            Vector3 way = World(r.way);
            Vector3 skin = hub + way * aircraft.FanRadius(r.engine) * 1.2f;

            booms.Add(new Boom { at = hub, size = r.disc ? 0.45f : 0.28f });
            flashes.Add(new Flash { at = skin, size = r.disc ? 0.14f : 0.08f });
            jolt = Mathf.Max(jolt, r.disc ? 75f : 45f);
            Emit(glow, skin, v, 5f, 0.14f, new Color(1f, 0.72f, 0.4f, 0.8f));
            for (int i = 0; i < 55; i++)
                Emit(sparks, skin, v * Random.Range(0.85f, 1f) + (way + Random.insideUnitSphere * 0.4f) * Random.Range(8f, 40f),
                    Random.Range(0.14f, 0.36f), Random.Range(0.25f, 1f), Spark());
            for (int i = 0; i < 18; i++)
                shrapnel.Add(skin + Random.insideUnitSphere * 0.4f, v * Random.Range(0.85f, 1f) + (way + Random.insideUnitSphere * 0.5f) * Random.Range(5f, 28f),
                    Random.Range(0.1f, 0.5f), i % 3 == 0 ? Shrapnel.Kind.Metal : Shrapnel.Kind.Paint);
            for (int i = 0; i < 8; i++)
                Emit(smoke, skin, v * Random.Range(0.35f, 0.7f) + way * Random.Range(1f, 7f) + Random.insideUnitSphere * 3f,
                    Random.Range(1.4f, 3f), Random.Range(0.7f, 1.8f), Soot(0.6f));
            // the blade itself
            Vector3 thrown = v + way * 34f;
            shrapnel.Add(skin, thrown, r.disc ? 1.3f : 0.9f, Shrapnel.Kind.Metal);
            flung.Add(new Flung { at = skin, velocity = thrown, time = 0.45f });

            if ((burst & (1 << r.engine)) == 0)
            {
                burst |= 1 << r.engine;
                if (Random.value < (r.disc ? 0.75f : 0.35f))
                {
                    Ignite(spec.back, At(spec.back), r.disc ? 1.3f : 1f, 40f, false, 0.4f);
                    aircraft.BurnEngine(r.engine, Random.Range(9f, 16f));
                }
                else
                {
                    Part pod = aircraft.frame.part[spec.back];
                    SpillFuel(Underside(spec.back, p => p == pod, 3f));    // streaming, not alight
                }
            }

            if (r.node < 0) return;
            Vector3 hit = hub + World(r.at - r.hub), drift = aircraft.vel[r.node];
            jolt = Mathf.Max(jolt, 55f);
            booms.Add(new Boom { at = hit, size = 0.14f });
            for (int i = 0; i < 35; i++)
                Emit(sparks, hit, drift * Random.Range(0.85f, 1f) + (Random.insideUnitSphere - way * 0.5f) * Random.Range(6f, 22f),
                    Random.Range(0.14f, 0.32f), Random.Range(0.2f, 0.8f), Spark());
            for (int i = 0; i < 22; i++)
                shrapnel.Add(hit + Random.insideUnitSphere * 0.5f, drift * Random.Range(0.8f, 0.98f) + (Random.insideUnitSphere - way * 0.4f) * Random.Range(3f, 14f),
                    Random.Range(0.1f, 0.45f), r.struck == Aircraft.Struck.Fuselage && i < 8 ? (i < 5 ? Shrapnel.Kind.Insulation : Shrapnel.Kind.Paper) : Scrap());

            if (r.struck == Aircraft.Struck.Fuselage) fogs.Add(new Fog { node = r.node, outward = -way, time = 1.8f });
            else if (r.struck == Aircraft.Struck.Wing && Random.value < 0.65f)
            {
                Part wing = aircraft.frame.part[r.node];
                SpillFuel(Underside(r.node, p => p == wing, 3f));
            }
        }
    }
}
