using System.Collections.Generic;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// An engine letting go in flight. Still pushing, it drives forward, noses up and goes over the top
    /// of the wing instead of dropping away, takes a bite out of the leading edge on the way, and
    /// cartwheels off behind.
    /// </summary>
    public partial class Aircraft
    {
        public struct Loss
        {
            public int engine;
            public int stub;           // lowest node of the airframe it hung from
            public bool flew;          // it came off in flight rather than against the ground
        }

        /// <summary>Engines that have come off, oldest first.</summary>
        public readonly List<Loss> losses = new List<Loss>();
        /// <summary>Bites out of the skin: centre in model space, then radius.</summary>
        public readonly List<float4> gouges = new List<float4>();

        class Departure
        {
            public bool gone, flying, bitten;
            public float time, since = 100f;
            public float3 restHub, restStub, edge;      // model space
            public int[] stubs;
            public float3[] last;
        }

        Departure[] departures;

        const float FlipSeconds = 1.25f;
        // when; where it is from where it hung (outboard, up, forward); how it has turned (nose up, yaw, roll), degrees
        static readonly float[] KeyTime = { 0f, 0.2f, 0.45f, 0.7f, 0.95f, FlipSeconds };
        static readonly float3[] KeyShift =
        {
            new float3(0, 0, 0), new float3(0, 0.4f, 1.3f), new float3(0, 2.8f, 1.1f),
            new float3(0, 5.0f, -0.9f), new float3(0.3f, 5.5f, -3.8f), new float3(1f, 5.0f, -7.4f)
        };
        static readonly float3[] KeyTurn =
        {
            new float3(0, 0, 0), new float3(22, 0, 0), new float3(65, 0, 4),
            new float3(128, 7, 14), new float3(210, 18, 45), new float3(305, 34, 100)
        };

        void BuildDepartures()
        {
            departures = new Departure[frame.engines.Count];
            for (int e = 0; e < departures.Length; e++)
            {
                var d = departures[e] = new Departure();
                EngineSpec spec = frame.engines[e];
                d.restHub = (frame.pos[spec.front] + frame.pos[spec.back]) * 0.5f;
                var stubs = new List<int>();
                foreach (int b in frame.engineMounts[e])
                {
                    Beam beam = frame.beams[b];
                    int node = IsEngine(frame.part[beam.a]) ? beam.b : beam.a;
                    if (!stubs.Contains(node)) stubs.Add(node);
                }
                d.stubs = stubs.ToArray();
                foreach (int i in stubs) d.restStub += frame.pos[i] / stubs.Count;
                d.last = new float3[spec.count];

                // the leading edge just above where it hangs
                Part hung = frame.part[stubs[0]];
                d.edge = d.restStub;
                float forwardmost = float.MinValue;
                for (int i = 0; i < frame.pos.Count; i++)
                    if (frame.part[i] == hung && math.abs(frame.pos[i].x - d.restHub.x) < 1.2f && frame.pos[i].z > forwardmost)
                    {
                        forwardmost = frame.pos[i].z;
                        d.edge = frame.pos[i] - new float3(0, 0, 0.35f);
                    }
            }
        }

        public bool EngineGone(int e) => departures[e].gone;

        /// <summary>Still on its way past the wing, so nothing may collide with it.</summary>
        bool Passing(int e) => departures[e].flying || departures[e].since < 0.25f;

        /// <summary>Lets go of one engine, as if its mounts had failed.</summary>
        public void TearEngine(int e) => frame.engineJoints[e].torn = true;

        void CheckEngines(float dt)
        {
            for (int e = 0; e < departures.Length; e++)
            {
                Departure d = departures[e];
                if (d.gone)
                {
                    if (!d.flying) d.since += dt;
                    continue;
                }
                Joint joint = frame.engineJoints[e];
                int intact = 0;
                foreach (int b in frame.engineMounts[e])
                    if (beams[b].broken == 0) intact++;
                if (!joint.torn && intact > 0) continue;

                d.gone = true;
                joint.torn = true;
                engineRunning[e] = false;
                foreach (int b in frame.engineMounts[e])
                {
                    Beam beam = beams[b];
                    if (beam.broken != 0) continue;
                    beam.broken = 1;
                    beams[b] = beam;
                    broken.Add(b);
                }

                EngineSpec spec = frame.engines[e];
                int stub = d.stubs[0];
                foreach (int i in d.stubs)
                    if (frame.pos[i].y < frame.pos[stub].y) stub = i;
                bool inFlight = altitude > 12f && airspeed > 50f;
                losses.Add(new Loss { engine = e, stub = stub, flew = inFlight });

                Part hung = frame.part[stub];
                bool underWing = hung == Part.WingL || hung == Part.WingR;
                bool wingOn = component[stub] == component[frame.rings[ringMid][0]];
                bool whole = math.distance((float3)pos[spec.front], (float3)pos[spec.back]) < engineLength[e] * 1.15f;
                if (!inFlight || !underWing || !wingOn || !whole || frame.buriedEngines) continue;

                d.flying = true;
                d.time = 0f;
                d.since = 0f;
                for (int i = spec.start; i < spec.start + spec.count; i++)
                {
                    bulk[i] = 3;
                    d.last[i - spec.start] = (float3)pos[i];
                }
            }
        }

        static float3 Spline(float3[] keys, float t)
        {
            int i = 0;
            while (i < KeyTime.Length - 2 && t > KeyTime[i + 1]) i++;
            float u = math.saturate((t - KeyTime[i]) / (KeyTime[i + 1] - KeyTime[i]));
            float3 a = keys[math.max(i - 1, 0)], b = keys[i], c = keys[i + 1], e = keys[math.min(i + 2, keys.Length - 1)];
            return b + 0.5f * u * (c - a + u * (2f * a - 5f * b + 4f * c - e + u * (3f * (b - c) + e - a)));
        }

        /// <summary>Carries a departing engine up and over the wing, then hands it back to the physics.</summary>
        void FlyOff(float dt)
        {
            for (int e = 0; e < departures.Length; e++)
            {
                Departure d = departures[e];
                if (!d.flying) continue;
                EngineSpec spec = frame.engines[e];
                d.time += dt;
                float t = math.min(d.time, FlipSeconds);
                float side = d.restHub.x < 0 ? -1f : 1f;

                float3 anchor = 0;
                foreach (int i in d.stubs) anchor += (float3)pos[i] / d.stubs.Length;
                float3 shift = Spline(KeyShift, t) * frame.flipScale;
                shift.x *= side;
                float3 turn = math.radians(Spline(KeyTurn, t));
                quaternion q = quaternion.Euler(-turn.x, turn.y * side, turn.z * side);

                for (int i = spec.start; i < spec.start + spec.count; i++)
                {
                    float3 local = d.restHub - d.restStub + shift + math.mul(q, frame.pos[i] - d.restHub);
                    float3 p = anchor + right * local.x + up * local.y + forward * local.z;
                    vel[i] = (p - d.last[i - spec.start]) / dt;
                    d.last[i - spec.start] = p;
                    pos[i] = (double3)p;
                    prev[i] = pos[i];
                }

                if (!d.bitten && d.time > 0.55f)
                {
                    d.bitten = true;
                    Bite(d);
                }
                if (d.time < FlipSeconds) continue;

                d.flying = false;
                float3 hub = (float3)((pos[spec.front] + pos[spec.back]) * 0.5);
                float3 away = velocity - forward * 15f + right * (side * 6f) - up * 2f;
                float3 spin = right * -7.5f + up * (side * 3.5f) + forward * (side * 4.5f);
                for (int i = spec.start; i < spec.start + spec.count; i++)
                {
                    bulk[i] = 2;
                    vel[i] = away + math.cross(spin, (float3)pos[i] - hub);
                }
            }
        }

        /// <summary>The leading edge it clipped on the way over: buckled and torn, but the wing holds.</summary>
        void Bite(Departure d)
        {
            Part hung = frame.part[d.stubs[0]];
            gouges.Add(new float4(d.edge, 1.4f));
            for (int i = 0; i < frame.pos.Count; i++)
            {
                if (frame.part[i] != hung) continue;
                float far = math.distance(frame.pos[i], d.edge);
                if (far < 2.8f) damage[i] = math.min(damage[i] + (1f - far / 2.8f) * 1.1f, 1.2f);
            }
            int cut = 0;
            for (int k = 0; k < beams.Length && cut < 6; k++)
            {
                Beam beam = beams[k];
                if (beam.broken != 0 || frame.part[beam.a] != hung || frame.part[beam.b] != hung) continue;
                if (math.distance((frame.pos[beam.a] + frame.pos[beam.b]) * 0.5f, d.edge) > 1.7f) continue;
                if ((math.hash(new int2(k, 5)) & 1) == 0) continue;
                beam.broken = 1;
                beams[k] = beam;
                broken.Add(k);
                cut++;
                if (impacts.Length < impacts.Capacity) impacts.Add(new float4((float3)pos[beam.a], -45f));
            }
        }
    }
}
