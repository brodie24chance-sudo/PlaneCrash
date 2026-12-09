using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PlaneCrash
{
    public struct Controls
    {
        public float aileron, elevator, rudder, flaps, brake, gearDrag, steer, spoiler;
        public float4 thrust;            // newtons from each engine
        public float3 forward;
        // DC-10 only; all zero on other aircraft
        public float4 slats;             // how far out: left inboard, left outboard, right inboard, right outboard
        public float slatted;            // 1 = this wing has slats at all, so its stall depends on them
        public float stallAt;            // a wing with its own stalling angle; 0 = the usual one
        public float outerAileron;       // 0 locked in neutral, 1 free
        public float rollSpoiler;        // flight spoilers helping the ailerons: below 0 left wing, above 0 right
        public float transonic;          // 1 = drag climbs steeply close to the speed of sound
    }

    /// <summary>
    /// XPBD soft body with many small substeps. Beams yield (keep the bend) and snap.
    /// Also does lift and drag, engine thrust and contact with the ground.
    /// </summary>
    [BurstCompile(FloatPrecision.Standard, FloatMode.Default)]
    public partial struct StepJob : IJob
    {
        public float dt;
        public int substeps;
        public Controls controls;
        public GroundField ground;
        public float soilStrength, soilPlough;     // newtons per node it can bear; drag on anything ploughing

        // Positions are double: one substep of gravity moves a node a few millionths of a metre,
        // far less than a float can hold a few kilometres from the origin.
        public NativeArray<double3> pos, prev;
        public NativeArray<float3> vel;
        public NativeArray<float> invMass, damage;
        [ReadOnly] public NativeArray<NodeInfo> info;
        public NativeArray<float4> soil;          // per node: base height, slope x, slope z, hard surface
        public NativeArray<float2> soilAt;
        public NativeArray<Beam> beams;
        [ReadOnly] public NativeArray<Panel> panels;
        [ReadOnly] public NativeArray<EngineSpec> engines;
        [ReadOnly] public NativeArray<float3> push;      // rotor and the like; empty for the aeroplanes
        public NativeList<int> broken;
        public NativeList<float4> impacts;        // position, speed
        public NativeArray<float> slam;           // hardest speed each node met the ground at this step
        [ReadOnly] public NativeArray<int2> contacts;   // node and beam pairs that may touch

        // holding the airframe rigid in clean flight (see Rigid.cs)
        public float rigidity;
        [ReadOnly] public NativeArray<float3> shapeRest;
        [ReadOnly] public NativeArray<float> shapeWeight;
        public NativeArray<quaternion> shapeTurn;
        public NativeArray<float> shapeOut;
        float hold;

        // keeping the tail section in shape through a violent crash (see TailSection.cs)
        public float tailHold;
        [ReadOnly] public NativeArray<float3> tailRest;
        [ReadOnly] public NativeArray<float> tailWeight;

        const float Gravity = 9.81f;
        const float Air = 1.1f;

        public void Execute()
        {
            float h = dt / substeps;
            hold = rigidity;
            shapeOut[0] = 0f;
            SampleGround();
            for (int s = 0; s < substeps; s++)
            {
                Forces(h);
                for (int i = 0; i < pos.Length; i++)
                {
                    float3 v = vel[i];
                    v.y -= Gravity * h;
                    // in a lake or the sea: heavy drag, and a little lift
                    float sunk = GroundField.WaterLevel - (float)pos[i].y;
                    if (sunk > -0.3f && soil[i].x < GroundField.WaterLevel - 0.2f)
                    {
                        float wet = math.saturate((sunk + 0.3f) / 1.5f);
                        v /= 1f + h * (0.5f + 0.018f * math.length(v)) * wet;
                        v.y += 5f * h * wet;
                    }
                    prev[i] = pos[i];
                    pos[i] += (double3)(v * h);
                }
                SolveBeams(h, (s & 1) == 0);
                if ((s & 1) == 0) Pieces(h);
                if (hold > 0f) HoldShape(hold);
                else if (tailHold > 0f) Match(tailRest, tailWeight, tailHold, true, out _);
                Contacts(h);
                if (treePairs.Length > 0) Trees(h);
                for (int i = 0; i < pos.Length; i++)
                {
                    float3 v = (float3)(pos[i] - prev[i]) / h;
                    float speed = math.length(v);
                    if (speed > 320f) v *= 320f / speed;
                    vel[i] = v;
                }
            }
        }

        void SampleGround()
        {
            for (int i = 0; i < pos.Length; i++)
            {
                float3 p = (float3)pos[i];
                float h = GroundField.BaseHeight(p.x, p.z);
                float4 s = new float4(h, 0, 0, GroundField.IsPaved(p.x, p.z) ? 1 : 0);
                if (p.y - h < 25f)
                {
                    s.y = (GroundField.BaseHeight(p.x + 2f, p.z) - h) * 0.5f;
                    s.z = (GroundField.BaseHeight(p.x, p.z + 2f) - h) * 0.5f;
                }
                soil[i] = s;
                soilAt[i] = p.xz;
            }
        }

        void Forces(float h)
        {
            for (int k = 0; k < panels.Length; k++)
            {
                Panel p = panels[k];
                double3 corner = pos[p.n.x];
                float3 li = float3.zero, lo = (float3)(pos[p.n.y] - corner), ti = (float3)(pos[p.n.z] - corner), to = (float3)(pos[p.n.w] - corner);
                float3 chord = (li + lo) - (ti + to);
                float3 span = (lo + to) - (li + ti);
                if (math.lengthsq(span) > p.restSpan * p.restSpan * 4f * 2.2f) continue;   // torn off
                float3 normal = math.cross(chord, span);
                float nl = math.length(normal);
                if (nl < 0.01f) continue;
                normal *= p.sign / nl;
                float3 v = (vel[p.n.x] + vel[p.n.y] + vel[p.n.z] + vel[p.n.w]) * 0.25f;
                float speed = math.length(v);
                if (speed < 4f) continue;
                float3 dir = v / speed;
                float3 forward = math.normalizesafe(chord);
                float aileron = controls.aileron * p.gain.x;
                if (p.locked > 0f) aileron *= controls.outerAileron;
                float alpha = math.atan2(-math.dot(dir, normal), math.dot(dir, forward)) + p.incidence
                              + aileron + controls.elevator * p.gain.y
                              + controls.rudder * p.gain.z;
                float a = math.abs(alpha);
                float stall = p.wing != 0f && controls.stallAt > 0f ? controls.stallAt : 0.28f, letGo = 2.4f, cling = 1.05f;
                if (p.wing != 0f && controls.stallAt > 0f) letGo = 4f;
                if (p.wing != 0f && controls.slatted > 0f)
                {
                    // flaps on their own lower the stalling angle, slats raise it a long way (NTSB AAR-79-17)
                    int slat = (p.wing < 0f ? 0 : 2) + (math.abs(p.wing) > 1.5f ? 1 : 0);
                    stall = 0.31f - 0.12f * math.saturate(controls.flaps * 3f) + 0.22f * controls.slats[slat];
                    // flaps down with the slats gone from this stretch: it lets go early and all at once
                    if (controls.flaps > 0.05f && controls.slats[slat] < 0.5f)
                    {
                        stall -= 0.03f;
                        letGo = 8f;
                        cling = 0.5f;
                    }
                }
                float flapNow = p.flapJam > 0f ? p.flapJam - 1f : controls.flaps;
                // flaps lift the whole curve; they must not count towards the stall angle
                float camber = 4.7f * flapNow * p.gain.w * math.saturate(1f - (a - stall) * 2.4f);
                float cl = 4.7f * alpha;
                float cd = 0.011f + 0.045f * (cl + camber) * (cl + camber);
                if (a > stall)
                {
                    float flat = cling * math.abs(math.sin(2f * a));
                    cl = math.sign(alpha) * math.max(4.7f * stall * (1f - (a - stall) * letGo), flat);
                    float s = math.sin(a);
                    cd = 0.1f + 1.2f * s * s;
                }
                cl += camber;
                if (p.gain.w > 0) cd += (p.wing != 0f ? 0.075f : 0.055f) * flapNow;
                if (controls.transonic > 0f) cd += math.max(speed / 340f - 0.8f, 0f) * 0.25f;
                if (p.spoil > 0f)
                {
                    float raised = p.spoil * controls.spoiler;
                    if (p.wing != 0f) raised = p.spoil * math.max(controls.spoiler, math.saturate(controls.rollSpoiler * math.sign(p.wing)));
                    if (p.spoilJam > 0f) raised = p.spoil * (p.spoilJam - 1f);
                    cl *= 1f - 0.6f * raised;
                    cd += 0.11f * raised;
                }
                float3 lift = math.normalizesafe(normal - dir * math.dot(normal, dir));
                float3 force = (lift * cl - dir * cd) * (0.5f * Air * speed * speed * math.min(nl * 0.25f, p.area * 1.3f));
                // pushed close to the box's twisting axis, so a loaded wing bends without winding itself up
                Push(p.n.x, force * p.lead, h);
                Push(p.n.y, force * p.lead, h);
                Push(p.n.z, force * (0.5f - p.lead), h);
                Push(p.n.w, force * (0.5f - p.lead), h);
            }

            for (int i = 0; i < pos.Length; i++)
            {
                NodeInfo n = info[i];
                float area = n.wheel != 0 ? n.drag * controls.gearDrag : n.drag;
                if (area <= 0) continue;
                float3 v = vel[i];
                float speed = math.length(v);
                // implicit, so a light node can never be thrown backwards
                float k = 0.5f * Air * area * speed * invMass[i] * h;
                vel[i] = v / (1f + k);
            }

            for (int i = 0; i < push.Length; i++) Push(i, push[i], h);

            for (int e = 0; e < engines.Length; e++)
            {
                float thrust = controls.thrust[e];
                if (thrust == 0) continue;       // below zero is reverse thrust
                EngineSpec spec = engines[e];
                float3 axis = math.normalizesafe((float3)(pos[spec.front] - pos[spec.back]));
                float3 each = axis * (thrust / spec.count);
                for (int i = spec.start; i < spec.start + spec.count; i++) Push(i, each, h);
            }
        }

        void Push(int i, float3 force, float h) => vel[i] += force * (invMass[i] * h);

        void SolveBeams(float h, bool forward)
        {
            int count = beams.Length;
            for (int k = 0; k < count; k++)
            {
                int index = forward ? k : count - 1 - k;
                Beam beam = beams[index];
                if (beam.broken != 0) continue;
                double3 pa = pos[beam.a], pb = pos[beam.b];
                float3 d = (float3)(pb - pa);
                float len = math.length(d);
                if (len < 1e-5f) continue;
                float3 n = d / len;

                float gauge = math.max(beam.rest0, 0.8f);
                float stretch = (len - beam.rest0) / gauge;
                float mangled = math.saturate(damage[beam.a] + damage[beam.b] - 0.4f);
                if (beam.tough == 0 && (stretch > beam.snap || len < beam.rest0 * math.lerp(0.2f, 0.11f, mangled)))
                {
                    beam.broken = 1;
                    beams[index] = beam;
                    broken.Add(index);
                    damage[beam.a] = math.min(damage[beam.a] + 0.16f, 1.5f);
                    damage[beam.b] = math.min(damage[beam.b] + 0.16f, 1.5f);
                    continue;
                }

                float c = len - beam.rest;
                float strain = c / gauge;
                if (math.abs(strain) > beam.yield)
                {
                    float excess = (math.abs(strain) - beam.yield) * math.sign(strain);
                    float rest = beam.rest + excess * gauge * 0.3f;
                    rest = math.clamp(rest, beam.rest0 * math.lerp(0.4f, 0.24f, mangled), beam.rest0 + gauge * beam.snap * 0.65f);
                    // the tail section dents but keeps its shape
                    if (beam.tough != 0) rest = math.clamp(rest, beam.rest0 - gauge * 0.05f, beam.rest0 + gauge * 0.05f);
                    float bend = math.abs(rest - beam.rest) / gauge;
                    damage[beam.a] = math.min(damage[beam.a] + bend * 0.9f, 1.5f);
                    damage[beam.b] = math.min(damage[beam.b] + bend * 0.9f, 1.5f);
                    beam.rest = rest;
                    beams[index] = beam;
                    c = len - rest;
                }

                float wa = invMass[beam.a], wb = invMass[beam.b];
                float alpha = beam.compliance / (h * h);
                // crumpled metal soaks up energy instead of springing back
                float crushed = math.saturate(damage[beam.a] + damage[beam.b]);
                float gamma = beam.compliance * beam.damping * (1f + 5f * crushed) / h;
                float rate = math.dot(n, (float3)((pb - prev[beam.b]) - (pa - prev[beam.a])));
                float lambda = (-c - gamma * rate) / ((1f + gamma) * (wa + wb) + alpha);
                pos[beam.a] = pa - (double3)(n * (wa * lambda));
                pos[beam.b] = pb + (double3)(n * (wb * lambda));
            }
        }

        void Contacts(float h)
        {
            for (int i = 0; i < pos.Length; i++)
            {
                double3 exact = pos[i];
                float3 p = (float3)exact;
                float3 fix = float3.zero;
                float4 s = soil[i];
                float2 off = p.xz - soilAt[i];
                float baseHeight = s.x + s.y * off.x + s.z * off.y;
                NodeInfo n = info[i];
                if (p.y - n.radius > baseHeight + 1f) continue;

                // dirt grips whatever has dug into it, so buried wreckage cannot spring straight back out
                if (s.w <= 0.5f && n.wheel == 0 && baseHeight - (p.y - n.radius) > 0.15f)
                {
                    float rising = (float)(exact.y - prev[i].y) / h;
                    if (rising > 1.5f)
                    {
                        exact.y -= (rising - 1.5f) * math.min(45f * h, 1f) * h;
                        pos[i] = exact;
                    }
                }

                float surface = baseHeight + ground.Delta(p.x, p.z);
                float pen = (float)(surface + n.radius - exact.y);
                if (pen <= 0) continue;
                // the airframe itself has met the ground: from here on it is a soft body again
                if (shapeWeight[i] > 0f)
                {
                    hold = 0f;
                    shapeOut[0] = 1f;
                }

                float3 move = (float3)(exact - prev[i]);
                // how violently this node met the ground: mostly speed into it, but very fast sliding rips things too
                float3 surfaceNormal = math.normalize(new float3(-s.y, 1f, -s.z));
                float into = -math.dot(vel[i], surfaceNormal);
                float skid = n.wheel != 0 ? 0f : math.max(math.length(vel[i] + surfaceNormal * into) - 90f, 0f) * (s.w > 0.5f ? 0.09f : 0.34f);
                slam[i] = math.max(slam[i], into + skid);
                float down = math.max(-move.y / h, 0f);
                float slide = math.length(move.xz) / h;
                bool hard = s.w > 0.5f;
                bool wheel = n.wheel != 0;
                float impact = down + slide * 0.12f;
                if (wheel) impact = down;

                // Firm until something hits it harder than it can bear; then it gives way and keeps the shape.
                float below = math.max(baseHeight - (p.y - n.radius), 0f);
                float push;
                if (hard) push = pen;
                else if (impact > (wheel ? 3.5f : 2.5f) && below < GroundField.MaxDepth - 0.15f)
                {
                    float strength = (wheel ? 240000f : soilStrength) * (1f + below * 2.0f);   // newtons per node, firmer deeper down
                    push = math.min(pen * 0.5f, strength * invMass[i] * h * h);
                    if (pen - push > 0.006f)
                    {
                        ground.Press(p.x, p.z, p.y + push - n.radius - baseHeight, wheel ? 0.7f : 1.2f + math.min(math.max(impact - 10f, 0f) * 0.07f, 3f));
                        surface = baseHeight + ground.Delta(p.x, p.z);
                    }
                }
                else push = pen * 0.5f;
                // The ground stops what is arriving and eases out anything buried, never faster than 2.5 m/s.
                // A bigger correction turns into speed and fires wreckage back out like a slingshot.
                float3 outward = math.normalize(new float3(-s.y, 1f, -s.z));
                float leaving = math.dot(move, outward) / h;
                push = math.min(push, math.max(2.5f - leaving, 0f) * h / outward.y);
                fix.y += push;

                float3 tangent = new float3(move.x, 0, move.z);
                if (wheel)
                {
                    float3 f = math.normalizesafe(new float3(controls.forward.x, 0, controls.forward.z), new float3(0, 0, 1));
                    if (n.wheel == 2) f = math.mul(quaternion.RotateY(controls.steer), f);
                    float along = math.dot(tangent, f);
                    float3 across = tangent - f * along;
                    float grip = push + 1e-7f;
                    float rolling = (0.015f + controls.brake * 0.45f + (hard ? 0f : 0.07f)) * grip;
                    fix -= f * (math.sign(along) * math.min(math.abs(along), rolling));
                    float side = math.length(across);
                    if (side > 1e-7f) fix -= across * (math.min(side, 0.8f * grip) / side);
                }
                else
                {
                    float length = math.length(tangent);
                    if (length > 1e-7f)
                    {
                        float mu = hard ? 0.5f : 0.7f;
                        float stop = mu * push;
                        // ploughing: soil heaped in front of anything below the old surface
                        if (!hard && below > 0.08f) stop += soilPlough * math.min(below, 1.5f) * slide * slide * invMass[i] * h * h;
                        fix -= tangent * (math.min(length, stop) / length);
                    }
                }
                pos[i] = exact + (double3)fix;

                float speed = math.length(move) / h;
                if (!wheel && impact > 5f)
                {
                    damage[i] = math.min(damage[i] + (impact - 5f) * 0.004f, 1.5f);
                }
                if ((impact > 4f || (!wheel && slide > 12f)) && impacts.Length < impacts.Capacity && (i + (int)(p.x * 7f)) % 9 == 0)
                    impacts.AddNoResize(new float4(p.x, surface, p.z, hard ? -speed : speed));
            }
        }

        /// <summary>Keeps pieces of the wreck out of one another: each listed node stays clear of its beam.</summary>
        void Pieces(float h)
        {
            const float radius = FindContactsJob.Radius;
            for (int k = 0; k < contacts.Length; k++)
            {
                int i = contacts[k].x, index = contacts[k].y;
                Beam beam = beams[index];
                if (beam.broken != 0) continue;
                int a = beam.a, c = beam.b;
                double3 p = pos[i], pa = pos[a], pc = pos[c];
                float3 along = (float3)(pc - pa), off = (float3)(p - pa);
                float t = math.saturate(math.dot(off, along) / math.max(math.lengthsq(along), 1e-6f));
                float3 d = off - along * t;
                float sq = math.lengthsq(d);
                if (sq > radius * radius * 4f) continue;

                // which side it was on a moment ago, so something moving fast is not let through
                float3 was = (float3)(prev[i] - prev[a]), wasAlong = (float3)(prev[c] - prev[a]);
                float t0 = math.saturate(math.dot(was, wasAlong) / math.max(math.lengthsq(wasAlong), 1e-6f));
                float3 before = was - wasAlong * t0;
                float dist = math.sqrt(sq);
                float3 n = dist > 1e-3f ? d / dist : math.normalizesafe(before, new float3(0, 1, 0));
                if (math.dot(d, before) < 0f && math.lengthsq(before) > 1e-4f)
                {
                    n = math.normalize(before);
                    dist = -dist;
                }
                if (dist >= radius) continue;

                float3 move = (float3)(p - prev[i]) - math.lerp((float3)(pa - prev[a]), (float3)(pc - prev[c]), t);
                float closing = -math.dot(move, n);
                float push = math.max(closing, 0f) + math.min(radius - dist, 2f * h);
                float wi = invMass[i], wa = invMass[a], wc = invMass[c];
                float lambda = push / (wi + wa * (1f - t) * (1f - t) + wc * t * t);
                float3 rub = (move + n * closing) * 0.03f;
                pos[i] = p + (double3)(n * (lambda * wi) - rub);
                pos[a] = pa - (double3)(n * (lambda * wa * (1f - t)));
                pos[c] = pc - (double3)(n * (lambda * wc * t));

                float speed = closing / h;
                if (speed < 7f) continue;
                float hurt = math.min((speed - 7f) * 0.008f, 0.2f);
                damage[i] = math.min(damage[i] + hurt, 1.5f);
                damage[a] = math.min(damage[a] + hurt * 0.6f, 1.5f);
                damage[c] = math.min(damage[c] + hurt * 0.6f, 1.5f);
                if (impacts.Length < impacts.Capacity && k % 5 == 0) impacts.AddNoResize(new float4((float3)p, -speed));
                // a hard enough blow goes straight through what it hits
                if (speed > 28f && beam.tough == 0 && (math.hash(new int2(index, 3)) & 1) == 0)
                {
                    beam.broken = 1;
                    beams[index] = beam;
                    broken.Add(index);
                }
            }
        }
    }
}
