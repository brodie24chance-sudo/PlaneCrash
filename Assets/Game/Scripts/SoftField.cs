using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// Landing gear is built for pavement. Put it down hard on anything else and the wheels dig in and the
    /// legs fold up under the aircraft, which then drops onto its belly.
    /// </summary>
    public partial class Aircraft
    {
        const float SoftBuckle = 4.2f;      // wheel impact off pavement that folds a leg, m/s (about 3.3 of sink)
        const float SoftTear = 0.75f;       // and off pavement it takes this much less to rip one off
        const float FoldedAt = 0.72f;       // how far up the retraction path a folded leg ends

        float[] buckle;                     // 0 sound, rising to 1 as it folds; -1 while sound

        public bool GearBuckled(int leg) => buckle != null && buckle[leg] >= 0f;

        void SoftLandings()
        {
            for (int l = 0; l < frame.gear.Count; l++)
            {
                if (!legAttached[l] || GearBuckled(l) || LegPosition(l) > 0.4f) continue;
                GearLeg leg = frame.gear[l];
                float needs = SoftBuckle;
                foreach (Joint joint in frame.joints)
                    if (joint.name == leg.name) needs = math.min(needs, joint.limit * 0.7f);
                foreach (int w in leg.wheels)
                {
                    if (soil[w].w > 0.5f || slam[w] <= needs) continue;
                    if (buckle == null)
                    {
                        buckle = new float[frame.gear.Count];
                        for (int k = 0; k < buckle.Length; k++) buckle[k] = -1f;
                    }
                    buckle[l] = 0f;
                    break;
                }
            }
        }

        /// <summary>Where the struts of a leg are set to: its lever position, or part way up if folded.</summary>
        float LegShape(int leg, float dt)
        {
            float up = LegPosition(leg);
            if (!GearBuckled(leg)) return up;
            buckle[leg] = math.min(buckle[leg] + dt * 2.2f, 1f);
            return math.max(up, buckle[leg] * FoldedAt);
        }
    }
}
