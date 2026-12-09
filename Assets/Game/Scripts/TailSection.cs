using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// The tail from the aft pressure bulkhead back to the APU, with the fin, is the strongest part of an
    /// airliner. It can still come off the rest in one piece, but a crash does not break it up. Only
    /// something asked for from the failures menu takes it apart.
    /// </summary>
    public partial class Airframe
    {
        public bool[] reinforced;            // nodes in the tail section and fin
        public int tailEnd;                  // the node at the very back

        void ReinforceTail()
        {
            float finFront = float.MinValue;
            foreach (int n in finStations[0]) finFront = math.max(finFront, pos[n].z);

            // the last break ahead of the fin is where the tail section starts; there are none behind it
            float bulkhead = float.MaxValue;
            foreach (Joint j in joints)
            {
                if (!j.name.StartsWith("fuselage")) continue;
                float z = ringZ[rings.IndexOf(j.a1)];
                if (z > finFront) bulkhead = math.min(bulkhead, z);
            }
            joints.RemoveAll(j => j.name.StartsWith("fuselage") && ringZ[rings.IndexOf(j.a1)] < finFront);

            reinforced = new bool[pos.Count];
            for (int i = 0; i < pos.Count; i++)
                reinforced[i] = part[i] == Part.Fin || part[i] == Part.EngineC || (IsFuselage(i) && pos[i].z < bulkhead - 0.1f);

            var parting = new HashSet<int>();       // the break at the bulkhead has to be able to part
            foreach (Joint j in joints)
                if (j.name.StartsWith("fuselage")) parting.UnionWith(j.beams);

            // that break is ragged: only what stays with the tip of the tail when it parts is tail section
            var joined = new bool[pos.Count];
            joined[tailTip] = true;
            for (bool more = true; more;)
            {
                more = false;
                for (int b = 0; b < beams.Count; b++)
                {
                    Beam beam = beams[b];
                    if (joined[beam.a] == joined[beam.b] || !reinforced[beam.a] || !reinforced[beam.b] || parting.Contains(b)) continue;
                    joined[beam.a] = joined[beam.b] = true;
                    more = true;
                }
            }
            reinforced = joined;
            tailEnd = tailTip;

            for (int b = 0; b < beams.Count; b++)
            {
                Beam beam = beams[b];
                if (!reinforced[beam.a] || !reinforced[beam.b] || parting.Contains(b)) continue;
                beam.tough = 1;
                beam.yield *= 2.5f;
                beams[b] = beam;
            }

            Named("fin").armoured = true;
            for (int e = 0; e < engineJoints.Count; e++)
                if (part[engines[e].start] == Part.EngineC) engineJoints[e].armoured = true;
        }
    }

    public partial class Aircraft
    {
        const float TailDamage = 0.4f;       // as crumpled as the tail section ever gets
        const float TailShock = 45f;         // m/s: after a harder hit than this the tail is held in shape
        const float TailGrip = 0.06f;        // share of the way back to the built shape, every substep

        NativeArray<float> tailWeight;       // mass of each node of the tail section still in one piece
        bool tailShaken;

        /// <summary>
        /// Strong members alone still let a tail fold over on itself in a dive. After a violent hit, what is
        /// left of it is also eased back towards the shape it was built in. Flying and landing never get here.
        /// </summary>
        float HoldTail()
        {
            // a wing leaving at speed wrenches the whole airframe as hard as any impact
            if (!tailShaken)
                foreach (Joint joint in frame.joints) tailShaken |= joint.torn && joint.name.Contains("wing");
            if (!tailShaken) return 0f;
            int end = component[frame.tailEnd];
            for (int i = 0; i < pos.Length; i++)
                tailWeight[i] = frame.reinforced[i] && component[i] == end ? frame.mass[i] : 0f;
            return TailGrip;
        }
    }
}
