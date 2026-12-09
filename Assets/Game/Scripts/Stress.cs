using System.Collections.Generic;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// What the wind does to a hurt airframe. Air hitting a part flat at speed, or getting into the hole
    /// where something came off, strips panels and sections away one after another. A sound aircraft
    /// flown normally never gets near it.
    /// </summary>
    public partial class Aircraft
    {
        const int MostStripped = 44;
        const float HoleSpeed = 88f;
        const int MostFrayed = 3;        // sections one torn edge can lose without being flat to the wind
        const float SoundLimit = 110f, TornLimit = 62f, Reach = 4.5f;

        readonly List<float3> wounds = new List<float3>();   // torn places, in the shape it was built

        /// <summary>Sections the wind took in the last step: position, then 1 if it came off the cabin.</summary>
        public readonly List<float4> peels = new List<float4>();

        readonly List<int> exposed = new List<int>();
        readonly List<float> weight = new List<float>();
        readonly List<int> hole = new List<int>();       // which torn joint offered it, or -1
        int[] frayed;
        float strain;
        int stripped;

        /// <summary>How many sections the wind has torn away so far.</summary>
        public int Stripped => stripped;

        void WindStress(float dt)
        {
            peels.Clear();
            if (stripped >= MostStripped) return;
            // only the skin round a tear is easy to peel; the rest of a hurt airframe is as strong as ever
            wounds.Clear();
            foreach (Joint joint in frame.joints)
            {
                if (!joint.torn || joint.name.StartsWith("Gear") || joint.name.Contains("engine") || joint.beams.Count == 0) continue;
                for (int k = 0; k < joint.beams.Count; k += 4) wounds.Add(frame.pos[frame.beams[joint.beams[k]].a]);
            }
            if (airspeed < 40f && wounds.Count == 0) return;
            EnsureFragments();
            exposed.Clear();
            weight.Clear();
            hole.Clear();
            if (frayed == null) frayed = new int[frame.joints.Count];
            float total = 0f;

            // the fuselage: air coming across the barrel rather than along it
            for (int r = 0; r + 1 < frame.rings.Count; r++)
            {
                int[] ring = frame.rings[r];
                float3 here = RingCentre(r, pos), next = RingCentre(r + 1, pos);
                float3 along = next - here;
                float length = math.length(along);
                if (length < 0.3f || length > math.abs(frame.ringZ[r] - frame.ringZ[r + 1]) * 1.6f) continue;
                along /= length;
                float3 v = RingVelocity(r);
                float3 across = v - along * math.dot(v, along);
                float flat = math.length(across);
                // air speed against the broad side of a part that it takes to start peeling it
                float limit = flat > TornLimit && Torn(ring[0]) ? TornLimit : SoundLimit;
                if (flat <= limit || !Airborne(here)) continue;
                float excess = math.min(flat * flat / (limit * limit) - 1f, 5f);
                foreach (int i in ring)
                    if (math.dot((float3)pos[i] - here, across) > 0f) total += Offer(i, excess * 0.3f);
            }

            // wings and tail: air hitting the flat of them
            for (int k = 0; k < panels.Length; k++)
            {
                int4 n = panels[k].n;
                float3 face = math.normalizesafe(math.cross((float3)(pos[n.w] - pos[n.x]), (float3)(pos[n.z] - pos[n.y])));
                float3 v = (vel[n.x] + vel[n.y] + vel[n.z] + vel[n.w]) * 0.25f;
                float flat = math.abs(math.dot(v, face));
                float limit = flat > TornLimit && Torn(n.x) ? TornLimit : SoundLimit;
                if (flat <= limit || !Airborne((float3)pos[n.x])) continue;
                float excess = math.min(flat * flat / (limit * limit) - 1f, 5f);
                for (int c = 0; c < 4; c++) total += Offer(n[c], excess * 0.25f);
            }

            // torn edges: at speed the air gets inside, whichever way the aircraft is pointing
            int index = -1;
            foreach (Joint joint in frame.joints)
            {
                index++;
                if (!joint.torn || joint.name.StartsWith("Gear") || joint.name.Contains("engine") || joint.beams.Count == 0 || frayed[index] >= MostFrayed) continue;
                for (int k = 0; k < joint.beams.Count; k += 5)
                {
                    Beam beam = beams[joint.beams[k]];
                    float speed = math.length(vel[beam.a]);
                    if (speed <= HoleSpeed || !Airborne((float3)pos[beam.a])) continue;
                    float excess = math.min((speed - HoleSpeed) / 40f, 1.5f);
                    total += Offer(beam.a, excess * 0.5f, index);
                    total += Offer(beam.b, excess * 0.5f, index);
                }
            }

            if (total <= 0f)
            {
                strain = math.max(strain - dt, 0f);
                return;
            }
            strain += math.min(total * 0.22f, 7f) * dt;
            while (strain >= 1f && stripped < MostStripped)
            {
                strain -= 1f;
                float pick = chance.NextFloat(total);
                for (int k = 0; k < exposed.Count; k++)
                {
                    pick -= weight[k];
                    if (pick > 0f) continue;
                    if (hole[k] >= 0)
                    {
                        if (frayed[hole[k]] >= MostFrayed) break;
                        frayed[hole[k]]++;
                    }
                    Rip(exposed[k]);
                    break;
                }
            }
        }

        bool Torn(int node)
        {
            float3 at = frame.pos[node];
            foreach (float3 wound in wounds)
                if (math.distancesq(at, wound) < Reach * Reach) return true;
            return false;
        }

        static bool Airborne(float3 p) => p.y - GroundField.BaseHeight(p.x, p.z) > 4f;

        float Offer(int node, float much, int from = -1)
        {
            if (fragmentOf[node] >= 0 || frame.reinforced[node] || frame.part[node] == Part.Gear || IsEngine(frame.part[node])) return 0f;
            exposed.Add(node);
            weight.Add(much);
            hole.Add(from);
            return much;
        }

        /// <summary>A handful of structure round one spot lets go and is carried off by the air.</summary>
        void Rip(int at)
        {
            if (fragmentOf[at] >= 0) return;
            int family = Family(frame.part[at]);
            float size = chance.NextFloat(1.3f, 2.5f);
            var fragment = new Fragment { power = 0.3f, planned = clock, impact = (float3)pos[at] };
            int f = fragments.Count;
            for (int i = 0; i < pos.Length; i++)
            {
                if (fragmentOf[i] >= 0 || frame.reinforced[i] || component[i] != component[at] || frame.part[i] == Part.Gear) continue;
                if (Family(frame.part[i]) != family || math.distance(frame.pos[i], frame.pos[at]) > size) continue;
                fragmentOf[i] = f;
                fragment.nodes.Add(i);
            }
            if (fragment.nodes.Count == 0) return;
            fragments.Add(fragment);
            int before = broken.Length;
            Release(f, false);          // a peel, not a burst: no ground-impact dust and shake
            // marked 2: skin blown off is not a joint failing, or each loss would tear the next one open
            for (int k = before; k < broken.Length; k++)
            {
                Beam lost = beams[broken[k]];
                lost.broken = 2;
                beams[broken[k]] = lost;
            }
            fragment.state = 2;          // keeps its own momentum when it lands
            stripped++;

            float3 middle = 0;
            foreach (int i in fragment.nodes) middle += (float3)pos[i];
            middle /= fragment.nodes.Count;
            peels.Add(new float4(middle, family == 0 ? 1f : 0f));
            float3 away = math.normalizesafe(middle - centre, chance.NextFloat3Direction());
            float3 flap = away * chance.NextFloat(4f, 11f);
            float3 tumble = chance.NextFloat3Direction() * chance.NextFloat(3f, 9f);
            foreach (int i in fragment.nodes) vel[i] = vel[i] * 0.93f + flap + math.cross(tumble, (float3)pos[i] - middle);
        }
    }
}
