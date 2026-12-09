using System.Collections.Generic;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// What an explosion does to the structure: whatever is right there comes apart, a wider ring round it
    /// is cracked and weakened so it gives way afterwards, and everything in reach is thrown outwards.
    /// </summary>
    public partial class Aircraft
    {
        readonly List<float4> blasts = new List<float4>();      // position, size
        readonly List<bool> pierces = new List<bool>();         // goes through the tail too
        int blastsSet;

        /// <summary>Applied during the next step.</summary>
        public void QueueBlast(float3 at, float size, bool pierce = false)
        {
            blasts.Add(new float4(at, size));
            pierces.Add(pierce);
        }

        void ApplyBlasts()
        {
            if (blasts.Count == 0) return;
            EnsureFragments();
            for (int i = 0; i < blasts.Count; i++) Detonate(blasts[i].xyz, blasts[i].w, pierces[i]);
            blasts.Clear();
            pierces.Clear();
        }

        void Detonate(float3 at, float size, bool pierce)
        {
            float inner = 0.6f + 2.8f * size, outer = 3f + 9f * size, shove = outer * 1.35f;
            float salt = math.frac(++blastsSet * 0.7548777f);

            // joints close in give way at once
            foreach (Joint joint in frame.joints)
            {
                if (joint.torn || (joint.armoured && !pierce) || joint.name.StartsWith("Gear")) continue;
                int close = 0;
                foreach (int b in joint.beams)
                    if (math.distance((float3)pos[beams[b].a], at) < inner * 1.25f) close++;
                if (close < 4) continue;
                joint.torn = true;
                joint.rate = 30f;
            }

            // what is right there breaks into pieces
            var inside = new List<int>();
            for (int i = 0; i < pos.Length; i++)
                if (fragmentOf[i] < 0 && (pierce || !frame.reinforced[i]) && frame.part[i] != Part.Gear && math.distance((float3)pos[i], at) < inner) inside.Add(i);
            int first = fragments.Count;
            var seeds = new List<(int node, int fragment)>();
            foreach (int i in inside)
            {
                int family = Family(frame.part[i]);
                int best = -1;
                float nearest = IsEngine(frame.part[i]) ? 2.6f : 2.3f;
                foreach (var seed in seeds)
                {
                    if (Family(frame.part[seed.node]) != family) continue;
                    float d = math.distance(frame.pos[seed.node], frame.pos[i]);
                    if (d < nearest)
                    {
                        nearest = d;
                        best = seed.fragment;
                    }
                }
                if (best < 0)
                {
                    best = fragments.Count;
                    fragments.Add(new Fragment { power = math.saturate(size), planned = clock, impact = at });
                    seeds.Add((i, best));
                }
                fragmentOf[i] = best;
                fragments[best].nodes.Add(i);
            }
            for (int f = first; f < fragments.Count; f++)
            {
                Release(f);
                Fragment fragment = fragments[f];
                fragment.state = 2;
                float3 middle = 0;
                foreach (int i in fragment.nodes) middle += (float3)pos[i];
                middle /= fragment.nodes.Count;
                float3 away = math.normalizesafe(middle - at, chance.NextFloat3Direction());
                float3 push = away * (chance.NextFloat(9f, 20f) + 14f * size);
                push.y = math.abs(push.y) * 0.6f + chance.NextFloat(3f, 10f);
                float3 tumble = chance.NextFloat3Direction() * chance.NextFloat(1f, 5f);
                foreach (int i in fragment.nodes) vel[i] += push + math.cross(tumble, (float3)pos[i] - middle);
            }

            // round that: cracked and weakened
            for (int b = 0; b < beams.Length; b++)
            {
                Beam beam = beams[b];
                var kind = (BeamKind)beam.kind;
                if (beam.broken != 0 || (beam.tough != 0 && !pierce) || kind == BeamKind.Axle || kind == BeamKind.Strut) continue;
                if (shattered[beam.a] && shattered[beam.b]) continue;   // fragments stay solid lumps
                float d = math.distance((float3)(pos[beam.a] + pos[beam.b]) * 0.5f, at);
                if (d >= outer) continue;
                float force = math.saturate(1f - (d - inner) / (outer - inner));
                float luck = math.frac(b * 0.618034f + salt);
                if (luck < force * force * 0.2f)
                {
                    beam.broken = 1;
                    beams[b] = beam;
                    broken.Add(b);
                    continue;
                }
                Beam made = frame.beams[b];
                beam.snap = math.min(beam.snap, made.snap * math.lerp(1f, 0.3f + 0.8f * luck, force));
                beam.yield = math.min(beam.yield, made.yield * math.lerp(1f, 0.45f, force));
                beam.compliance = math.max(beam.compliance, made.compliance * math.lerp(1f, 2.8f, force));
                beams[b] = beam;
            }

            // and everything in reach is thrown outwards
            for (int i = 0; i < pos.Length; i++)
            {
                float3 off = (float3)pos[i] - at;
                float d = math.length(off);
                if (d >= shove) continue;
                float fall = 1f - d / shove;
                float3 away = math.normalizesafe(off, new float3(0, 1, 0));
                vel[i] += (away * 22f + new float3(0, 7f, 0)) * (size * fall * fall);
                if (d < outer) damage[i] = math.min(damage[i] + 0.6f * fall * fall * size, 1.5f);
                burnt[i] = math.min(burnt[i] + 0.55f * fall * fall, 1f);
            }
        }
    }
}
