using System;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PlaneCrash
{
    public struct PilotInput
    {
        public float pitch, roll, yaw, throttle;
        public bool brake;
    }

    /// <summary>One flying (or crashing) airliner: the soft body, its systems and a simple fly-by-wire.</summary>
    public partial class Aircraft : IDisposable
    {
        public const float SubstepTime = 0.00066f;
        public const float MaxThrust = 125000f;
        public const float GearSeconds = 6f;

        public readonly Airframe frame;
        public NativeArray<double3> pos, prev;
        public NativeArray<float3> vel;
        public NativeArray<float> invMass, damage;
        public NativeArray<NodeInfo> info;
        public NativeArray<float4> soil;
        public NativeArray<float2> soilAt;
        public NativeArray<Beam> beams;
        public NativeArray<Panel> panels;
        public NativeArray<EngineSpec> engines;
        public NativeList<int> broken;
        public NativeList<float4> impacts;
        public NativeArray<float> slam;
        public NativeArray<float> burnt;       // how charred each node is, from nearby fire
        public NativeArray<float> aflame;      // how much fire is licking over each node right now
        GroundField ground;

        // systems
        public float throttle = 0.4f;
        public bool gearDown;
        public float gearUp = 1f;             // 1 = fully retracted
        public int flapSetting;
        public float flaps;
        public readonly bool[] engineRunning = { true, true };
        public readonly float[] spool = { 0.4f, 0.4f };
        public readonly bool[] legAttached = { true, true, true };
        public Controls controls;
        public float soilStrength = 170000f, soilPlough = 35f;

        // state
        public float3 centre, velocity;
        public float3 forward = new float3(0, 0, 1), up = new float3(0, 1, 0), right = new float3(1, 0, 0);
        public float pitch, bank, heading, pitchRate, rollRate, yawRate;
        public float airspeed, verticalSpeed, altitude, gLoad = 1f;
        public int brokenCount;

        float pathHold, bankHold, elevatorTrim;
        float[] crush;                        // how badly each node's surroundings have been smashed, 0 to 1
        readonly int ringFront, ringMid, ringBack;

        public Aircraft(GroundField ground, float3 position, float speed, float pitchDegrees, bool wheelsDown = false)
        {
            this.ground = ground;
            frame = Airframe.Build();
            int n = frame.pos.Count;
            pos = new NativeArray<double3>(n, Allocator.Persistent);
            prev = new NativeArray<double3>(n, Allocator.Persistent);
            vel = new NativeArray<float3>(n, Allocator.Persistent);
            invMass = new NativeArray<float>(n, Allocator.Persistent);
            damage = new NativeArray<float>(n, Allocator.Persistent);
            info = new NativeArray<NodeInfo>(frame.info.ToArray(), Allocator.Persistent);
            soil = new NativeArray<float4>(n, Allocator.Persistent);
            soilAt = new NativeArray<float2>(n, Allocator.Persistent);
            beams = new NativeArray<Beam>(frame.beams.ToArray(), Allocator.Persistent);
            panels = new NativeArray<Panel>(frame.panels.ToArray(), Allocator.Persistent);
            engines = new NativeArray<EngineSpec>(frame.engines.ToArray(), Allocator.Persistent);
            broken = new NativeList<int>(512, Allocator.Persistent);
            impacts = new NativeList<float4>(160, Allocator.Persistent);
            slam = new NativeArray<float>(n, Allocator.Persistent);
            burnt = new NativeArray<float>(n, Allocator.Persistent);
            aflame = new NativeArray<float>(n, Allocator.Persistent);
            crush = new float[n];
            BuildCollision();

            ringFront = Ring(7.2f);
            ringMid = Ring(0f);
            ringBack = Ring(-7.2f);

            gearDown = wheelsDown;
            gearUp = wheelsDown ? 0f : 1f;

            quaternion attitude = quaternion.RotateX(-math.radians(pitchDegrees));
            var model = new float3[n];
            for (int i = 0; i < n; i++) model[i] = frame.pos[i];
            foreach (var leg in frame.gear)
                for (int w = 0; w < leg.wheels.Length; w++)
                    model[leg.wheels[w]] = GearPoint(leg, frame.pos[leg.wheels[w]], gearUp);

            float3 cg = float3.zero;
            float total = 0;
            for (int i = 0; i < n; i++)
            {
                cg += model[i] * frame.mass[i];
                total += frame.mass[i];
            }
            cg /= total;
            float3 velocity0 = new float3(0, 0, speed);
            for (int i = 0; i < n; i++)
            {
                pos[i] = position + cg + math.mul(attitude, model[i] - cg);
                prev[i] = pos[i];
                vel[i] = velocity0;
                invMass[i] = 1f / frame.mass[i];
            }
            UpdateGear(0f);
            pitch = math.radians(pitchDegrees);
            velocity = velocity0;
            airspeed = speed;
            UpdateState(0f);
            InitRigid();
        }

        int Ring(float z)
        {
            int best = 0;
            for (int r = 1; r < frame.ringZ.Count; r++)
                if (math.abs(frame.ringZ[r] - z) < math.abs(frame.ringZ[best] - z)) best = r;
            return best;
        }

        float3 RingCentre(int ring, NativeArray<double3> from)
        {
            double3 sum = 0;
            foreach (int i in frame.rings[ring]) sum += from[i];
            return (float3)(sum / frame.rings[ring].Length);
        }

        float3 RingVelocity(int ring)
        {
            float3 sum = 0;
            foreach (int i in frame.rings[ring]) sum += vel[i];
            return sum / frame.rings[ring].Length;
        }

        static float3 GearPoint(GearLeg leg, float3 restPoint, float up01)
        {
            quaternion q = quaternion.AxisAngle(leg.axis, leg.upAngle * up01);
            return leg.hinge + math.mul(q, restPoint - leg.hinge);
        }

        public void Step(float dt, PilotInput input)
        {
            broken.Clear();
            impacts.Clear();
            if (dt <= 0f) return;
            for (int i = 0; i < slam.Length; i++) slam[i] = 0f;
            FlyByWire(dt, input);
            UpdateSystems(dt, input);
            UpdateRigidity(dt);
            FindContacts(dt);

            new StepJob
            {
                dt = dt,
                substeps = math.clamp((int)math.ceil(dt / SubstepTime), 1, 60),
                controls = controls,
                ground = ground,
                soilStrength = soilStrength,
                soilPlough = soilPlough,
                pos = pos, prev = prev, vel = vel,
                invMass = invMass, damage = damage, info = info,
                soil = soil, soilAt = soilAt,
                beams = beams, panels = panels, engines = engines,
                broken = broken, impacts = impacts, slam = slam,
                contacts = contacts.AsArray(),
                rigidity = rigidity,
                shapeRest = shapeRest, shapeWeight = shapeWeight,
                shapeTurn = shapeTurn, shapeOut = shapeOut
            }.Run();

            Shock();
            Shatter(dt);
            ApplyBlasts();
            WindStress(dt);
            Crumple();
            Tear(dt);
            brokenCount += broken.Length;
            if (broken.Length > 0) Split();
            NoteDamage();
            UpdateState(dt);
        }

        /// <summary>
        /// A gentle arrival leaves the airframe in one piece. Hit anything harder than a joint can take
        /// and it parts there, so a rough crash comes apart into large sections.
        /// </summary>
        void Shock()
        {
            foreach (Joint joint in frame.joints)
            {
                if (joint.torn || joint.feel.Count == 0) continue;
                // count how many nodes met the ground hard enough, so one stray node cannot break anything
                int over = 0, far = 0;
                for (int k = 0; k < joint.feel.Count; k++)
                {
                    float hit = slam[joint.feel[k]] * joint.reach[k];
                    if (hit > joint.limit) over++;
                    if (hit > joint.limit * 1.4f) far++;
                }
                if (over < joint.needed) continue;
                joint.torn = true;
                joint.rate = far >= joint.needed ? 60f : 18f;
                if (joint.takes != null) joint.takes.torn = true;
            }
        }

        /// <summary>
        /// A violent hit does more than part the joints: the structure round it buckles, goes soft and
        /// rips. The harder the hit, the more of it is wrecked. Gentle arrivals never get here.
        /// </summary>
        void Crumple()
        {
            int hardest = 0;
            for (int i = 1; i < crush.Length; i++)
                if (slam[i] > slam[hardest]) hardest = i;
            // a really violent hit sends a shock through the airframe, weaker the farther it has to travel
            float shock = math.saturate((slam[hardest] - 45f) / 90f);

            bool worse = false;
            for (int i = 0; i < crush.Length; i++)
            {
                float level = math.saturate((slam[i] - 14f) / 36f);
                if (shock > 0f)
                    level = math.max(level, shock * math.saturate(1.2f - (float)math.distance(pos[i], pos[hardest]) / 34f));
                if (level <= crush[i] + 0.04f || (shattered != null && shattered[i])) continue;
                damage[i] = math.min(damage[i] + (level - crush[i]) * 0.8f, 1.5f);
                crush[i] = level;
                worse = true;
            }
            if (!worse) return;
            for (int b = 0; b < beams.Length; b++)
            {
                Beam beam = beams[b];
                var kind = (BeamKind)beam.kind;
                if (beam.broken != 0 || kind == BeamKind.Strut || kind == BeamKind.Axle) continue;
                if (shattered != null && (shattered[beam.a] || shattered[beam.b])) continue;
                float level = math.max(crush[beam.a], crush[beam.b]);
                if (level <= 0f) continue;
                Beam made = frame.beams[b];
                // some give way far sooner than others, so the metal rips raggedly instead of all at once
                float luck = math.frac(b * 0.618034f);
                beam.snap = made.snap * math.lerp(1f, 0.25f + 1.2f * luck * luck, level);
                beam.yield = made.yield * math.lerp(1f, 0.55f, level);
                beam.compliance = made.compliance * math.lerp(1f, 3.5f, level);
                beams[b] = beam;
            }
        }

        /// <summary>Joints that have started to fail carry on tearing over the next few frames.</summary>
        void Tear(float dt)
        {
            Func<int, float3> at = i => (float3)(pos[i] - pos[frame.noseTip]);
            foreach (Joint joint in frame.joints)
            {
                int total = joint.beams.Count, gone = 0;
                foreach (int b in joint.beams) if (beams[b].broken != 0) gone++;
                if (gone == total) continue;
                if (!joint.torn)
                {
                    joint.torn = gone > total * joint.brokenLimit
                                 || (joint.a0 != null && math.abs(Airframe.Angle(joint, at) - joint.restAngle) > joint.bendLimit);
                    if (!joint.torn) continue;
                }

                int snap = math.max(1, (int)((total - gone) * math.saturate(dt * joint.rate)));
                for (int n = 0; n < snap; n++)
                {
                    int worst = -1;
                    float most = -1e9f;
                    foreach (int b in joint.beams)
                    {
                        Beam beam = beams[b];
                        if (beam.broken != 0) continue;
                        float stretch = (float)math.distance(pos[beam.a], pos[beam.b]) - beam.rest;
                        if (stretch > most)
                        {
                            most = stretch;
                            worst = b;
                        }
                    }
                    if (worst < 0) break;
                    Beam torn = beams[worst];
                    torn.broken = 1;
                    beams[worst] = torn;
                    broken.Add(worst);
                    damage[torn.a] = math.min(damage[torn.a] + 0.1f, 1.5f);
                    damage[torn.b] = math.min(damage[torn.b] + 0.1f, 1.5f);
                }
            }
        }

        void FlyByWire(float dt, PilotInput input)
        {
            bool flying = airspeed > 60f && altitude > 6f;

            // Like an Airbus: centred stick holds the flight path, moving it commands more or less angle of attack.
            // Gains are small because 0.1 of elevator is already about two degrees of angle of attack.
            float path = math.asin(math.clamp(verticalSpeed / math.max(airspeed, 1f), -1f, 1f));
            float elevator;
            if (!flying)
            {
                // Near the ground, as in an Airbus flare, the stick moves the elevator on top of the trim.
                // Dropping the trim here would slam the nose down just before touchdown.
                pathHold = path;
                if (altitude < 0.4f) elevatorTrim = Approach(elevatorTrim, 0f, dt * 0.15f);
                float carry = math.saturate((airspeed - 45f) / 20f);
                elevator = (elevatorTrim - pitchRate * 0.8f) * carry + input.pitch * 0.7f;
            }
            else if (math.abs(input.pitch) > 0.05f)
            {
                pathHold = math.clamp(path, -math.radians(12f), math.radians(15f));
                if (math.abs(pathHold) < math.radians(1.5f)) pathHold = 0f;
                elevator = elevatorTrim + input.pitch * 0.42f - (pitchRate - input.pitch * math.radians(7f)) * 0.9f;
            }
            else
            {
                float slowest = math.lerp(90f, 70f, flaps);      // flaps let it hold its path at lower speed
                float wanted = airspeed < slowest ? math.min(pathHold, (airspeed - slowest) * 0.005f) : pathHold;
                float error = wanted - path;
                elevatorTrim = math.clamp(elevatorTrim + error * dt * 0.8f, -0.45f, 0.45f);
                elevator = elevatorTrim + math.clamp(error * 1.7f, -0.25f, 0.25f) - pitchRate * 1.3f;
            }
            elevator = math.clamp(elevator, -1f, 1f);

            float rollWanted;
            if (math.abs(input.roll) > 0.05f)
            {
                rollWanted = input.roll * math.radians(28f);
                bankHold = bank;
            }
            else
            {
                float target = math.abs(bankHold) < math.radians(4f) ? 0f : math.clamp(bankHold, -math.radians(33f), math.radians(33f));
                rollWanted = math.clamp((target - bank) * 1.2f, -math.radians(12f), math.radians(12f));
            }
            float aileron = flying ? math.clamp(rollWanted * 1.1f + (rollWanted - rollRate) * 0.7f, -1f, 1f) : input.roll;

            float rudder = input.yaw;
            if (flying)
            {
                float turn = 9.81f * math.tan(math.clamp(bank, -1f, 1f)) / math.max(airspeed, 60f);
                rudder = math.clamp(input.yaw + (turn - yawRate) * 1.4f, -1f, 1f);
            }

            controls.elevator = elevator;
            controls.aileron = aileron;
            controls.rudder = rudder;
            controls.steer = input.yaw * math.radians(35f) * math.saturate(1f - airspeed / 70f);
        }

        void UpdateSystems(float dt, PilotInput input)
        {
            throttle = math.saturate(throttle + input.throttle * dt * 0.5f);
            flaps = Approach(flaps, flapSetting / 3f, dt * 0.22f);
            UpdateGear(dt);

            for (int e = 0; e < 2; e++)
            {
                if (engineRunning[e])
                {
                    int intact = 0;
                    foreach (int b in frame.engineMounts[e]) if (beams[b].broken == 0) intact++;
                    EngineSpec spec = frame.engines[e];
                    float hurt = 0f;
                    for (int i = spec.start; i < spec.start + spec.count; i++) hurt += damage[i];
                    if (intact < frame.engineMounts[e].Count / 2 || hurt / spec.count > 0.15f) engineRunning[e] = false;
                }
                float target = engineRunning[e] ? throttle : 0f;
                spool[e] += (target - spool[e]) * math.saturate(dt * 0.9f);
            }
            controls.thrustL = engineRunning[0] ? 6000f + spool[0] * MaxThrust : 0f;
            controls.thrustR = engineRunning[1] ? 6000f + spool[1] * MaxThrust : 0f;
            controls.flaps = flaps;
            controls.brake = input.brake ? 1f : 0f;
            controls.gearDrag = 1f - gearUp;
            controls.forward = forward;
        }

        static float Approach(float value, float target, float step)
        {
            return value < target ? math.min(value + step, target) : math.max(value - step, target);
        }

        void UpdateGear(float dt)
        {
            gearUp = Approach(gearUp, gearDown ? 0f : 1f, dt / GearSeconds);
            for (int l = 0; l < frame.gear.Count; l++)
            {
                GearLeg leg = frame.gear[l];
                if (legAttached[l])
                {
                    int intact = 0;
                    foreach (int b in leg.beams) if (beams[b].broken == 0) intact++;
                    if (intact < leg.beams.Count / 2) legAttached[l] = false;
                }
                if (!legAttached[l]) continue;

                for (int i = 0; i < leg.beams.Count; i++)
                {
                    Beam beam = beams[leg.beams[i]];
                    float3 wheel = GearPoint(leg, frame.pos[leg.wheels[leg.beamWheel[i]]], math.smoothstep(0f, 1f, gearUp));
                    float length = math.distance(leg.anchors[i], wheel);
                    float bent = beam.rest - beam.rest0;
                    beam.rest0 = length;
                    beam.rest = length + bent;
                    beams[leg.beams[i]] = beam;
                }
                // retracted wheels sit inside the belly and must not touch the ground first
                foreach (int w in leg.wheels)
                {
                    NodeInfo node = info[w];
                    node.radius = math.lerp(frame.info[w].radius, 0.05f, math.saturate(gearUp * 1.6f - 0.4f));
                    node.wheel = gearUp > 0.6f ? 0 : frame.info[w].wheel;
                    info[w] = node;
                }
            }
        }

        void UpdateState(float dt)
        {
            float3 f = math.normalizesafe(RingCentre(ringFront, pos) - RingCentre(ringBack, pos), forward);
            float3 top = (float3)(pos[frame.rings[ringMid][3]] - pos[frame.rings[ringMid][9]]);
            float3 u = math.normalizesafe(top - f * math.dot(top, f), up);
            float3 r = math.cross(u, f);

            float newPitch = math.asin(math.clamp(f.y, -1f, 1f));
            float newBank = math.atan2(-r.y, u.y);
            float newHeading = math.atan2(f.x, f.z);
            float3 v = RingVelocity(ringMid);

            if (dt > 0f)
            {
                float blend = math.saturate(dt * 14f);
                pitchRate = math.lerp(pitchRate, Wrap(newPitch - pitch) / dt, blend);
                rollRate = math.lerp(rollRate, Wrap(newBank - bank) / dt, math.saturate(dt * 8f));
                yawRate = math.lerp(yawRate, Wrap(newHeading - heading) / dt, blend);
                float g = math.dot((v - velocity) / dt + new float3(0, 9.81f, 0), u) / 9.81f;
                gLoad = math.lerp(gLoad, g, math.saturate(dt * 6f));
            }
            forward = f;
            up = u;
            right = r;
            pitch = newPitch;
            bank = newBank;
            heading = newHeading;
            velocity = v;
            centre = RingCentre(ringMid, pos);
            airspeed = math.length(v);
            verticalSpeed = v.y;
            altitude = centre.y - GroundField.BaseHeight(centre.x, centre.z) - 4f;
        }

        static float Wrap(float a) => math.atan2(math.sin(a), math.cos(a));

        public void Dispose()
        {
            if (!pos.IsCreated) return;
            pos.Dispose();
            prev.Dispose();
            vel.Dispose();
            invMass.Dispose();
            damage.Dispose();
            info.Dispose();
            soil.Dispose();
            soilAt.Dispose();
            beams.Dispose();
            panels.Dispose();
            engines.Dispose();
            broken.Dispose();
            impacts.Dispose();
            slam.Dispose();
            burnt.Dispose();
            aflame.Dispose();
            DisposeCollision();
            DisposeRigid();
        }
    }
}
