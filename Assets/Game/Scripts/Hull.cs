using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace PlaneCrash
{
    /// <summary>
    /// A rough solid shape round the wreck for flame and smoke to bump into, so they run along the skin
    /// and curl round it instead of slicing through. Built from the airframe's own nodes every frame.
    /// </summary>
    public class Hull : IDisposable
    {
        public struct Capsule
        {
            public float3 a, b, va, vb;
            public float radius;
        }

        NativeArray<Capsule> capsules;
        NativeArray<ParticleSystem.Particle> particles;
        int count;
        float3 low, high;

        public Hull(int mostParticles)
        {
            capsules = new NativeArray<Capsule>(96, Allocator.Persistent);
            particles = new NativeArray<ParticleSystem.Particle>(mostParticles, Allocator.Persistent);
        }

        public void Build(Aircraft aircraft)
        {
            count = 0;
            low = float.MaxValue;
            high = float.MinValue;
            var frame = aircraft.frame;
            var pos = aircraft.pos;
            var vel = aircraft.vel;

            // the barrel, two ring spacings at a time
            for (int r = 0; r + 2 < frame.rings.Count; r += 2)
            {
                float3 a = Middle(aircraft, frame.rings[r], out float3 va, out float ra);
                float3 b = Middle(aircraft, frame.rings[r + 2], out float3 vb, out float rb);
                if (math.distance(a, b) > math.abs(frame.ringZ[r] - frame.ringZ[r + 2]) * 1.5f) continue;
                Add(a, b, va, vb, math.min((ra + rb) * 0.5f, frame.barrelHull));
            }
            // wings and tail, down the middle of each lifting panel
            for (int k = 0; k < aircraft.panels.Length; k++)
            {
                Panel p = aircraft.panels[k];
                float3 a = (float3)(pos[p.n.x] + pos[p.n.z]) * 0.5f, b = (float3)(pos[p.n.y] + pos[p.n.w]) * 0.5f;
                if (math.distance(a, b) > p.restSpan * 1.6f) continue;
                float chord = math.distance((float3)pos[p.n.x], (float3)pos[p.n.z]);
                Add(a, b, (vel[p.n.x] + vel[p.n.z]) * 0.5f, (vel[p.n.y] + vel[p.n.w]) * 0.5f, math.clamp(chord * 0.28f, 0.35f, 1.4f));
            }
            for (int e = 0; e < frame.engines.Count; e++)
            {
                EngineSpec spec = frame.engines[e];
                float3 a = (float3)pos[spec.front], b = (float3)pos[spec.back];
                if (math.distance(a, b) > frame.engineHullLength) continue;
                Add(a, b, vel[spec.front], vel[spec.back], frame.engineHull);
            }
        }

        static float3 Middle(Aircraft aircraft, int[] ring, out float3 velocity, out float radius)
        {
            float3 at = 0;
            velocity = 0;
            foreach (int i in ring)
            {
                at += (float3)aircraft.pos[i];
                velocity += aircraft.vel[i];
            }
            at /= ring.Length;
            velocity /= ring.Length;
            radius = 0f;
            foreach (int i in ring) radius += math.distance((float3)aircraft.pos[i], at);
            radius /= ring.Length;
            return at;
        }

        void Add(float3 a, float3 b, float3 va, float3 vb, float radius)
        {
            if (count >= capsules.Length) return;
            capsules[count++] = new Capsule { a = a, b = b, va = va, vb = vb, radius = radius };
            low = math.min(low, math.min(a, b) - radius - 2f);
            high = math.max(high, math.max(a, b) + radius + 2f);
        }

        /// <summary>The few parts of the airframe closest to a spot, for the volume shader to keep clear of.</summary>
        public int Near(Vector3 at, float reach, Vector4[] a, Vector4[] b)
        {
            float3 p = at;
            int found = 0;
            for (int k = 0; k < count; k++)
            {
                Capsule c = capsules[k];
                float3 along = c.b - c.a;
                float t = math.saturate(math.dot(p - c.a, along) / math.max(math.lengthsq(along), 1e-4f));
                float gap = math.distance(p, c.a + along * t) - c.radius - reach;
                if (gap > 0f) continue;
                int slot = found;
                if (found == a.Length)
                {
                    slot = 0;
                    for (int i = 1; i < a.Length; i++)
                        if (gaps[i] > gaps[slot]) slot = i;
                    if (gap >= gaps[slot]) continue;
                }
                else found++;
                gaps[slot] = gap;
                a[slot] = new Vector4(c.a.x, c.a.y, c.a.z, c.radius);
                b[slot] = new Vector4(c.b.x, c.b.y, c.b.z, 0f);
            }
            return found;
        }

        readonly float[] gaps = new float[8];

        public void Deflect(ParticleSystem system)
        {
            if (count == 0 || system.particleCount == 0) return;
            int got = system.GetParticles(particles);
            new Push { particles = particles, capsules = capsules, count = count, low = low, high = high }.Schedule(got, 128).Complete();
            system.SetParticles(particles, got);
        }

        public void Dispose()
        {
            capsules.Dispose();
            particles.Dispose();
        }

        [BurstCompile]
        struct Push : IJobParallelFor
        {
            public NativeArray<ParticleSystem.Particle> particles;
            [ReadOnly] public NativeArray<Capsule> capsules;
            public int count;
            public float3 low, high;

            public void Execute(int i)
            {
                ParticleSystem.Particle particle = particles[i];
                float3 x = particle.position;
                if (math.any(x < low) || math.any(x > high)) return;
                float3 v = particle.velocity;
                float margin = math.min(particle.startSize * 0.28f, 1.5f);
                bool touched = false;
                for (int k = 0; k < count; k++)
                {
                    Capsule c = capsules[k];
                    float3 along = c.b - c.a;
                    float t = math.saturate(math.dot(x - c.a, along) / math.max(math.lengthsq(along), 1e-4f));
                    float3 nearest = c.a + along * t;
                    float3 off = x - nearest;
                    float d = math.length(off), reach = c.radius + margin;
                    if (d >= reach) continue;
                    float3 n = d > 1e-3f ? off / d : new float3(0, 1, 0);
                    x = nearest + n * math.lerp(d, reach, 0.6f);
                    // lose the speed into the skin, keep the speed along it
                    float3 surface = math.lerp(c.va, c.vb, t);
                    float3 relative = v - surface;
                    float into = math.dot(relative, n);
                    if (into < 0f) relative -= n * (into * 1.15f);
                    v = surface + relative;
                    touched = true;
                    touched = true;
                }
                if (!touched) return;
                particle.position = x;
                // what touches it is steered along the skin, but no puff is thrown forward at flying speed
                float3 change = v - (float3)particle.velocity;
                float much = math.length(change);
                particle.velocity = (float3)particle.velocity + change * math.min(1f, 3.5f / math.max(much, 1e-3f));
                particles[i] = particle;
            }
        }
    }
}
