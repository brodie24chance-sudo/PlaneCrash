using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// Moves the ragdolls: gravity, the joints, the lap belt and seat, the cabin walls while the cabin
    /// holds, and the ground once they are out.
    /// </summary>
    [BurstCompile]
    struct DummyJob : IJob
    {
        public float dt;
        public int substeps;
        public float stretch;       // this substep's length over the last one's
        public GroundField ground;
        [ReadOnly] public NativeArray<CabinRing> now, was;
        [ReadOnly] public NativeArray<Body.Link> links;
        [ReadOnly] public NativeArray<float3> sit;
        [ReadOnly] public NativeArray<float> invMass, radius;
        public NativeArray<double3> pos, prev;
        public NativeArray<Rider> riders;

        public void Execute()
        {
            for (int k = 0; k < riders.Length; k++)
            {
                Rider rider = riders[k];
                if (rider.asleep == 0) One(k * Body.Count, ref rider);
                riders[k] = rider;
            }
        }

        static double3 Place(in CabinRing ring, float3 local) => ring.centre + (double3)(ring.right * local.x + ring.up * local.y + ring.forward * local.z);

        static float3 Local(in CabinRing ring, double3 world)
        {
            float3 d = (float3)(world - ring.centre);
            return new float3(math.dot(d, ring.right), math.dot(d, ring.up), math.dot(d, ring.forward));
        }

        /// <summary>A ring part way between last step and this one, so a fast aircraft does not jump past.</summary>
        CabinRing Between(int r, float t)
        {
            CabinRing a = was[r], b = now[r];
            b.centre = math.lerp(a.centre, b.centre, t);
            b.right = math.normalizesafe(math.lerp(a.right, b.right, t), b.right);
            b.up = math.normalizesafe(math.lerp(a.up, b.up, t), b.up);
            b.forward = math.cross(b.right, b.up);
            return b;
        }

        void One(int start, ref Rider rider)
        {
            float h = dt / substeps;

            // what the seat itself is going through
            CabinRing home = now[rider.home];
            double3 anchor = Place(home, rider.seat);
            float g = math.length((home.velocity - rider.anchorVelocity) / dt + new float3(0, 9.81f, 0)) / 9.81f;
            // the aircraft was picked up and put somewhere else: go with it
            if (rider.belted != 0 && math.length((float3)(anchor - rider.anchor) - home.velocity * dt) > 20f)
            {
                for (int i = 0; i < Body.Count; i++)
                {
                    pos[start + i] = Place(home, rider.seat + sit[i]);
                    prev[start + i] = pos[start + i] - (double3)(home.velocity * h);
                }
                g = rider.load = 1f;
            }
            // a jolt has to last a moment to part a belt: the airframe rings with every knock
            rider.load += (g - rider.load) * math.saturate(dt * 20f);
            rider.peak = math.max(rider.peak, rider.load);
            rider.anchor = anchor;
            if (rider.belted != 0 && (rider.load > Dummies.BeltLimit || home.whole == 0))
            {
                rider.belted = 0;
                for (int i = start; i < start + Body.Count; i++) prev[i] = pos[i] - (double3)(rider.anchorVelocity * h);
            }
            rider.anchorVelocity = home.velocity;
            if (rider.inside != 0 && now[rider.ring].whole == 0)
            {
                rider.inside = 0;
                rider.belted = 0;
            }
            // sitting still takes no effort; a few g and the limbs are just weights
            rider.calm = math.min(math.saturate((3f - rider.load) * 0.6f), rider.calm + dt * 0.7f);

            double3 hips = pos[start + Body.HipL];
            bool low = (float)hips.y - ground.Height((float)hips.x, (float)hips.z) < 12f;
            float fastest = 0f;

            for (int s = 0; s < substeps; s++)
            {
                float t = (s + 1f) / substeps;
                CabinRing seatRing = Between(rider.home, t);
                CabinRing cabin = Between(rider.ring, t);
                float3 carried = (float3)(Place(Between(rider.ring, t), 0) - Place(Between(rider.ring, t - 1f / substeps), 0));

                for (int i = start; i < start + Body.Count; i++)
                {
                    float3 move = (float3)(pos[i] - prev[i]);
                    if (s == 0) move *= stretch;
                    if (rider.inside != 0)
                    {
                        // the air in the cabin travels with it, and so does a body that is sitting calmly
                        if (rider.belted != 0) move = math.lerp(move, carried, 0.04f * rider.calm);
                    }
                    else move /= 1f + 0.0033f * math.length(move);
                    // nothing aboard ever went faster than this
                    float fast = math.length(move) / h;
                    if (fast > 180f) move *= 180f / fast;
                    prev[i] = pos[i];
                    move.y -= 9.81f * h * h;
                    pos[i] += (double3)move;
                }

                if (rider.belted != 0 && rider.calm > 0f)
                    for (int i = 0; i < Body.Count; i++)
                    {
                        double3 wanted = Place(seatRing, rider.seat + sit[i]);
                        pos[start + i] = math.lerp(pos[start + i], wanted, 0.012 * rider.calm);
                    }

                for (int pass = 0; pass < 3; pass++)
                {
                    if (rider.belted != 0) Belt(start, rider, seatRing);
                    for (int l = 0; l < links.Length; l++) Hold(start, links[l]);
                }
                Joints(start);
                if (rider.belted != 0) Seat(start, rider, seatRing);
                if (rider.inside != 0) Walls(start, ref rider, cabin, carried);
                // inside the cabin the floor is the ground; a body fought over by both gets flung
                if (low && rider.inside == 0) Ground(start);
            }

            for (int i = start; i < start + Body.Count; i++) fastest = math.max(fastest, math.length((float3)(pos[i] - prev[i])) / h);
            if (rider.inside != 0) Follow(start, ref rider);
            else
            {
                rider.quiet = fastest < 0.35f && low ? rider.quiet + dt : 0f;
                if (rider.quiet > 1.5f) rider.asleep = 1;
            }
        }

        void Hold(int start, Body.Link link)
        {
            int a = start + link.a, b = start + link.b;
            float3 d = (float3)(pos[b] - pos[a]);
            float length = math.length(d);
            if (length < 1e-5f) return;
            float wanted = math.clamp(length, link.min, link.max);
            if (wanted == length) return;
            float wa = invMass[link.a], wb = invMass[link.b];
            float3 fix = d * ((length - wanted) / length * link.stiff / (wa + wb));
            pos[a] += (double3)(fix * wa);
            pos[b] -= (double3)(fix * wb);
        }

        /// <summary>The lap belt holds the hips to the seat; the flight crew have shoulder straps too.</summary>
        void Belt(int start, in Rider rider, in CabinRing ring)
        {
            for (int i = Body.HipL; i <= Body.HipR; i++)
                pos[start + i] = math.lerp(pos[start + i], Place(ring, rider.seat + sit[i]), 0.8);
            if (rider.crew == 0) return;
            for (int i = Body.ShoulderL; i <= Body.ShoulderR; i++)
                pos[start + i] = math.lerp(pos[start + i], Place(ring, rider.seat + sit[i]), 0.08);
        }

        /// <summary>The cushion underneath and the seat back behind.</summary>
        void Seat(int start, in Rider rider, in CabinRing ring)
        {
            for (int i = 0; i < Body.Count; i++)
            {
                float3 at = Local(ring, pos[start + i]) - rider.seat;
                float3 was_ = at;
                if (i >= Body.Waist && i <= Body.Head && at.z < -0.14f && at.y < 0.9f) at.z = -0.14f;
                if ((i == Body.KneeL || i == Body.KneeR || i == Body.HandL || i == Body.HandR) && at.y < 0.06f && math.abs(at.x) < 0.26f && at.z > -0.2f && at.z < 0.24f) at.y = 0.06f;
                if (math.any(at != was_)) pos[start + i] = Place(ring, rider.seat + at);
            }
        }

        /// <summary>Knees only fold backwards, elbows only fold forwards and the thighs do not swing far back.</summary>
        void Joints(int start)
        {
            float3 hipL = (float3)(pos[start + Body.HipL] - pos[start]);
            float3 hipR = (float3)(pos[start + Body.HipR] - pos[start]);
            float3 waist = (float3)(pos[start + Body.Waist] - pos[start]);
            float3 ahead = math.normalizesafe(math.cross(hipR - hipL, waist - (hipL + hipR) * 0.5f));
            for (int side = 0; side < 2; side++)
            {
                int hip = start + (side == 0 ? Body.HipL : Body.HipR);
                int knee = start + (side == 0 ? Body.KneeL : Body.KneeR);
                int ankle = start + (side == 0 ? Body.AnkleL : Body.AnkleR);
                float bent = math.dot((float3)(pos[knee] - (pos[hip] + pos[ankle]) * 0.5), ahead);
                if (bent < 0f)
                {
                    pos[knee] -= (double3)(ahead * (bent * 0.3f));
                    pos[ankle] += (double3)(ahead * (bent * 0.15f));
                }
                float behind = math.dot((float3)(pos[knee] - pos[hip]), ahead) + 0.12f;
                if (behind < 0f) pos[knee] -= (double3)(ahead * (behind * 0.5f));
            }

            float3 shoulderL = (float3)(pos[start + Body.ShoulderL] - pos[start]);
            float3 shoulderR = (float3)(pos[start + Body.ShoulderR] - pos[start]);
            float3 neck = (float3)(pos[start + Body.Neck] - pos[start]);
            float3 chest = math.normalizesafe(math.cross(shoulderR - shoulderL, neck - waist));
            for (int side = 0; side < 2; side++)
            {
                int shoulder = start + (side == 0 ? Body.ShoulderL : Body.ShoulderR);
                int elbow = start + (side == 0 ? Body.ElbowL : Body.ElbowR);
                int hand = start + (side == 0 ? Body.HandL : Body.HandR);
                float bent = math.dot((float3)(pos[elbow] - (pos[shoulder] + pos[hand]) * 0.5), chest);
                if (bent > 0f)
                {
                    pos[elbow] -= (double3)(chest * (bent * 0.2f));
                    pos[hand] += (double3)(chest * (bent * 0.1f));
                }
            }
        }

        /// <summary>Inside a cabin that still holds: nothing goes through the floor, the sides or the end walls.</summary>
        void Walls(int start, ref Rider rider, in CabinRing ring, float3 carried)
        {
            for (int i = 0; i < Body.Count; i++)
            {
                float3 at = Local(ring, pos[start + i]);
                float3 kept = at;
                float r = radius[i];
                float floor = rider.floor - ring.restY + r;
                if (kept.y < floor) kept.y = floor;
                if (rider.belted != 0)
                {
                    if (kept.y != at.y) PutBack(start + i, ring, at, kept, carried);
                    continue;
                }
                var half = new float2(math.max(ring.halfWidth - r, 0.2f), math.max(ring.halfHeight - r, 0.2f));
                float out_ = math.length(kept.xy / half);
                if (out_ > 1f) kept.xy /= out_;
                // end walls, at the front and back of the cabin
                // the front and back seats may sit well past the last ring
                if (rider.ring == 0) kept.z = math.min(kept.z, rider.home == 0 ? math.max(0.6f, rider.seat.z + 0.8f) : 0.6f);
                if (rider.ring == now.Length - 1) kept.z = math.max(kept.z, rider.home == rider.ring ? math.min(-0.6f, rider.seat.z - 0.8f) : -0.6f);
                float far = math.distance(at, kept);
                if (far <= 0f) continue;
                // a long way outside means it went out through a hole: let it go
                if (far > 1.2f)
                {
                    rider.inside = 0;
                    rider.belted = 0;
                    return;
                }
                PutBack(start + i, ring, at, kept, carried);
            }
        }

        /// <summary>
        /// Moves a joint back inside. Being moved gives it no speed of its own: it keeps what it had along the
        /// surface, loses what it had into it and is carried with the cabin.
        /// </summary>
        void PutBack(int i, in CabinRing ring, float3 at, float3 kept, float3 carried)
        {
            double3 to = Place(ring, kept);
            float3 inward = math.normalizesafe((float3)(to - Place(ring, at)));
            float3 own = (float3)(pos[i] - prev[i]) - carried;
            own -= inward * math.min(math.dot(own, inward), 0f);
            pos[i] = to;
            prev[i] = to - (double3)(carried + own * 0.92f);
        }

        /// <summary>Which ring it is in now, and whether the cabin has opened up beside it.</summary>
        void Follow(int start, ref Rider rider)
        {
            double3 middle = pos[start + Body.Waist];
            CabinRing ring = now[rider.ring];
            float along = Local(ring, middle).z;
            int next = rider.ring;
            if (along > 0f && rider.ring > 0 && along > Local(ring, now[rider.ring - 1].centre).z * 0.55f) next = rider.ring - 1;
            else if (along < 0f && rider.ring < now.Length - 1 && along < Local(ring, now[rider.ring + 1].centre).z * 0.55f) next = rider.ring + 1;

            // a loose body beside a break goes out through it
            bool openAhead = rider.ring > 0 && now[rider.ring - 1].openAft != 0 && along > -0.1f;
            bool openBehind = ring.openAft != 0 && along < 0.1f;
            if (rider.belted == 0 && (openAhead || openBehind))
            {
                rider.inside = 0;
                return;
            }
            rider.ring = next;
        }

        void Ground(int start)
        {
            for (int i = 0; i < Body.Count; i++)
            {
                double3 p = pos[start + i];
                float under = ground.Height((float)p.x, (float)p.z) + radius[i];
                float sunk = under - (float)p.y;
                if (sunk <= 0f) continue;
                // the speed it had, not counting being lifted back to the surface
                float3 move = (float3)(p - prev[start + i]);
                p.y = under;
                float2 across = move.xz;
                float length = math.length(across);
                if (length > 1e-6f) across *= 1f - math.min(math.min(sunk, 0.05f) * 0.7f + length * 0.0015f, length) / length;
                pos[start + i] = p;
                prev[start + i] = p - new double3(across.x, math.max(move.y, 0f) * 0.1f, across.y);
            }
        }
    }
}
