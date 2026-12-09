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

    /// <summary>One flying (or crashing) plane: the soft body, its systems and a simple fly-by-wire.</summary>
    public partial class Aircraft : IDisposable
    {
        public const float SubstepTime = 0.00066f;
        public const float GearSeconds = 6f;

        /// <summary>Which plane the next Aircraft built will be.</summary>
        public static PlaneType NextType = PlaneType.Airliner;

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
        public readonly bool[] engineRunning;
        public readonly float[] spool;
        public readonly bool[] legAttached;
        public bool speedBrake;
        public float spoilers;                // 0 flush, 1 fully raised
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
            frame = Airframe.Build(NextType);
            int n = frame.pos.Count;
            legAttached = new bool[frame.gear.Count];
            for (int l = 0; l < legAttached.Length; l++) legAttached[l] = true;
            throttle = frame.startThrottle;
            if (frame.conventional && wheelsDown) elevatorTrim = frame.takeoffTrim;    // nose up
            engineRunning = new bool[frame.engines.Count];
            spool = new float[frame.engines.Count];
            for (int e = 0; e < spool.Length; e++)
            {
                engineRunning[e] = true;
                spool[e] = throttle;
            }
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
            dirt = new NativeArray<float>(n, Allocator.Persistent);
            push = new NativeArray<float3>(frame.helicopter ? n : 0, Allocator.Persistent);
            crush = new float[n];
            BuildCollision();
            BuildRam();
            BuildTrees();
            BuildDepartures();

            ringFront = Ring(frame.attitudeSpan);
            ringMid = Ring(0f);
            ringBack = Ring(-frame.attitudeSpan);

            gearDown = wheelsDown || frame.helicopter;        // skids are always down
            gearUp = gearDown ? 0f : 1f;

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
            if (frame.helicopter) InitHeli();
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
            return leg.hinge + math.mul(q, restPoint - leg.hinge) + leg.slide * up01;
        }

        public void Step(float dt, PilotInput input)
        {
            broken.Clear();
            impacts.Clear();
            scrapes.Clear();
            cracks.Clear();
            treeHits.Clear();
            if (dt <= 0f) return;
            for (int i = 0; i < slam.Length; i++) slam[i] = 0f;
            if (frame.helicopter) Hover(dt, input);
            else if (frame.conventional) HandFly(dt, input);
            else FlyByWire(dt, input);
            UpdateSystems(dt, input);
            CheckEngines(dt);
            Ram(dt);
            UpdateRigidity(dt);
            FindContacts(dt);
            GatherTrees(dt);
            float tail = HoldTail();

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
                beams = beams, panels = panels, engines = engines, push = push,
                broken = broken, impacts = impacts, slam = slam,
                contacts = contacts.AsArray(),
                rigidity = rigidity,
                tailHold = tail, tailRest = restPos, tailWeight = tailWeight,
                shapeRest = shapeRest, shapeWeight = shapeWeight,
                shapeTurn = shapeTurn, shapeOut = shapeOut,
                trunks = trunks, trunkTaken = trunkTaken, trunkHit = trunkHit, trunkNode = trunkNode,
                treePairs = treePairs.AsArray(), struck = struck
            }.Run();
            AfterTrees(dt);
            if (frame.helicopter) RotorStrikes(dt);

            FlyOff(dt);
            BurstFans();
            SoftLandings();
            Shock();
            Shatter(dt);
            ApplyBlasts();
            WindStress(dt);
            Crumple();
            Tear(dt);
            Scar(dt);
            brokenCount += broken.Length;
            if (broken.Length > 0) Split();
            Settle(dt);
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
                if (joint.torn || joint.armoured || joint.feel.Count == 0) continue;
                // only a hit on the piece this joint is still part of can break it: something that fell
                // off earlier hitting the ground is none of its business
                int piece = Home(joint);
                if (piece < 0) continue;
                // wings and fuselage are levered apart by the ground but cut through by trees (TreeCuts)
                bool levered = joint.name.Contains("wing") || joint.name.StartsWith("fuselage") || joint.name == "centre section";
                // count how many nodes met the ground hard enough, so one stray node cannot break anything
                int over = 0, far = 0;
                for (int k = 0; k < joint.feel.Count; k++)
                {
                    int node = joint.feel[k];
                    if (frame.part[node] != Part.Gear && component[node] != piece) continue;
                    float hit = (levered ? slam[node] : math.max(slam[node], struck[node])) * joint.reach[k];
                    // off pavement a wheel that is down digs in, so its leg gives way sooner
                    if (info[node].wheel != 0 && soil[node].w <= 0.5f) hit /= SoftTear;
                    if (hit > joint.limit) over++;
                    if (hit > joint.limit * 1.4f) far++;
                }
                if (over < joint.needed) continue;
                joint.torn = true;
                joint.rate = far >= joint.needed ? 60f : 18f;
                if (joint.takes != null) joint.takes.torn = true;
            }
        }

        /// <summary>The piece a joint is holding together: the one most of its surviving beams are on, or -1.</summary>
        int Home(Joint joint)
        {
            int home = -1, lead = 0;
            foreach (int b in joint.beams)
            {
                if (beams[b].broken != 0) continue;
                int on = component[beams[b].a];
                if (lead == 0) home = on;
                lead += on == home ? 1 : -1;
            }
            return home;
        }

        /// <summary>
        /// A violent hit does more than part the joints: the structure round it buckles, goes soft and
        /// rips. The harder the hit, the more of it is wrecked. Gentle arrivals never get here.
        /// </summary>
        void Crumple()
        {
            int hardest = 0;
            for (int i = 1; i < crush.Length; i++)
                if (slam[i] > slam[hardest] && frame.part[i] != Part.Gear) hardest = i;
            tailShaken |= slam[hardest] > TailShock;
            // a really violent hit sends a shock through the airframe, weaker the farther it has to travel
            float shock = math.saturate((slam[hardest] - 45f) / 90f);

            bool worse = false;
            for (int i = 0; i < crush.Length; i++)
            {
                float level = math.saturate((math.max(slam[i], struck[i]) - 14f) / 36f);
                if (shock > 0f && component[i] == component[hardest])
                    level = math.max(level, shock * math.saturate(1.2f - (float)math.distance(pos[i], pos[hardest]) / 34f));
                if (frame.reinforced[i])
                {
                    level *= 0.35f;
                    damage[i] = math.min(damage[i], TailDamage);
                }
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
                if (beam.broken != 0 || beam.tough != 0 || kind == BeamKind.Strut || kind == BeamKind.Axle) continue;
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
            foreach (Joint joint in frame.joints)
            {
                // a cut through the structure only answers for its own piece: the same cut can run on
                // into something that has already fallen off, and what happens to that is not our problem
                int home = joint.a0 != null ? Home(joint) : -1;
                int total = 0, gone = 0, peeled = 0;
                foreach (int b in joint.beams)
                {
                    if (home >= 0 && component[beams[b].a] != home && component[beams[b].b] != home) continue;
                    total++;
                    if (beams[b].broken != 0) gone++;
                    if (beams[b].broken == 2) peeled++;
                }
                if (gone == total) continue;
                if (!joint.torn)
                {
                    if (joint.armoured) continue;
                    joint.torn = gone - peeled > total * joint.brokenLimit
                                 || (joint.a0 != null && Bend(joint) > joint.bendLimit);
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
                        if (beam.broken != 0 || (home >= 0 && component[beam.a] != home)) continue;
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

        /// <summary>
        /// How far a joint has bent from how it was built, judged only by what is still joined to it:
        /// something that has fallen off and is tumbling away is not this joint bending.
        /// </summary>
        float Bend(Joint joint)
        {
            int piece = Home(joint);
            if (piece < 0
                || !Middle(joint.a0, piece, out float3 a0, out float3 restA0)
                || !Middle(joint.a1, piece, out float3 a1, out float3 restA1)
                || !Middle(joint.b0, piece, out float3 b0, out float3 restB0)
                || !Middle(joint.b1, piece, out float3 b1, out float3 restB1)) return 0f;
            return math.abs(Between(a1 - a0, b1 - b0) - Between(restA1 - restA0, restB1 - restB0));
        }

        static float Between(float3 a, float3 b) =>
            math.acos(math.clamp(math.dot(math.normalizesafe(a), math.normalizesafe(b)), -1f, 1f));

        /// <summary>Centre of those of the nodes still on this piece, now and as built. At least half must be.</summary>
        bool Middle(int[] nodes, int piece, out float3 now, out float3 rest)
        {
            now = 0;
            rest = 0;
            int count = 0;
            foreach (int i in nodes)
            {
                if (component[i] != piece) continue;
                now += (float3)(pos[i] - pos[frame.noseTip]);
                rest += frame.pos[i];
                count++;
            }
            if (count == 0 || count * 2 < nodes.Length) return false;
            now /= count;
            rest /= count;
            return true;
        }

        void FlyByWire(float dt, PilotInput input)
        {
            if (hydraulicsLost)
            {
                controls.steer = 0f;     // every surface stays where it was
                return;
            }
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

        // ------------------------------------------------------------ DC-10 controls (see DC10_FLIGHT_NOTES.md)
        public bool hydraulicsLost;
        public float4 slatOut;                 // left inboard, left outboard, right inboard, right outboard
        float wheelTurn, columnPull, rollTrim, slowPath, aloft, settling, heldPath;
        bool handFlown;

        /// <summary>
        /// Not fly-by-wire: the stick moves the surfaces on top of a stabiliser trim, so left alone it holds
        /// a speed rather than a flight path.
        /// </summary>
        void HandFly(float dt, PilotInput input)
        {
            aloft += dt;
            // a torn-out tail engine takes all three hydraulic systems with it, as over Sioux City
            if (!hydraulicsLost && frame.hydraulicEngine >= 0 && EngineGone(frame.hydraulicEngine) && altitude > 12f)
            {
                hydraulicsLost = true;
                // stuck at the trim it had, plus what the lighter tail now needs to keep much the same speed
                controls.elevator = elevatorTrim + 0.1f;
                frozenAileron = 0.05f;       // and it keeps trying to turn right
            }
            if (hydraulicsLost)
            {
                // every surface stays put
                controls.aileron = frozenAileron;
                controls.rudder = 0f;
                controls.rollSpoiler = 0f;
                controls.steer = 0f;
                return;
            }

            bool flying = airspeed > 55f && altitude > 3f;
            float path = math.asin(math.clamp(verticalSpeed / math.max(airspeed, 1f), -1f, 1f));
            slowPath = flying ? slowPath + (path - slowPath) * math.saturate(dt / 14f) : path;
            if (math.abs(input.pitch) > 0.05f) handFlown = true;

            // moving flaps heave the nose about, so it is trimmed out while they travel, as a pilot would
            if (math.abs(flaps - flapSetting / 3f) > 0.004f)
            {
                if (settling <= 0f) heldPath = math.clamp(path, -0.08f, 0.1f);
                settling = 6f;
            }
            else settling -= dt;
            if (math.abs(input.pitch) > 0.05f) settling = 0f;

            // keys are all or nothing; the column takes a moment to travel
            columnPull = Approach(columnPull, input.pitch, dt * 1.8f);

            float elevator;
            if (flying && (settling > 0f || (!handFlown && aloft < 14f)))
            {
                // trims itself for level flight until someone takes the stick
                float off = path - (settling > 0f ? heldPath : 0f);
                elevatorTrim = math.clamp(elevatorTrim - off * dt * 0.8f, -0.6f, 0.8f);
                elevator = elevatorTrim - math.clamp(off * 1.7f, -0.25f, 0.25f) - pitchRate * 1.3f;
                slowPath = path;
            }
            else
            {
                // a keyboard has no trim wheel, so the stabiliser follows a held stick
                // the whole tailplane trims, so there is far more nose-up in hand than nose-down
                if (flying) elevatorTrim = math.clamp(elevatorTrim + input.pitch * dt * 0.035f, -0.6f, 0.8f);
                elevator = elevatorTrim + columnPull * (flying ? 0.42f : 0.3f) - pitchRate * 0.9f;
                // calm the slow rocking, as a pilot does without thinking
                if (flying) elevator -= math.clamp((path - slowPath) * 0.7f, -0.12f, 0.12f);
            }
            controls.elevator = math.clamp(elevator, -1.1f, 1.5f);

            wheelTurn = Approach(wheelTurn, input.roll, dt * 2.5f);
            float steady = 0f;
            if (flying && math.abs(input.roll) < 0.05f)
            {
                // keep the bank it was left in, settling the last few degrees level, as trimmed ailerons would
                float wanted = math.abs(bank) < math.radians(5f) ? -bank * 0.4f : 0f;
                rollTrim = math.clamp(rollTrim + (wanted - rollRate) * dt * 0.5f, -0.15f, 0.15f);
                steady = rollTrim + (wanted - rollRate) * 0.6f;
            }
            controls.aileron = math.clamp(wheelTurn + steady, -1f, 1f);
            controls.rollSpoiler = math.sign(wheelTurn) * math.saturate(math.abs(wheelTurn) - 0.2f) * 0.8f;

            float rudder = input.yaw;
            if (flying)
            {
                float turn = 9.81f * math.tan(math.clamp(bank, -1f, 1f)) / math.max(airspeed, 60f);
                rudder = math.clamp(input.yaw + (turn - yawRate) * 1.4f, -1f, 1f);
            }
            controls.rudder = rudder;
            controls.steer = input.yaw * math.radians(35f) * math.saturate(1f - airspeed / 70f);
        }

        /// <summary>
        /// Slats come out with the first flap notch. Only hydraulic fluid holds them there, so a torn-off
        /// wing engine lets the airflow push that wing's outboard slats back in (American 191).
        /// </summary>
        void Slats(float dt)
        {
            controls.transonic = 1f;
            controls.slatted = frame.slats ? 1f : 0f;
            if (!frame.slats)
            {
                slatOut = 0f;
                controls.slats = slatOut;
                controls.outerAileron = 1f;
                return;
            }
            // out with the first notch, and they stay out until the flaps behind them are up again
            float4 want = flapSetting > 0 || flaps > 0.02f ? 1f : 0f;
            if (hydraulicsLost) want = slatOut;
            if (EngineGone(0)) want.y = 0f;
            if (EngineGone(1)) want.w = 0f;
            for (int i = 0; i < 4; i++)
                if (slatStuck[i] >= 0f) want[i] = slatStuck[i];
            if (aloft <= dt) slatOut = want;         // spawned already configured
            for (int i = 0; i < 4; i++)
                slatOut[i] = Approach(slatOut[i], want[i], dt * (want[i] < slatOut[i] ? 0.8f : 0.35f));
            controls.slats = slatOut;
            controls.outerAileron = math.saturate(math.max(slatOut.x, slatOut.z) * 3f);
        }

        /// <summary>The stick shaker: close to the angle at which the first part of the wing lets go.</summary>
        public bool Stalling
        {
            get
            {
                if (!frame.conventional || airspeed < 40f || altitude < 5f) return false;
                float angle = math.atan2(-math.dot(velocity, up), math.dot(velocity, forward));
                float limit = frame.slats ? 0.31f - 0.12f * math.saturate(flaps * 3f) + 0.22f * math.cmin(slatOut) : 0.28f;
                float margin = frame.slats ? 0.07f : 0.035f;    // no slats: take-off rotation runs closer to the stall angle
                if (frame.stallAt > 0f)
                {
                    limit = frame.stallAt;
                    margin = 0.008f;    // warns just as the nose goes too high
                }
                if (frame.slats && flaps > 0.05f && math.cmin(slatOut) < 0.5f)
                {
                    limit -= 0.03f;
                    margin = 0.022f;    // it stalls at a low angle: the full margin would warn long before it matters
                }
                return angle > limit - 0.052f - margin;
            }
        }

        void UpdateSystems(float dt, PilotInput input)
        {
            if (!frame.helicopter) throttle = math.saturate(throttle + input.throttle * dt * 0.5f);   // Hover sets its own
            if (!hydraulicsLost) flaps = Approach(flaps, flapSetting / 3f, dt * frame.flapRate);
            else if (gearUp < 0.999f) gearDown = true;      // it can only fall out under its own weight
            UpdateGear(dt);
            Smoulder(dt);

            float4 thrust = 0f;
            for (int e = 0; e < engineRunning.Length; e++)
            {
                if (engineRunning[e])
                {
                    int intact = 0;
                    foreach (int b in frame.engineMounts[e]) if (beams[b].broken == 0) intact++;
                    EngineSpec spec = frame.engines[e];
                    float hurt = 0f;
                    for (int i = spec.start; i < spec.start + spec.count; i++) hurt += damage[i];
                    if (intact < frame.engineMounts[e].Count / 2 || hurt / spec.count > 0.15f) engineRunning[e] = false;
                    if (frame.fuelLine != null && frame.fuelLine.torn) engineRunning[e] = false;   // cut off from the wing tanks
                    int inlet = frame.engines[e].front;
                    if (frame.reinforced[inlet] && component[inlet] != component[frame.rings[ringMid][0]]) engineRunning[e] = false;
                    // something struck a spinning engine in flight: sometimes it throws a blade
                    if (!engineRunning[e] && hurt / spec.count > 0.15f && intact == frame.engineMounts[e].Count
                        && altitude > 15f && airspeed > 50f && spool[e] > 0.35f && chance.NextFloat() < 0.35f) ThrowBlade(e);
                }
                float target = engineRunning[e] ? throttle : 0f;
                // with nothing else to steer with, the rudder keys split the wing engines' power
                if (hydraulicsLost && engineRunning[e] && frame.EngineSide(e) != 0)
                    target = math.saturate(target - frame.EngineSide(e) * 0.4f * input.yaw);
                spool[e] += (target - spool[e]) * math.saturate(dt * frame.spoolRate);
                if (engineRunning[e]) thrust[e] = frame.idleThrust + spool[e] * frame.maxThrust;
            }
            bool rollingOut = frame.conventional && altitude < 1.5f && airspeed > 30f && throttle < 0.08f;
            if (frame.conventional)
            {
                float slow = 1.2f - math.min(airspeed / 340f, 1.2f);
                thrust *= frame.lapseFloor + frame.lapseRise * slow * slow * slow;
                controls.stallAt = frame.stallAt;
                if (frame.intakeLimit > 0f && airspeed > 15f)
                {
                    float angle = math.atan2(-math.dot(velocity, up), math.dot(velocity, forward));
                    thrust *= 1f - 0.4f * math.saturate((angle - frame.intakeLimit) / 0.06f);
                }
                if (rollingOut && input.brake && frame.reverseThrust > 0f)
                    for (int e = 0; e < engineRunning.Length; e++)
                        if (engineRunning[e]) thrust[e] = -frame.reverseThrust * frame.maxThrust;
                Slats(dt);
            }
            EngineTroubles(dt, ref thrust);
            spoilers = Approach(spoilers, !hydraulicsLost && (speedBrake || rollingOut) ? 1f : 0f, dt * 1.6f);
            controls.spoiler = spoilers;
            controls.thrust = thrust;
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

                float up = LegPosition(l);
                float shape = LegShape(l, dt);
                for (int i = 0; i < leg.beams.Count; i++)
                {
                    Beam beam = beams[leg.beams[i]];
                    float3 wheel = GearPoint(leg, frame.pos[leg.wheels[leg.beamWheel[i]]], frame.LegUp(shape));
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
                    node.radius = math.lerp(frame.info[w].radius, 0.05f, math.saturate(up * 1.6f - 0.4f));
                    // a folded leg's wheels lie on their sides and skid
                    node.wheel = up > 0.6f || (GearBuckled(l) && buckle[l] > 0.35f) ? 0 : frame.info[w].wheel;
                    // tucked away it must not drag
                    node.drag = up > 0.6f ? 0f : frame.info[w].drag;
                    info[w] = node;
                }
            }
        }

        void UpdateState(float dt)
        {
            float3 f = math.normalizesafe(RingCentre(ringFront, pos) - RingCentre(ringBack, pos), forward);
            float3 top = (float3)(pos[frame.rings[ringMid][frame.around / 4]] - pos[frame.rings[ringMid][frame.around * 3 / 4]]);
            float3 u = math.normalizesafe(top - f * math.dot(top, f), up);
            if (levelTilt != 0f)
            {
                float3 level = f * math.cos(levelTilt) + u * math.sin(levelTilt);
                u = u * math.cos(levelTilt) - f * math.sin(levelTilt);
                f = level;
            }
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
            altitude = centre.y - GroundField.BaseHeight(centre.x, centre.z) - frame.centreHeight;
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
            dirt.Dispose();
            push.Dispose();
            DisposeCollision();
            DisposeRigid();
            DisposeTrees();
        }
    }
}
