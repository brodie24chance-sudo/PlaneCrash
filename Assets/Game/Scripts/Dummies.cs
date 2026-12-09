using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace PlaneCrash
{
    /// <summary>The ragdoll's skeleton: joint points, how heavy they are and what holds them together.</summary>
    public static class Body
    {
        public const int HipL = 0, HipR = 1, Waist = 2, ShoulderL = 3, ShoulderR = 4, Neck = 5, Head = 6,
            ElbowL = 7, HandL = 8, ElbowR = 9, HandR = 10, KneeL = 11, AnkleL = 12, KneeR = 13, AnkleR = 14, Count = 15;

        /// <summary>Standing, measured from midway between the hips.</summary>
        static readonly float3[] Stand =
        {
            new float3(-0.095f, 0, 0), new float3(0.095f, 0, 0), new float3(0, 0.22f, 0),
            new float3(-0.205f, 0.445f, 0), new float3(0.205f, 0.445f, 0), new float3(0, 0.52f, 0), new float3(0, 0.69f, 0),
            new float3(-0.215f, 0.145f, 0), new float3(-0.215f, -0.145f, 0), new float3(0.215f, 0.145f, 0), new float3(0.215f, -0.145f, 0),
            new float3(-0.095f, -0.43f, 0), new float3(-0.095f, -0.85f, 0), new float3(0.095f, -0.43f, 0), new float3(0.095f, -0.85f, 0),
        };

        static readonly float[] Mass = { 8f, 8f, 12f, 7f, 7f, 5f, 5f, 2.2f, 1.4f, 2.2f, 1.4f, 5f, 3.5f, 5f, 3.5f };
        static readonly float[] Size = { 0.10f, 0.10f, 0.11f, 0.07f, 0.07f, 0.07f, 0.11f, 0.05f, 0.04f, 0.05f, 0.04f, 0.06f, 0.06f, 0.06f, 0.06f };

        public static float[] Radius => Size;
        public static float InverseMass(int i) => 1f / Mass[i];

        /// <summary>Belted in, measured from the middle of the top of the seat cushion, facing forward.</summary>
        public static float3[] Seated()
        {
            var p = new float3[Count];
            var hips = new float3(0, 0.095f, -0.05f);
            for (int i = HipL; i <= Head; i++) p[i] = hips + Stand[i];
            float3 Along(float3 from, float3 to, int a, int b) => from + math.normalize(to) * math.distance(Stand[a], Stand[b]);
            for (int side = 0; side < 2; side++)
            {
                float x = side == 0 ? -1f : 1f;
                int hip = side == 0 ? HipL : HipR, shoulder = side == 0 ? ShoulderL : ShoulderR;
                int elbow = side == 0 ? ElbowL : ElbowR, hand = side == 0 ? HandL : HandR;
                int knee = side == 0 ? KneeL : KneeR, ankle = side == 0 ? AnkleL : AnkleR;
                p[knee] = Along(p[hip], new float3(0, 0.02f, 1), hip, knee);
                p[ankle] = Along(p[knee], new float3(0, -1, 0.03f), knee, ankle);
                p[elbow] = Along(p[shoulder], new float3(0.07f * x, -1, 0.12f), shoulder, elbow);
                p[hand] = Along(p[elbow], new float3(-0.32f * x, -0.22f, 1), elbow, hand);
            }
            return p;
        }

        public struct Link
        {
            public int a, b;
            public float min, max, stiff;
        }

        public static List<Link> Links()
        {
            var links = new List<Link>();
            float Apart(int a, int b) => math.distance(Stand[a], Stand[b]);
            void Rod(int a, int b, float stiff = 1f) => links.Add(new Link { a = a, b = b, min = Apart(a, b), max = Apart(a, b), stiff = stiff });
            void NotCloser(int a, int b, float than) => links.Add(new Link { a = a, b = b, min = than, max = 1e6f, stiff = 0.7f });

            // the pelvis and chest are stiff, joined at the waist and braced so the trunk cannot wring itself round
            Rod(HipL, HipR); Rod(HipL, Waist); Rod(HipR, Waist);
            Rod(Waist, ShoulderL); Rod(Waist, ShoulderR); Rod(ShoulderL, ShoulderR);
            Rod(ShoulderL, Neck); Rod(ShoulderR, Neck); Rod(Waist, Neck); Rod(Neck, Head);
            Rod(HipL, ShoulderL, 0.2f); Rod(HipR, ShoulderR, 0.2f); Rod(HipL, ShoulderR, 0.2f); Rod(HipR, ShoulderL, 0.2f);
            Rod(ShoulderL, ElbowL); Rod(ElbowL, HandL); Rod(ShoulderR, ElbowR); Rod(ElbowR, HandR);
            Rod(HipL, KneeL); Rod(KneeL, AnkleL); Rod(HipR, KneeR); Rod(KneeR, AnkleR);

            // how far the joints will go
            NotCloser(HipL, Neck, Apart(HipL, Neck) * 0.7f);
            NotCloser(HipR, Neck, Apart(HipR, Neck) * 0.7f);
            NotCloser(Waist, Head, Apart(Waist, Head) * 0.88f);
            NotCloser(ShoulderL, Head, Apart(ShoulderL, Head) * 0.82f);
            NotCloser(ShoulderR, Head, Apart(ShoulderR, Head) * 0.82f);
            NotCloser(ShoulderL, HandL, 0.2f); NotCloser(ShoulderR, HandR, 0.2f);
            NotCloser(HipL, AnkleL, 0.3f); NotCloser(HipR, AnkleR, 0.3f);
            NotCloser(Neck, KneeL, 0.3f); NotCloser(Neck, KneeR, 0.3f);
            // limbs stay outside the body and out of each other
            NotCloser(ElbowL, Waist, 0.18f); NotCloser(ElbowR, Waist, 0.18f);
            NotCloser(HandL, Waist, 0.14f); NotCloser(HandR, Waist, 0.14f);
            NotCloser(ElbowL, ShoulderR, 0.28f); NotCloser(ElbowR, ShoulderL, 0.28f);
            NotCloser(HandL, Head, 0.13f); NotCloser(HandR, Head, 0.13f);
            NotCloser(KneeL, KneeR, 0.13f); NotCloser(AnkleL, AnkleR, 0.11f);
            return links;
        }
    }

    /// <summary>One ring of the fuselage as it is now: where it is, which way it faces and whether it still holds.</summary>
    public struct CabinRing
    {
        public double3 centre;
        public float3 right, up, forward, velocity;
        public float halfWidth, halfHeight;
        public float restY, restZ;
        public int whole;                // still ring shaped
        public int openAft;              // parted from the ring behind it
    }

    public struct Rider
    {
        public float3 seat;              // measured from the middle of its own ring, on the undamaged aircraft
        public float floor;              // height of the floor under the seat, on the undamaged aircraft
        public int home, ring;           // the ring the seat is bolted to, and the one it is in now
        public int crew, belted, inside, asleep;
        public float calm, quiet;
        public float load, peak;          // g on the seat, smoothed over a few hundredths of a second, and the most so far
        public double3 anchor;           // where the seat was last step
        public float3 anchorVelocity;
    }

    /// <summary>
    /// Bright yellow crash test dummies in the seats. They are ragdolls the aircraft throws about and that
    /// never push back on it, so they cannot change how it flies or breaks.
    /// </summary>
    public class Dummies : System.IDisposable
    {
        public const int Passengers = 24;
        /// <summary>The lap belt lets go above this many g.</summary>
        public const float BeltLimit = 30f;

        public NativeArray<double3> pos, prev;
        public NativeArray<Rider> riders;
        public int Count => riders.Length;

        readonly Aircraft aircraft;
        readonly GroundField ground;
        readonly int first, rings;                       // the stretch of fuselage that is cabin
        NativeArray<CabinRing> now, was;
        NativeArray<Body.Link> links;
        NativeArray<float3> sit;
        NativeArray<float> invMass, radius;
        readonly float3[] restCentre;
        readonly float[] restSpread;
        float lastStep = 1f / 480f;                      // a verlet velocity is distance per this long

        public Dummies(Aircraft aircraft, GroundField ground)
        {
            this.aircraft = aircraft;
            this.ground = ground;
            var frame = aircraft.frame;
            var seats = Seats.For(frame.model);
            var chosen = Seats.Choose(seats, Passengers);

            float front = float.MinValue, back = float.MaxValue;
            foreach (var s in chosen)
            {
                front = math.max(front, s.at.z);
                back = math.min(back, s.at.z);
            }
            int a = 0, b = 0;
            for (int r = 0; r < frame.ringZ.Count; r++)
            {
                if (math.abs(frame.ringZ[r] - (front + 1f)) < math.abs(frame.ringZ[a] - (front + 1f))) a = r;
                if (math.abs(frame.ringZ[r] - (back - 1.2f)) < math.abs(frame.ringZ[b] - (back - 1.2f))) b = r;
            }
            first = a;
            rings = b - a + 1;

            restCentre = new float3[rings];
            restSpread = new float[rings];
            now = new NativeArray<CabinRing>(rings, Allocator.Persistent);
            was = new NativeArray<CabinRing>(rings, Allocator.Persistent);
            for (int r = 0; r < rings; r++)
            {
                int[] nodes = frame.rings[first + r];
                float3 centre = 0;
                foreach (int i in nodes) centre += frame.pos[i];
                centre /= nodes.Length;
                restCentre[r] = centre;
                float2 half = 0;
                foreach (int i in nodes)
                {
                    half = math.max(half, math.abs(frame.pos[i] - centre).xy);
                    restSpread[r] += math.distance(frame.pos[i], centre) / nodes.Length;
                }
                now[r] = new CabinRing { halfWidth = half.x * 0.95f, halfHeight = half.y * 0.95f, restY = centre.y, restZ = centre.z };
            }
            Measure();
            was.CopyFrom(now);

            var pose = Body.Seated();
            sit = new NativeArray<float3>(pose, Allocator.Persistent);
            links = new NativeArray<Body.Link>(Body.Links().ToArray(), Allocator.Persistent);
            invMass = new NativeArray<float>(Body.Count, Allocator.Persistent);
            radius = new NativeArray<float>(Body.Radius, Allocator.Persistent);
            for (int i = 0; i < Body.Count; i++) invMass[i] = Body.InverseMass(i);

            riders = new NativeArray<Rider>(chosen.Count, Allocator.Persistent);
            pos = new NativeArray<double3>(chosen.Count * Body.Count, Allocator.Persistent);
            prev = new NativeArray<double3>(chosen.Count * Body.Count, Allocator.Persistent);
            for (int k = 0; k < chosen.Count; k++)
            {
                float3 at = chosen[k].at;
                int home = 0;
                for (int r = 1; r < rings; r++)
                    if (math.abs(restCentre[r].z - at.z) < math.abs(restCentre[home].z - at.z)) home = r;
                CabinRing ring = now[home];
                var rider = new Rider
                {
                    seat = at - restCentre[home], floor = at.y - 0.48f, home = home, ring = home,
                    crew = chosen[k].crew ? 1 : 0, belted = 1, inside = 1, calm = 1f, load = 1f, anchorVelocity = ring.velocity
                };
                rider.anchor = ring.centre + (double3)(ring.right * rider.seat.x + ring.up * rider.seat.y + ring.forward * rider.seat.z);
                riders[k] = rider;
                for (int i = 0; i < Body.Count; i++)
                {
                    float3 p = pose[i];
                    pos[k * Body.Count + i] = rider.anchor + (double3)(ring.right * p.x + ring.up * p.y + ring.forward * p.z);
                    prev[k * Body.Count + i] = pos[k * Body.Count + i] - (double3)(ring.velocity * (1f / 480f));
                }
            }
        }

        /// <summary>Where each cabin ring has got to, which way it faces and whether it is still joined up.</summary>
        void Measure()
        {
            var frame = aircraft.frame;
            for (int r = 0; r < rings; r++)
            {
                int[] nodes = frame.rings[first + r];
                double3 sum = 0;
                float3 velocity = 0;
                foreach (int i in nodes)
                {
                    sum += aircraft.pos[i];
                    velocity += aircraft.vel[i];
                }
                CabinRing ring = now[r];
                ring.centre = sum / nodes.Length;
                ring.velocity = velocity / nodes.Length;
                float3 right = 0, up = 0;
                float spread = 0f;
                foreach (int i in nodes)
                {
                    float3 rest = frame.pos[i] - restCentre[r];
                    float3 live = (float3)(aircraft.pos[i] - ring.centre);
                    right += live * rest.x;
                    up += live * rest.y;
                    spread += math.length(live) / nodes.Length;
                }
                ring.right = math.normalizesafe(right, new float3(1, 0, 0));
                ring.up = math.normalizesafe(up - ring.right * math.dot(up, ring.right), new float3(0, 1, 0));
                ring.forward = math.cross(ring.right, ring.up);
                ring.whole = spread > restSpread[r] * 0.55f && spread < restSpread[r] * 1.45f ? 1 : 0;
                now[r] = ring;
            }
            for (int r = 0; r < rings; r++)
            {
                CabinRing ring = now[r];
                ring.openAft = 0;
                if (r + 1 < rings)
                {
                    float gap = (float)math.distance(ring.centre, now[r + 1].centre);
                    float rest = math.distance(restCentre[r], restCentre[r + 1]);
                    if (gap > rest * 1.5f + 0.3f || math.dot(ring.forward, now[r + 1].forward) < 0.75f || now[r + 1].whole == 0) ring.openAft = 1;
                }
                now[r] = ring;
            }
        }

        /// <summary>Call after the aircraft has stepped.</summary>
        public void Step(float dt)
        {
            if (dt <= 0f) return;
            was.CopyFrom(now);
            Measure();
            // picked up and put somewhere else: there is no path in between to sweep the walls along
            if (math.length((float3)(now[0].centre - was[0].centre) - now[0].velocity * dt) > 20f) was.CopyFrom(now);
            int substeps = math.clamp((int)math.ceil(dt * 480f), 1, 16);
            float stretch = dt / substeps / lastStep;
            lastStep = dt / substeps;
            new DummyJob
            {
                dt = dt,
                substeps = substeps,
                stretch = stretch,
                ground = ground,
                now = now, was = was, links = links, sit = sit, invMass = invMass, radius = radius,
                pos = pos, prev = prev, riders = riders
            }.Run();
        }

        public void Dispose()
        {
            if (!riders.IsCreated) return;
            pos.Dispose(); prev.Dispose(); riders.Dispose(); now.Dispose(); was.Dispose();
            links.Dispose(); sit.Dispose(); invMass.Dispose(); radius.Dispose();
        }
    }

    /// <summary>Where the seats are, read from each aircraft's own cabin model.</summary>
    public static class Seats
    {
        public struct Seat
        {
            public float3 at;             // middle of the top of the cushion, on the undamaged aircraft
            public bool crew;
        }

        static readonly Dictionary<string, List<Seat>> found = new Dictionary<string, List<Seat>>();

        public static List<Seat> For(string model)
        {
            if (found.TryGetValue(model, out var seats)) return seats;
            seats = new List<Seat>();
            foreach (var part in PlaneModel.Load(model).parts)
                if (part.name.StartsWith("Interior_Seats"))
                    Cushions(part, part.name.Contains("Crew"), seats);
            found[model] = seats;
            return seats;
        }

        /// <summary>A seat part is a pile of boxes; the flat ones of the right size are the cushions.</summary>
        static void Cushions(ModelPart part, bool crew, List<Seat> into)
        {
            var welded = new Dictionary<int3, int>();
            var id = new int[part.pos.Count];
            var root = new List<int>();
            for (int v = 0; v < part.pos.Count; v++)
            {
                int3 key = (int3)math.round((float3)part.pos[v] * 1000f);
                if (!welded.TryGetValue(key, out id[v]))
                {
                    id[v] = welded[key] = root.Count;
                    root.Add(root.Count);
                }
            }
            int Find(int i)
            {
                while (root[i] != i) i = root[i] = root[root[i]];
                return i;
            }
            for (int t = 0; t < part.tris.Count; t += 3)
            {
                int a = Find(id[part.tris[t]]);
                root[Find(id[part.tris[t + 1]])] = a;
                root[Find(id[part.tris[t + 2]])] = a;
            }
            var low = new Dictionary<int, float3>();
            var high = new Dictionary<int, float3>();
            for (int v = 0; v < part.pos.Count; v++)
            {
                int box = Find(id[v]);
                float3 p = part.pos[v];
                low[box] = low.TryGetValue(box, out var l) ? math.min(l, p) : p;
                high[box] = high.TryGetValue(box, out var h) ? math.max(h, p) : p;
            }
            foreach (var box in low)
            {
                float3 size = high[box.Key] - box.Value;
                if (size.y > 0.2f || size.x < 0.3f || size.x > 0.75f || size.z < 0.3f || size.z > 0.7f) continue;
                float3 middle = (high[box.Key] + box.Value) * 0.5f;
                into.Add(new Seat { at = new float3(middle.x, high[box.Key].y, middle.z), crew = crew });
            }
        }

        /// <summary>All the crew, and passengers spread down the cabin on both sides.</summary>
        public static List<Seat> Choose(List<Seat> all, int passengers)
        {
            var chosen = all.FindAll(s => s.crew);
            var cabin = all.FindAll(s => !s.crew);
            cabin.Sort((a, b) => a.at.z != b.at.z ? b.at.z.CompareTo(a.at.z) : a.at.x.CompareTo(b.at.x));
            var rows = new List<List<Seat>>();
            foreach (var seat in cabin)
            {
                if (rows.Count == 0 || math.abs(rows[rows.Count - 1][0].at.z - seat.at.z) > 0.2f) rows.Add(new List<Seat>());
                rows[rows.Count - 1].Add(seat);
            }
            var random = new Unity.Mathematics.Random(77);
            int taken = 0, picks = math.max(passengers / 2, 1);
            for (int pass = 0; pass < 4 && taken < passengers && rows.Count > 0; pass++)
                for (int k = 0; k < picks && taken < passengers; k++)
                {
                    var row = rows[(int)math.round(k * (rows.Count - 1) / math.max(picks - 1f, 1f))];
                    float side = (k + pass + taken) % 2 == 0 ? -1f : 1f;
                    var free = row.FindAll(s => s.at.x * side >= 0f && !chosen.Exists(c => math.distance(c.at, s.at) < 0.55f));
                    if (free.Count == 0) continue;
                    chosen.Add(free[random.NextInt(free.Count)]);
                    taken++;
                }
            return chosen;
        }
    }
}
