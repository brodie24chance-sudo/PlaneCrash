using System.Collections.Generic;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// Driving into the ground is nothing like a rough landing: the airframe does not bend, it bursts.
    /// Past a speed straight into the surface the structure is divided into small fragments, and each
    /// one lets go as it reaches the ground, so the aircraft disintegrates from the front backwards.
    /// </summary>
    public partial class Aircraft
    {
        /// <summary>Speed into the ground, m/s, above which the structure shatters instead of folding.</summary>
        public const float ShatterSpeed = 76f;
        public static bool ShatterEnabled = true;

        class Fragment
        {
            public readonly List<int> nodes = new List<int>();
            public int state;              // 0 still attached, 1 broken loose, 2 has been scattered
            public float power, planned;
            public float3 impact;
        }

        /// <summary>Where fragments broke loose in the last step: position, then violence 0..1.</summary>
        public readonly List<float4> bursts = new List<float4>();
        public bool[] shattered;

        int[] fragmentOf;
        readonly List<Fragment> fragments = new List<Fragment>();
        Unity.Mathematics.Random chance = new Unity.Mathematics.Random(90817u);
        int hardHits;
        float clock;

        static int Family(Part p) => p <= Part.Tail ? 0 : (int)p;

        void Shatter(float dt)
        {
            bursts.Clear();
            EnsureFragments();
            if (!ShatterEnabled) return;
            clock += dt;

            int hardest = -1;
            int hits = 0;
            for (int i = 0; i < slam.Length; i++)
            {
                if (slam[i] < ShatterSpeed || fragmentOf[i] >= 0 || frame.part[i] == Part.Gear) continue;
                hits++;
                if (hardest < 0 || slam[i] > slam[hardest]) hardest = i;
            }
            hardHits += hits;
            if (hardest >= 0 && hardHits >= 3)
            {
                hardHits = 0;
                Plan(hardest, math.saturate((slam[hardest] - 56f) / 64f));
            }

            for (int f = 0; f < fragments.Count; f++)
            {
                Fragment fragment = fragments[f];
                if (fragment.state == 2) continue;
                float clearance = float.MaxValue, struck = 0f;
                foreach (int i in fragment.nodes)
                {
                    float3 p = (float3)pos[i];
                    clearance = math.min(clearance, p.y - GroundField.BaseHeight(p.x, p.z));
                    struck = math.max(struck, slam[i]);
                }
                bool overdue = fragment.power > 0.7f && clock - fragment.planned > 0.45f;
                if (fragment.state == 0 && (clearance < 4.5f || struck > 15f || overdue)) Release(f);
                if (fragment.state == 1 && (struck > 6f || clearance < 1.2f)) Scatter(fragment);
            }
        }

        void EnsureFragments()
        {
            if (fragmentOf != null) return;
            fragmentOf = new int[pos.Length];
            shattered = new bool[pos.Length];
            for (int i = 0; i < fragmentOf.Length; i++) fragmentOf[i] = -1;
        }

        /// <summary>Marks out fragments round a hit: small close to it, bigger farther away.</summary>
        void Plan(int hit, float power)
        {
            float reach = math.lerp(11f, 62f, power);
            float3 centre = frame.pos[hit];
            var inside = new List<int>();
            for (int i = 0; i < pos.Length; i++)
                if (fragmentOf[i] < 0 && !frame.reinforced[i] && frame.part[i] != Part.Gear && component[i] == component[hit] && math.distance(frame.pos[i], centre) < reach) inside.Add(i);
            if (inside.Count == 0) return;

            for (int i = inside.Count - 1; i > 0; i--)
            {
                int j = chance.NextInt(i + 1);
                (inside[i], inside[j]) = (inside[j], inside[i]);
            }
            var seeds = new List<(int node, int fragment)>();
            foreach (int i in inside)
            {
                int family = Family(frame.part[i]);
                float away = math.distance(frame.pos[i], centre) / reach;
                float spacing = math.lerp(2.4f, 4.6f, away) * math.lerp(1.5f, 1f, power);
                if (IsEngine(frame.part[i])) spacing = 2.6f;
                int best = -1;
                float nearest = spacing;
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
                    fragments.Add(new Fragment { power = power, planned = clock, impact = (float3)pos[hit] });
                    seeds.Add((i, best));
                }
                fragmentOf[i] = best;
                fragments[best].nodes.Add(i);
            }
        }

        void Release(int f, bool burst = true)
        {
            Fragment fragment = fragments[f];
            fragment.state = 1;
            foreach (int i in fragment.nodes)
            {
                shattered[i] = true;
                damage[i] = math.clamp(damage[i], 0.35f, 0.85f);
            }
            for (int b = 0; b < beams.Length; b++)
            {
                Beam beam = beams[b];
                if (beam.broken != 0 || beam.kind == (int)BeamKind.Axle) continue;
                bool a = fragmentOf[beam.a] == f, c = fragmentOf[beam.b] == f;
                if (a && c)
                {
                    // what is left holds its shape: broken pieces of aircraft, not wads of foil
                    Beam made = frame.beams[b];
                    beam.snap = made.snap * 2.5f;
                    beam.yield = made.yield * 3f;
                    beam.compliance = made.compliance;
                    beams[b] = beam;
                }
                else if (a || c)
                {
                    beam.broken = 1;
                    beams[b] = beam;
                    broken.Add(b);
                }
            }
            float3 middle = 0;
            foreach (int i in fragment.nodes) middle += (float3)pos[i];
            if (burst) bursts.Add(new float4(middle / fragment.nodes.Count, fragment.power));
        }

        /// <summary>One shove outwards as a loose fragment meets the ground, mostly along it.</summary>
        void Scatter(Fragment fragment)
        {
            fragment.state = 2;
            float3 middle = 0;
            float lift = 0f;
            foreach (int i in fragment.nodes)
            {
                float3 p = (float3)pos[i];
                middle += p;
                lift = math.max(lift, ground.Height(p.x, p.z) + info[i].radius + 0.25f - p.y);
            }
            middle /= fragment.nodes.Count;

            float2 out2 = math.normalizesafe(middle.xz - fragment.impact.xz, chance.NextFloat2Direction());
            out2 = math.normalizesafe(out2 + chance.NextFloat2Direction() * 0.65f, out2);
            float speed = math.lerp(6f, 23f, fragment.power) * chance.NextFloat(0.3f, 1.15f);
            var push = new float3(out2.x * speed, chance.NextFloat(3f, 11f) * math.lerp(0.5f, 1f, fragment.power), out2.y * speed);
            float3 tumble = chance.NextFloat3Direction() * chance.NextFloat(0.5f, 3f);
            lift = math.min(lift, 3f);
            foreach (int i in fragment.nodes)
            {
                pos[i] += new double3(0, lift, 0);
                prev[i] = pos[i];
                vel[i] = push + math.cross(tumble, (float3)pos[i] - middle);
            }
        }
    }
}
