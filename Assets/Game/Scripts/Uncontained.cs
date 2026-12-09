using System.Collections.Generic;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// Engines coming apart from the inside. A fan blade, or the whole disc, breaks out through the
    /// cowling and carries on in the plane of the fan, so it can end up in the fuselage, a wing or the
    /// tail. Also the lesser troubles: a compressor surge, and an inlet cowling torn away.
    /// </summary>
    public partial class Aircraft
    {
        public enum Struck { Nothing, Fuselage, Wing, Tail }

        /// <summary>One piece leaving an engine. Everything is in model space.</summary>
        public struct Rupture
        {
            public int engine;
            public float3 hub;        // centre of the fan
            public float3 axis;       // forward along the engine
            public float3 way;        // the way the piece went
            public float3 at;         // where it struck
            public int node;          // nearest node to that spot, -1 for a miss
            public Struck struck;
            public bool disc;         // the whole disc went, not one blade
        }

        public readonly List<Rupture> ruptures = new List<Rupture>();

        struct Burst3 { public int engine; public bool disc; public float3 aim; }

        readonly List<Burst3> breaking = new List<Burst3>();
        bool[] fanGone, inletGone;
        float[] surge;

        public bool FanGone(int e) => fanGone != null && fanGone[e];
        public bool InletGone(int e) => inletGone != null && inletGone[e];
        public bool Surging(int e) => surge != null && surge[e] > 0f;

        float3 EngineAxis(int e) => math.normalize(frame.pos[frame.engines[e].front] - frame.pos[frame.engines[e].back]);

        /// <summary>The centre of the fan, a little way back inside the inlet, in model space.</summary>
        public float3 FanHub(int e) => frame.pos[frame.engines[e].front] - EngineAxis(e) * 0.55f;

        public float FanRadius(int e) => engineRadius[e] * 0.8f;

        int RingNear(float z)
        {
            int best = 0;
            for (int r = 1; r < frame.ringZ.Count; r++)
                if (math.abs(frame.ringZ[r] - z) < math.abs(frame.ringZ[best] - z)) best = r;
            return best;
        }

        float3 RingShape(int ring, out float radius)
        {
            float3 centre0 = 0;
            foreach (int i in frame.rings[ring]) centre0 += frame.pos[i] / frame.rings[ring].Length;
            radius = 0f;
            foreach (int i in frame.rings[ring]) radius += math.distance(frame.pos[i].xy, centre0.xy) / frame.rings[ring].Length;
            return centre0;
        }

        /// <summary>
        /// The way from an engine's fan into the fuselage. Aimed a little high of the middle: a line
        /// straight at the middle from a wing engine is stopped by the wing.
        /// </summary>
        public float3 TowardBody(int e)
        {
            float3 hub = FanHub(e);
            float3 way = RingShape(RingNear(hub.z), out _) - hub;
            way.z = 0f;
            way = math.normalizesafe(way, new float3(0, -1, 0));
            if (math.abs(hub.x) < 1f) return way;      // the tail engine sits right on the fuselage
            return Turned(way, math.sign(way.x) * math.radians(10f));
        }

        static float3 Turned(float3 way, float by) => math.mul(quaternion.RotateZ(by), way);

        /// <summary>
        /// Breaks a blade (or the disc) out of a fan. A direction in the fan's plane can be given,
        /// otherwise it is chance, leaning towards the fuselage about one time in three.
        /// </summary>
        public bool ThrowBlade(int e, bool disc = false, float3 aim = default)
        {
            if (EngineGone(e) || FanGone(e)) return false;
            if (fanGone == null) fanGone = new bool[engineRunning.Length];
            fanGone[e] = true;
            engineRunning[e] = false;
            if (surge != null) surge[e] = 0f;
            breaking.Add(new Burst3 { engine = e, disc = disc, aim = aim });      // takes effect in the next step
            return true;
        }

        /// <summary>The air through the engine stalls: a few seconds of bangs and flame.</summary>
        public void Surge(int e)
        {
            if (!engineRunning[e]) return;
            if (surge == null) surge = new float[engineRunning.Length];
            surge[e] = 2.6f;
        }

        public void TearInlet(int e)
        {
            if (EngineGone(e)) return;
            if (inletGone == null) inletGone = new bool[engineRunning.Length];
            inletGone[e] = true;
        }

        void EngineTroubles(float dt, ref float4 thrust)
        {
            for (int e = 0; e < engineRunning.Length; e++)
            {
                if (Surging(e))
                {
                    surge[e] -= dt;
                    if (math.frac(surge[e] * 2.3f) < 0.55f) thrust[e] *= 0.15f;
                    if (surge[e] <= 0f && engineRunning[e] && chance.NextFloat() < 0.35f) engineRunning[e] = false;
                }
                // the ragged front of a bare engine drags, on that side only
                if (InletGone(e) && !EngineGone(e))
                    thrust[e] -= frame.maxThrust * 0.12f * math.min(airspeed * airspeed / 14400f, 1.8f);
            }
        }

        /// <summary>Pieces that broke loose since the last step: where they go and what they hit.</summary>
        void BurstFans()
        {
            foreach (Burst3 burst in breaking)
            {
                int e = burst.engine;
                if (EngineGone(e)) continue;
                EngineSpec spec = frame.engines[e];
                for (int i = spec.start; i < spec.start + spec.count; i++) damage[i] = math.min(damage[i] + 0.1f, 1.2f);

                float3 body = TowardBody(e), first = burst.aim;
                if (math.lengthsq(first) < 0.01f)
                {
                    float angle = chance.NextFloat(0f, math.PI * 2f);
                    first = chance.NextFloat() < 0.3f ? Turned(body, chance.NextFloat(-0.1f, 0.1f)) : new float3(math.cos(angle), math.sin(angle), 0f);
                }
                int pieces = burst.disc ? 3 : 1;
                for (int p = 0; p < pieces; p++)
                {
                    float3 way = p == 0 ? first : Turned(first, p * 2.094f + chance.NextFloat(-0.4f, 0.4f));
                    if (p == 1) way = Turned(body, chance.NextFloat(-0.08f, 0.08f));   // a disc always reaches the body
                    way.z = -chance.NextFloat(0.03f, 0.22f);
                    var rupture = new Rupture
                    {
                        engine = e, hub = FanHub(e), axis = EngineAxis(e), way = math.normalize(way), node = -1, disc = burst.disc
                    };
                    Trace(ref rupture);
                    if (rupture.struck != Struck.Nothing) Strike(rupture);
                    ruptures.Add(rupture);
                }
                // the tail engine's debris is what cut every hydraulic line at Sioux City
                if (e == frame.hydraulicEngine && (burst.disc || chance.NextFloat() < 0.3f)) LoseHydraulics();
            }
            breaking.Clear();
        }

        /// <summary>Follows a piece out from the fan to the first thing in its way.</summary>
        void Trace(ref Rupture r)
        {
            float nose = frame.ringZ[0], tail = frame.ringZ[frame.ringZ.Count - 1];
            for (float t = FanRadius(r.engine) + 0.3f; t < 13f; t += 0.2f)
            {
                float3 p = r.hub + r.way * t;
                if (p.z < nose && p.z > tail)
                {
                    float3 middle = RingShape(RingNear(p.z), out float radius);
                    if (math.distance(p.xy, middle.xy) <= radius)
                    {
                        r.struck = Struck.Fuselage;
                        r.at = p;
                        float closest = float.MaxValue;
                        for (int i = 0; i < frame.pos.Count; i++)
                        {
                            float d = math.distancesq(frame.pos[i], p);
                            if (frame.part[i] <= Part.Tail && d < closest) { closest = d; r.node = i; }
                        }
                        return;
                    }
                }
                for (int i = 0; i < frame.pos.Count; i++)
                {
                    Part part = frame.part[i];
                    bool wing = part == Part.WingL || part == Part.WingR;
                    if (!wing && part != Part.StabL && part != Part.StabR && part != Part.Fin) continue;
                    if (math.distancesq(frame.pos[i], p) > 0.5f) continue;
                    r.struck = wing ? Struck.Wing : Struck.Tail;
                    r.at = frame.pos[i];
                    r.node = i;
                    return;
                }
            }
        }

        /// <summary>
        /// Punched through: the metal round the spot buckles and a few members are cut. Deliberately
        /// only a few, so that one fragment never starts the whole airframe coming apart.
        /// </summary>
        void Strike(Rupture r)
        {
            Part struck = frame.part[r.node];
            bool Same(int i) => struck <= Part.Tail ? frame.part[i] <= Part.Tail : frame.part[i] == struck;
            for (int i = 0; i < frame.pos.Count; i++)
            {
                if (!Same(i)) continue;
                float far = math.distance(frame.pos[i], r.at);
                if (far < 1.9f) damage[i] = math.min(damage[i] + (1f - far / 1.9f) * 0.6f, 1.2f);
            }

            var mounts = new HashSet<int>();
            foreach (var list in frame.engineMounts)
                foreach (int b in list) mounts.Add(b);
            int cut = 0;
            for (int k = 0; k < beams.Length && cut < 4; k++)
            {
                Beam beam = beams[k];
                if (beam.broken != 0 || !Same(beam.a) || !Same(beam.b) || mounts.Contains(k)) continue;
                if (math.distance((frame.pos[beam.a] + frame.pos[beam.b]) * 0.5f, r.at) > 1.2f) continue;
                if ((math.hash(new int2(k, 7)) & 1) == 0) continue;
                beam.broken = 1;
                beams[k] = beam;
                broken.Add(k);
                cut++;
                if (impacts.Length < impacts.Capacity) impacts.Add(new float4((float3)pos[beam.a], -45f));
            }
        }
    }
}
