using Unity.Collections;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// A real airliner in flight is, to the eye, one stiff piece: it does not flex and ring the way a
    /// spring-and-node model does. While the airframe is whole and well clear of the ground the soft body
    /// is held to a rigid shape (shape matching), so it flies as one body. The moment anything is about to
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
            bool whole = RigidFlight && pieceCount < 2 && stripped == 0 && !FragmentsLoose();
            if (whole)
                foreach (Joint joint in frame.joints)
                    if (joint.torn && !joint.name.StartsWith("Gear"))
                    {
                        whole = false;
                        break;
                    }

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

        bool FragmentsLoose()
        {
            foreach (Fragment f in fragments)
                if (f.state > 0) return true;
            return false;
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
            double3 sum = 0;
            double total = 0;
            for (int i = 0; i < pos.Length; i++)
            {
                float w = shapeWeight[i];
                if (w <= 0f) continue;
                sum += pos[i] * w;
                total += w;
            }
            if (total <= 0) return;
            double3 c = sum / total;

            double3x3 moved = double3x3.zero;
            for (int i = 0; i < pos.Length; i++)
            {
                float w = shapeWeight[i];
                if (w <= 0f) continue;
                double3 p = (pos[i] - c) * w;
                double3 q = shapeRest[i];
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
                if (math.abs(det) < 1e-30) return;
                double g = math.pow(math.abs(det), -1.0 / 3.0);
                double3x3 next = (x * g + math.transpose(math.inverse(x)) / g) * 0.5;
                double3x3 d = next - x;
                x = next;
                double change = math.lengthsq(d.c0) + math.lengthsq(d.c1) + math.lengthsq(d.c2);
                if (change < 1e-24) break;
            }
            double3x3 rot = x;
            shapeTurn[0] = math.normalize(new quaternion((float3x3)rot));

            for (int i = 0; i < pos.Length; i++)
            {
                if (shapeWeight[i] <= 0f) continue;
                double3 goal = c + math.mul(rot, (double3)shapeRest[i]);
                pos[i] += (goal - pos[i]) * k;
            }
        }
    }
}
