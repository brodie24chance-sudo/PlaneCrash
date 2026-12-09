using Unity.Collections;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// A real airliner in flight is, to the eye, one stiff piece: it does not flex and ring the way a
    /// spring-and-node model does. While nothing is tearing and it is well clear of the ground, the main
    /// body of the soft body is held to a rigid shape (shape matching), so it flies as one body. The moment anything is about to
    /// hit it, it touches the ground, or it starts to come apart, the hold lets go and the soft body takes
    /// every impact exactly as before. Once it is clear and calm again the hold comes back, keeping
    /// whatever bends the airframe picked up in the meantime.
    /// </summary>
    public partial class Aircraft
    {
        /// <summary>Turn off to get the old, fully soft airframe in flight.</summary>
        public static bool RigidFlight = true;

        /// <summary>How firmly the airframe is held to one shape this step, 0 (soft) to 1 (rigid).</summary>
        public float rigidity { get; private set; }

        const float CalmBeforeRigid = 0.6f;     // seconds clear of trouble before the hold comes back
        const float RigidRampTime = 0.4f;

        NativeArray<float3> shapeRest;          // the shape it is held to, about its centre of mass
        NativeArray<float> shapeWeight;         // mass of each node that is held; 0 for the gear
        NativeArray<quaternion> shapeTurn;      // how far it has turned since the shape was taken
        NativeArray<float> shapeOut;            // from the solver: 1 if the airframe touched the ground
        bool[] gearMount;                       // nodes the gear legs hang from
        float calm, lastDamage;
        bool hurtLastStep;

        void InitRigid()
        {
            int n = pos.Length;
            shapeRest = new NativeArray<float3>(n, Allocator.Persistent);
            shapeWeight = new NativeArray<float>(n, Allocator.Persistent);
            shapeTurn = new NativeArray<quaternion>(1, Allocator.Persistent);
            shapeOut = new NativeArray<float>(1, Allocator.Persistent);
            // the gear has its own springs and swings up and down, so it is never held
            for (int i = 0; i < n; i++)
                shapeWeight[i] = frame.part[i] == Part.Gear ? 0f : frame.mass[i];
            // a firm landing may bend the gear where it hangs from the airframe; that alone is no reason to go soft
            gearMount = new bool[n];
            foreach (GearLeg leg in frame.gear)
                foreach (int b in leg.beams)
                {
                    gearMount[frame.beams[b].a] = true;
                    gearMount[frame.beams[b].b] = true;
                }
            CaptureShape();
            tailWeight = new NativeArray<float>(n, Allocator.Persistent);
            lastDamage = AirframeDamage();
            calm = CalmBeforeRigid;
            rigidity = RigidFlight ? 1f : 0f;
        }

        /// <summary>Takes the airframe's present shape, bends and all, as the one to hold.</summary>
        void CaptureShape()
        {
            double3 sum = 0;
            double total = 0;
            for (int i = 0; i < pos.Length; i++)
            {
                if (shapeWeight[i] <= 0f) continue;
                sum += pos[i] * shapeWeight[i];
                total += shapeWeight[i];
            }
            double3 c = sum / total;
            for (int i = 0; i < pos.Length; i++)
                shapeRest[i] = shapeWeight[i] > 0f ? (float3)(pos[i] - c) : float3.zero;
            shapeTurn[0] = quaternion.identity;
        }

        /// <summary>Decides, before each step, whether the airframe is held rigid or left soft.</summary>
        void UpdateRigidity(float dt)
        {
            bool whole = RigidFlight && HoldMainBody();

            // the solver lets go itself, within the substep, the moment the airframe touches the ground
            bool trouble = shapeOut[0] > 0f || hurtLastStep || blasts.Count > 0;

            if (!whole || trouble)
            {
                rigidity = 0f;
                calm = 0f;
                return;
            }
            calm += dt;
            if (calm < CalmBeforeRigid) return;
            if (rigidity <= 0f) CaptureShape();
            rigidity = math.min(rigidity + dt / RigidRampTime, 1f);
        }

        const float SettleRate = 10f;           // how fast flexing dies away, per second
        float quiet;                            // seconds since anything hit hard
        double[] bodyMass;
        double3[] bodyAt, bodyVel, bodySpin;
        double3x3[] bodyInertia;
        int[] bodyCount;

        /// <summary>
        /// Soft is for taking hits. Between them an airframe is heavily damped: without this its wings go on
        /// flapping for good once the rigid hold has let go. Each loose piece is eased towards moving as one
        /// body, which leaves its momentum and its spin alone and does not undo any bend already in it.
        /// </summary>
        void Settle(float dt)
        {
            if (!RigidFlight) return;
            float hardest = 0f;
            for (int i = 0; i < slam.Length; i++) hardest = math.max(hardest, math.max(slam[i], struck[i]));
            quiet = hardest > 7f || blasts.Count > 0 ? 0f : quiet + dt;
            if (quiet < 0.25f || rigidity >= 1f) return;

            int n = pos.Length;
            if (bodyMass == null)
            {
                bodyMass = new double[n];
                bodyAt = new double3[n];
                bodyVel = new double3[n];
                bodySpin = new double3[n];
                bodyInertia = new double3x3[n];
                bodyCount = new int[n];
            }
            for (int i = 0; i < n; i++)
            {
                bodyMass[i] = 0;
                bodyAt[i] = bodyVel[i] = bodySpin[i] = 0;
                bodyInertia[i] = double3x3.zero;
                bodyCount[i] = 0;
            }
            for (int i = 0; i < n; i++)
            {
                if (frame.part[i] == Part.Gear || invMass[i] <= 0f) continue;
                int body = component[i];
                double m = 1.0 / invMass[i];
                bodyMass[body] += m;
                bodyAt[body] += pos[i] * m;
                bodyVel[body] += (double3)vel[i] * m;
                bodyCount[body]++;
            }
            for (int i = 0; i < n; i++)
            {
                if (bodyCount[i] == 0) continue;
                bodyAt[i] /= bodyMass[i];
                bodyVel[i] /= bodyMass[i];
            }
            for (int i = 0; i < n; i++)
            {
                if (frame.part[i] == Part.Gear || invMass[i] <= 0f) continue;
                int body = component[i];
                double m = 1.0 / invMass[i];
                double3 r = pos[i] - bodyAt[body];
                bodySpin[body] += math.cross(r, (double3)vel[i] - bodyVel[body]) * m;
                double rr = math.lengthsq(r);
                double3x3 inertia = bodyInertia[body];
                inertia.c0 += (new double3(rr, 0, 0) - r * r.x) * m;
                inertia.c1 += (new double3(0, rr, 0) - r * r.y) * m;
                inertia.c2 += (new double3(0, 0, rr) - r * r.z) * m;
                bodyInertia[body] = inertia;
            }
            // small scraps are left to rattle about
            for (int i = 0; i < n; i++)
                if (bodyCount[i] >= 40 && math.abs(math.determinant(bodyInertia[i])) > 1e-6)
                    bodySpin[i] = math.mul(math.inverse(bodyInertia[i]), bodySpin[i]);
                else bodyCount[i] = 0;

            float k = 1f - math.exp(-SettleRate * dt);
            for (int i = 0; i < n; i++)
            {
                if (frame.part[i] == Part.Gear || invMass[i] <= 0f) continue;
                int body = component[i];
                if (bodyCount[body] == 0) continue;
                float3 whole = (float3)(bodyVel[body] + math.cross(bodySpin[body], pos[i] - bodyAt[body]));
                vel[i] += (whole - vel[i]) * k;
            }
        }

        int heldBroken;                         // beams broken when the held nodes were last worked out

        /// <summary>
        /// Whatever has come off is left to itself; what is still in the main body can be held again.
        /// False while something is part way through tearing off it.
        /// </summary>
        bool HoldMainBody()
        {
            int body = component[frame.rings[ringMid][0]];
            foreach (Joint joint in frame.joints)
            {
                if (!joint.torn || joint.name.StartsWith("Gear")) continue;
                foreach (int b in joint.beams)
                    if (beams[b].broken == 0 && component[beams[b].a] == body && component[beams[b].b] == body) return false;
            }
            if (brokenCount == heldBroken) return true;
            heldBroken = brokenCount;
            bool changed = false;
            for (int i = 0; i < pos.Length; i++)
            {
                float weight = frame.part[i] != Part.Gear && component[i] == body ? frame.mass[i] : 0f;
                if (weight == shapeWeight[i]) continue;
                shapeWeight[i] = weight;
                changed = true;
            }
            if (changed) rigidity = 0f;         // take the shape again without what has gone
            return true;
        }

        /// <summary>After each step: did anything hurt the airframe?</summary>
        void NoteDamage()
        {
            float total = AirframeDamage();
            hurtLastStep = total > lastDamage + 1e-4f;
            lastDamage = total;
        }

        float AirframeDamage()
        {
            float total = 0f;
            for (int i = 0; i < damage.Length; i++)
                if (shapeWeight[i] > 0f && !gearMount[i]) total += damage[i];
            return total;
        }

        void DisposeRigid()
        {
            if (!shapeRest.IsCreated) return;
            shapeRest.Dispose();
            shapeWeight.Dispose();
            shapeTurn.Dispose();
            shapeOut.Dispose();
            tailWeight.Dispose();
        }
    }

    public partial struct StepJob
    {
        /// <summary>
        /// Moves every held node towards where it would be if the airframe were one rigid body: the
        /// best-fit turn of the held shape about the present centre of mass. Keeps momentum, removes flex.
        /// </summary>
        void HoldShape(float k)
        {
            if (Match(shapeRest, shapeWeight, k, false, out double3x3 turned)) shapeTurn[0] = math.normalize(new quaternion((float3x3)turned));
        }

        /// <summary>
        /// Eases the weighted nodes towards <paramref name="shape"/>, wherever it now lies and however turned.
        /// <paramref name="still"/> straightens without giving anything a push, so a wreck gains no speed from it.
        /// </summary>
        bool Match(NativeArray<float3> shape, NativeArray<float> weight, float k, bool still, out double3x3 rot)
        {
            rot = double3x3.identity;
            // The held shape is stored in floats, so its middle is not quite zero. Left in, that crumb is a
            // steady phantom force (0.4 m/s2 on the DC-10), so it is measured and taken out.
            double3 crumb = 0;
            double3 sum = 0;
            double total = 0;
            for (int i = 0; i < pos.Length; i++)
            {
                float w = weight[i];
                if (w <= 0f) continue;
                sum += pos[i] * w;
                total += w;
                crumb += (double3)shape[i] * w;
            }
            if (total <= 0) return false;
            double3 c = sum / total;
            crumb /= total;

            double3x3 moved = double3x3.zero;
            for (int i = 0; i < pos.Length; i++)
            {
                float w = weight[i];
                if (w <= 0f) continue;
                double3 p = (pos[i] - c) * w;
                double3 q = shape[i];
                moved.c0 += p * q.x;
                moved.c1 += p * q.y;
                moved.c2 += p * q.z;
            }
            // The best-fit rotation is the rotation part of 'moved'. It must be found exactly: an
            // approximate one drags on the turn every substep and the aircraft would barely roll.
            // Newton's iteration for the polar decomposition, scaled; it settles in about eight passes
            double3x3 x = moved;
            for (int it = 0; it < 20; it++)
            {
                double det = math.determinant(x);
                if (math.abs(det) < 1e-30) return false;
                double g = math.pow(math.abs(det), -1.0 / 3.0);
                double3x3 next = (x * g + math.transpose(math.inverse(x)) / g) * 0.5;
                double3x3 d = next - x;
                x = next;
                double change = math.lengthsq(d.c0) + math.lengthsq(d.c1) + math.lengthsq(d.c2);
                if (change < 1e-24) break;
            }
            rot = x;

            for (int i = 0; i < pos.Length; i++)
            {
                if (weight[i] <= 0f) continue;
                double3 goal = c + math.mul(rot, (double3)shape[i] - crumb);
                double3 step = (goal - pos[i]) * k;
                pos[i] += step;
                if (still) prev[i] += step;
            }
            return true;
        }
    }
}
