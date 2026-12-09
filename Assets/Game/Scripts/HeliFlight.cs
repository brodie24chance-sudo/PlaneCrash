using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// Flying the helicopter. The forces are real ones on the soft body (rotor lift along the mast, a
    /// turning couple from the cyclic and tail rotor, drag), and what makes it easy is a stability system
    /// like a real autopilot's: let go and it levels, stops and holds its height and heading.
    /// </summary>
    public partial class Aircraft
    {
        const float MaxLoad = 1.55f;           // most the rotor can lift, in weights

        public struct BladeBreak
        {
            public int blade;                  // which of the four, or -1 for the tail rotor
            public float3 at, velocity, along;
        }

        public readonly List<BladeBreak> bladeBreaks = new List<BladeBreak>();
        public float rotorSpeed = 1f;          // 1 = flying revs
        public float lift;                     // newtons from the main rotor
        public int bladesLeft = 4;
        public bool tailRotorLost;
        public bool grounded;

        NativeArray<float3> push;              // outside force on each node; empty for the aeroplanes
        float holdHeight, holdHeading, trimForward, trimRight, strikeWait, vibration;
        float levelTilt;                       // how far off level the skeleton's own centre line is

        public bool RotorAttached => component[frame.hubNode] == component[frame.rings[ringMid][0]];

        void InitHeli()
        {
            float3 line = math.normalize(RestCentre(ringFront) - RestCentre(ringBack));
            levelTilt = -math.asin(line.y);
            UpdateState(0f);
            holdHeight = centre.y;
            holdHeading = heading;
        }

        float3 RestCentre(int ring)
        {
            float3 sum = 0;
            foreach (int i in frame.rings[ring]) sum += frame.pos[i];
            return sum / frame.rings[ring].Length;
        }

        float SkidClearance()
        {
            float least = float.MaxValue;
            foreach (GearLeg leg in frame.gear)
                foreach (int w in leg.wheels)
                {
                    float3 p = (float3)pos[w];
                    least = math.min(least, p.y - ground.Height(p.x, p.z) - 0.09f);
                }
            return least;
        }

        void Hover(float dt, PilotInput input)
        {
            bladeBreaks.Clear();
            for (int i = 0; i < push.Length; i++) push[i] = 0f;

            // the main body as one thing: mass, middle, speed and how it is turning
            int body = component[frame.rings[ringMid][0]];
            double mass = 0;
            double3 at = 0, momentum = 0;
            for (int i = 0; i < pos.Length; i++)
            {
                if (component[i] != body || invMass[i] <= 0f) continue;
                double m = 1.0 / invMass[i];
                mass += m;
                at += pos[i] * m;
                momentum += (double3)vel[i] * m;
            }
            if (mass < 100) return;
            double3 c = at / mass;
            float3 v = (float3)(momentum / mass);
            double3x3 inertia = double3x3.zero;
            double3 spinSum = 0;
            for (int i = 0; i < pos.Length; i++)
            {
                if (component[i] != body || invMass[i] <= 0f) continue;
                double m = 1.0 / invMass[i];
                double3 r = pos[i] - c;
                spinSum += math.cross(r, (double3)(vel[i] - v)) * m;
                double rr = math.lengthsq(r);
                inertia.c0 += (new double3(rr, 0, 0) - r * r.x) * m;
                inertia.c1 += (new double3(0, rr, 0) - r * r.y) * m;
                inertia.c2 += (new double3(0, 0, rr) - r * r.z) * m;
            }
            float3 omega = math.abs(math.determinant(inertia)) > 1e-3 ? (float3)math.mul(math.inverse(inertia), spinSum) : float3.zero;

            float weight = (float)mass * 9.81f;
            bool mast = component[frame.hubNode] == body;
            // with most of the rotor gone the turbine tears itself apart and stops
            if (bladesLeft <= 2) engineRunning[0] = false;
            bool power = engineRunning[0] && mast;
            bool flies = mast && bladesLeft == 4;
            if (component[frame.tailHubNode] != body) tailRotorLost = true;
            float height = SkidClearance();
            grounded = height < 0.08f || altitude < 0.12f;

            // ---- collective: up and down
            float stick = math.clamp(input.throttle, -1f, 1f);
            float climb;
            if (math.abs(stick) > 0.05f)
            {
                climb = stick * (stick > 0f ? 7f : 6f);
                holdHeight = (float)c.y + climb * 0.35f;
            }
            else climb = math.clamp((holdHeight - (float)c.y) * 0.9f, -3f, 3f);
            climb = math.max(climb, -(0.8f + math.max(height, 0f) * 0.4f));       // eases itself onto the ground
            bool sitting = grounded && stick <= 0.05f;
            if (!power)
            {
                // engine out: hold a steady glide on the windmilling rotor, then spend its speed in a flare
                climb = height > 22f ? -9f : -(1f + math.max(height, 0f) * 0.35f);
                sitting = grounded;
            }
            if (sitting)
            {
                holdHeight = (float)c.y;
                holdHeading = heading;
                trimForward = trimRight = 0f;
            }
            float rise = math.clamp((climb - v.y) * 2.2f, -6f, 5f);
            float spin2 = rotorSpeed * rotorSpeed;
            float most = flies ? weight * MaxLoad * spin2 : 0f;
            float wanted = sitting ? 0f : math.clamp(weight * (1f + rise / 9.81f) / math.max(up.y, 0.55f), 0f, most);
            lift += (wanted - lift) * math.saturate(dt / (sitting ? 0.5f : 0.22f));
            lift = math.min(lift, most);
            float load = lift / weight;
            throttle = math.saturate(load / MaxLoad);

            // ---- rotor speed
            if (bladesLeft == 0) rotorSpeed = math.max(rotorSpeed - dt * 0.5f, 0f);
            else if (!mast) rotorSpeed = math.max(rotorSpeed - dt * 0.15f, 0f);
            else if (power) rotorSpeed = Approach(rotorSpeed, bladesLeft == 4 ? 1f : 0.75f, dt * 0.4f);
            else
            {
                float feed = grounded ? -0.09f : -0.13f * load - 0.015f + 0.016f * math.max(-v.y, 0f) + 0.0015f * math.length(v.xz);
                rotorSpeed = math.clamp(rotorSpeed + feed * dt, 0f, 1.04f);
            }

            // ---- cyclic and pedals
            float3 ahead = math.normalizesafe(new float3(forward.x, 0, forward.z), new float3(0, 0, 1));
            float3 side = math.cross(new float3(0, 1, 0), ahead);
            float vf = math.dot(v, ahead), vr = math.dot(v, side);
            float fore = -input.pitch, across = input.roll;        // W flies forward, D to the right
            float fast = math.saturate((vf - 12f) / 12f);
            float control = flies ? math.saturate(spin2 * 1.2f) : 0f;
            if (grounded) control *= math.saturate((load - 0.6f) / 0.3f);

            float3 alpha;
            if (!hydraulicsLost)
            {
                float leanForward, leanRight;
                bool settling = math.length(v.xz) < 4f && !grounded;
                if (math.abs(fore) > 0.05f) leanForward = fore * math.radians(fore > 0f ? 17f : 12f);
                else
                {
                    leanForward = math.atan(math.clamp(-vf * 0.5f + trimForward, -3.2f, 3.2f) / 9.81f);
                    if (settling) trimForward = math.clamp(trimForward - vf * dt * 0.1f, -1f, 1f);
                }
                if (math.abs(across) > 0.05f) leanRight = across * math.radians(math.lerp(18f, 32f, fast));
                else
                {
                    leanRight = math.atan(math.clamp(-vr * 0.7f + trimRight, -3f, 3f) * (1f - fast) / 9.81f);
                    if (settling) trimRight = math.clamp(trimRight - vr * dt * 0.1f, -1f, 1f);
                }
                // close to the ground it will not rear back far enough to put the tail in, or dive onto its toes
                float room = math.saturate((height - 1.5f) / 8f);
                leanForward = math.clamp(leanForward, -math.radians(math.lerp(4f, 18f, room)), math.radians(math.lerp(9f, 18f, room)));
                if (tailRotorLost) trimForward = trimRight = 0f;
                float3 aim = math.normalize(new float3(0, 1, 0) + ahead * math.tan(leanForward) + side * math.tan(leanRight));
                float3 over = math.cross(up, aim);
                float sine = math.length(over);
                float angle = math.atan2(sine, math.dot(up, aim));
                float3 turn = over / math.max(sine, 1e-5f) * math.min(angle * 3f, 1.2f);

                float yaw;
                if (math.abs(input.yaw) > 0.05f)
                {
                    yaw = input.yaw * 0.9f;
                    holdHeading = heading;
                }
                else if (vf > 10f)
                {
                    // at speed it flies like a plane: banking turns it and the nose follows the flight path
                    float round = 9.81f * math.tan(math.clamp(bank, -0.9f, 0.9f)) / math.max(vf, 14f);
                    yaw = round * fast + math.clamp(math.atan2(vr, vf) * 1.5f, -0.5f, 0.5f);
                    holdHeading = heading;
                }
                else yaw = math.clamp(Wrap(holdHeading - heading) * 1.8f, -0.8f, 0.8f);
                alpha = (turn + new float3(0, yaw, 0) - omega) * 5f;
            }
            else
            {
                // hydraulics gone: the stick only sets how fast it rotates, and nothing levels it for you
                float3 turn = right * (fore * 0.7f) - forward * (across * 0.8f) + up * (input.yaw * 0.8f);
                alpha = (turn - omega) * 2f;
            }
            float pull = math.length(alpha);
            if (pull > 3.5f) alpha *= 3.5f / pull;

            if (tailRotorLost)
            {
                // nothing left to hold the body against the rotor's twist
                alpha -= up * math.dot(alpha, up);
                alpha *= control;
                if (mast)
                {
                    // flying fast, the fin keeps it more or less straight; bringing it down, the throttle
                    // comes off near the ground and the twist goes with it
                    float wind = math.saturate((vf - 10f) / 16f);
                    float eased = stick < -0.05f ? math.lerp(0.2f, 1f, math.saturate((height - 1f) / 6f)) : 1f;
                    float twist = (1.25f * load + (power ? 0.1f : 0f)) * eased * (1f - 0.85f * wind);
                    float turning = math.dot(omega, up);
                    float vane = math.clamp(math.atan2(vr, math.max(vf, 1f)), -0.8f, 0.8f) * 2.5f - turning * 1.2f;
                    alpha += up * (twist - turning * 0.7f * math.saturate(load * 2f) + vane * wind);
                }
            }
            else alpha *= control;

            // the spinning rotor still holds it upright as the skids touch and drag
            if (height < 0.6f && bladesLeft == 4 && mast && up.y > 0.87f)
            {
                float3 tipping = omega - up * math.dot(omega, up);
                alpha += (math.cross(up, new float3(0, 1, 0)) * 5f - tipping * 4f) * math.saturate(spin2 * 3f) * (1f - control);
            }

            // air pushing on the broad side of it
            float3 extra = -side * (vr * math.abs(vr) * 1.4f / (float)mass);
            vibration = flies || !mast ? 0f : rotorSpeed * rotorSpeed;
            if (vibration > 0.04f)
            {
                float phase = (float)(rotorClock += dt) * 41f * rotorSpeed;
                extra += (right * math.sin(phase) + forward * math.cos(phase)) * (7f * vibration);
            }

            float onMast = 0f;
            foreach (int n in frame.mastNodes)
                if (component[n] == body) onMast += frame.mass[n];
            for (int i = 0; i < pos.Length; i++)
            {
                if (component[i] != body || invMass[i] <= 0f) continue;
                float m = 1f / invMass[i];
                push[i] = m * (math.cross(alpha, (float3)(pos[i] - c)) + extra);
            }
            if (mast && onMast > 0f)
                foreach (int n in frame.mastNodes)
                    if (component[n] == body) push[n] += up * (lift * frame.mass[n] / onMast);
        }

        double rotorClock;

        // ------------------------------------------------------------ blades meeting things
        float3 MastAxis()
        {
            double3 base_ = 0;
            for (int i = 0; i < frame.mastNodes.Count - 1; i++) base_ += pos[frame.mastNodes[i]];
            base_ /= frame.mastNodes.Count - 1;
            return math.normalizesafe((float3)(pos[frame.hubNode] - base_), up);
        }

        bool BladeStrikes(float3 p)
        {
            if (p.y < ground.Height(p.x, p.z) + 0.1f) return true;
            for (int t = 0; t < gathered.Count; t++)
            {
                float4 tree = trunks[t];
                float over = p.y - tree.y;
                if (over < 0f || over > 8.5f * tree.w) continue;
                float reach = over > 2f * tree.w ? 1.2f * tree.w : 0.3f * tree.w;
                if (math.distance(p.xz, tree.xz) < reach) return true;
            }
            return false;
        }

        void RotorStrikes(float dt)
        {
            strikeWait -= dt;
            // a violent enough arrival whips the tail boom off
            float blow = 0f;
            for (int i = 0; i < slam.Length; i++)
                if (frame.part[i] != Part.Gear && frame.part[i] != Part.Rotor) blow = math.max(blow, slam[i]);
            if (blow > 15f || (blow > 8f && airspeed > 28f)) Sever("boom");
            // flailing into the ground at speed, the last of the blades wrench the gearbox out of the roof
            if (bladesLeft == 0 && blow > 4f && airspeed > 22f) Sever("mast");
            if (rotorSpeed < 0.2f) return;

            // a really hard arrival flaps the blades into the boom even if the disc stays clear
            if (bladesLeft > 0 && strikeWait <= 0f && RotorAttached)
            {
                float hardest = 0f;
                for (int i = 0; i < slam.Length; i++)
                    if (frame.part[i] != Part.Gear) hardest = math.max(hardest, slam[i]);
                if (hardest > 11f) LoseBlade();
            }

            if (bladesLeft > 0 && strikeWait <= 0f)
            {
                float3 hub = (float3)pos[frame.hubNode];
                float3 axis = MastAxis();
                float3 one = math.normalizesafe(forward - axis * math.dot(forward, axis), right);
                float3 two = math.cross(axis, one);
                for (int k = 0; k < 20 && bladesLeft > 0; k++)
                {
                    float a = k * math.PI / 10f;
                    float3 outward = one * math.cos(a) + two * math.sin(a);
                    foreach (float share in new[] { 1f, 0.68f, 0.36f })
                    {
                        float3 p = hub + outward * (Airframe.RotorRadius * share);
                        if (!BladeStrikes(p)) continue;
                        BreakBlade(outward, p);
                        k = 20;
                        break;
                    }
                }
            }

            if (!tailRotorLost)
            {
                float3 hub = (float3)pos[frame.tailHubNode];
                for (int k = 0; k < 8; k++)
                {
                    float a = k * math.PI / 4f;
                    float3 p = hub + (up * math.cos(a) + forward * math.sin(a)) * Airframe.TailRotorRadius;
                    if (!BladeStrikes(p)) continue;
                    impacts.Add(new float4(p, 18f));
                    LoseTailRotor();
                    break;
                }
            }
        }

        /// <summary>Rips the airframe apart at one of its joints.</summary>
        void Sever(string name)
        {
            foreach (Joint joint in frame.joints)
                if (joint.name == name && !joint.torn)
                {
                    joint.torn = true;
                    joint.rate = 45f;
                }
        }

        public void LoseTailRotor()
        {
            if (tailRotorLost) return;
            tailRotorLost = true;
            float3 at = (float3)pos[frame.tailHubNode];
            bladeBreaks.Add(new BladeBreak { blade = -1, at = at, along = up, velocity = vel[frame.tailHubNode] - right * 9f + up * 6f });
        }

        /// <summary>One of the main blades breaks off, from the failures menu or a knock.</summary>
        public void LoseBlade()
        {
            if (bladesLeft <= 0) return;
            float a = chance.NextFloat(0f, 2f * math.PI);
            float3 axis = MastAxis();
            float3 one = math.normalizesafe(forward - axis * math.dot(forward, axis), right);
            float3 outward = one * math.cos(a) + math.cross(axis, one) * math.sin(a);
            BreakBlade(outward, (float3)pos[frame.hubNode] + outward * 3f);
        }

        void BreakBlade(float3 outward, float3 where)
        {
            bladesLeft--;
            strikeWait = 0.06f;
            float3 axis = MastAxis();
            float3 round = math.cross(axis, outward);
            float3 hub = (float3)pos[frame.hubNode];
            bladeBreaks.Add(new BladeBreak
            {
                blade = bladesLeft, at = hub + outward * 3f, along = outward,
                velocity = vel[frame.hubNode] + round * (38f * rotorSpeed) + outward * (9f * rotorSpeed) + new float3(0, 4f, 0)
            });
            if (impacts.Length < impacts.Capacity) impacts.Add(new float4(where, 14f + 20f * rotorSpeed));

            // the jolt of it goes back into the airframe
            int body = component[frame.rings[ringMid][0]];
            if (component[frame.hubNode] == body)
            {
                float3 kick = (-axis * 0.45f + math.cross(outward, axis) * 0.5f) * rotorSpeed;
                for (int i = 0; i < pos.Length; i++)
                    if (component[i] == body) vel[i] += math.cross(kick, (float3)pos[i] - centre);
            }
            rotorSpeed *= 0.85f;
        }
    }
}
