using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// An engine is tonnes of solid metal. Meeting the cabin it does not bounce off the skin: it goes
    /// in, snaps whatever is in its way and drags the torn ends along with it.
    /// </summary>
    public partial class Aircraft
    {
        public const float RamSpeed = 6f;          // m/s relative, below this it only rests against things

        float[] engineRadius, engineLength;
        bool[][] bedded;                           // beams that sit against each engine as built

        void BuildRam()
        {
            int engines0 = frame.engines.Count;
            engineRadius = new float[engines0];
            engineLength = new float[engines0];
            bedded = new bool[engines0][];
            for (int e = 0; e < engines0; e++)
            {
                EngineSpec spec = frame.engines[e];
                float3 a = frame.pos[spec.front], b = frame.pos[spec.back];
                engineLength[e] = math.distance(a, b);
                for (int i = spec.start; i < spec.start + spec.count; i++)
                    engineRadius[e] = math.max(engineRadius[e], math.sqrt(SegmentPoint(frame.pos[i], a, b)));
                bedded[e] = new bool[frame.beams.Count];
                for (int k = 0; k < frame.beams.Count; k++)
                {
                    float3 p = frame.pos[frame.beams[k].a], q = frame.pos[frame.beams[k].b];
                    float limit = engineRadius[e] + 0.4f;
                    bedded[e][k] = SegmentSegment(a, b, p, q) < limit * limit;
                }
            }
        }

        void Ram(float dt)
        {
            if (brokenCount == 0) return;          // nothing has moved yet
            for (int e = 0; e < frame.engines.Count; e++)
            {
                EngineSpec spec = frame.engines[e];
                float3 front = (float3)pos[spec.front], back = (float3)pos[spec.back];
                float length = math.distance(front, back);
                if (length > engineLength[e] * 1.5f || Passing(e)) continue;
                float3 hub = (front + back) * 0.5f;
                float3 drive = (vel[spec.front] + vel[spec.back]) * 0.5f;
                float radius = engineRadius[e];
                float reach = length * 0.5f + radius + 3f;
                bool loose = EngineGone(e);

                float3 recoil = 0;
                int hits = 0;
                for (int k = 0; k < beams.Length; k++)
                {
                    Beam beam = beams[k];
                    if (beam.broken != 0 || beam.tough != 0 || bedded[e][k]) continue;
                    var kind = (BeamKind)beam.kind;
                    if (kind == BeamKind.Strut || kind == BeamKind.Axle || kind == BeamKind.Pylon) continue;
                    float3 p = (float3)pos[beam.a], q = (float3)pos[beam.b];
                    if (math.distancesq((p + q) * 0.5f, hub) > reach * reach) continue;

                    Part first = frame.part[beam.a], second = frame.part[beam.b];
                    if (first == Part.Gear || IsEngine(first) || IsEngine(second)) continue;
                    bool cabin = first <= Part.Tail && second <= Part.Tail;
                    // wings and tail only get chewed by an engine that has come right off, and not every strand
                    if (!cabin && (!loose || (math.hash(new int2(k, 11)) & 7) > 3)) continue;

                    float3 relative = drive - (vel[beam.a] + vel[beam.b]) * 0.5f;
                    float speed = math.length(relative);
                    if (speed < RamSpeed) continue;
                    float3 lead = relative * dt;
                    if (math.min(SegmentSegment(front, back, p, q), SegmentSegment(front + lead, back + lead, p, q)) > radius * radius) continue;

                    beam.broken = 1;
                    beams[k] = beam;
                    broken.Add(k);
                    damage[beam.a] = math.min(damage[beam.a] + 0.45f, 1.5f);
                    damage[beam.b] = math.min(damage[beam.b] + 0.45f, 1.5f);
                    vel[beam.a] += relative * 0.12f;
                    vel[beam.b] += relative * 0.12f;
                    recoil += relative * 0.0013f;
                    if (hits++ % 3 == 0 && impacts.Length < impacts.Capacity) impacts.Add(new float4(p, -speed));
                }
                if (hits == 0) continue;
                // each strand it goes through takes a little off it
                float lost = math.length(recoil);
                if (lost > 4f) recoil *= 4f / lost;
                for (int i = spec.start; i < spec.start + spec.count; i++) vel[i] -= recoil;
            }
        }

        static bool IsEngine(Part p) => Airframe.IsEngine(p);

        static float SegmentPoint(float3 p, float3 a, float3 b)
        {
            float3 along = b - a;
            float t = math.saturate(math.dot(p - a, along) / math.max(math.lengthsq(along), 1e-6f));
            return math.distancesq(p, a + along * t);
        }

        /// <summary>Squared distance between two line segments.</summary>
        static float SegmentSegment(float3 p1, float3 q1, float3 p2, float3 q2)
        {
            float3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
            float a = math.max(math.lengthsq(d1), 1e-6f), e = math.max(math.lengthsq(d2), 1e-6f);
            float f = math.dot(d2, r), c = math.dot(d1, r), b = math.dot(d1, d2);
            float denom = a * e - b * b;
            float s = denom > 1e-6f ? math.saturate((b * f - c * e) / denom) : 0f;
            float t = (b * s + f) / e;
            if (t < 0f) { t = 0f; s = math.saturate(-c / a); }
            else if (t > 1f) { t = 1f; s = math.saturate((b - c) / a); }
            return math.distancesq(p1 + d1 * s, p2 + d2 * t);
        }
    }
}
