using System.Text;
using Unity.Mathematics;

namespace PlaneCrash.EditorTools
{
    /// <summary>Checks the DC-10 against the numbers in DC10_FLIGHT_NOTES.md.</summary>
    public static class Dc10Tests
    {
        const float Frame = 1f / 60f;
        public static PlaneType Type = PlaneType.Dc10;   // the other conventional jets can borrow these
        public static float Rotate = 140f, TouchDown = 74f;   // knots indicated, and metres a second
        public static float LiftPitch = 11f, ClimbPitch = 13f; // degrees the take-off holds on and off the ground
        static PlaneType scaled = (PlaneType)(-1);
        static float scale;
        static float Ias                                     // game metres per second to indicated knots
        {
            get
            {
                if (scaled != Type) { scaled = Type; scale = Airframe.Build(Type).iasScale * 1.944f; }
                return scale;
            }
        }

        static Aircraft Make(GroundField ground, float3 at, float speed, float pitch, bool wheels = false)
        {
            Aircraft.NextType = Type;
            var a = new Aircraft(ground, at, speed, pitch, wheels);
            Aircraft.NextType = PlaneType.Airliner;
            return a;
        }

        static string Line(float t, Aircraft a) =>
            $"  t={t,5:0.0} alt={a.altitude,7:0.0} ias={a.airspeed * Ias,4:0} vs={a.verticalSpeed,6:0.0} pitch={math.degrees(a.pitch),5:0.0} bank={math.degrees(a.bank),6:0.0} hdg={math.degrees(a.heading),6:0.0} thr={a.throttle:0.00} broken={a.brokenCount}{(a.Stalling ? " STALL" : "")}\n";

        static void Run(Aircraft a, float seconds, PilotInput input, StringBuilder log, float every, ref float clock)
        {
            float next = clock + every, end = clock + seconds;
            while (clock < end - 1e-4f)
            {
                a.Step(Frame, input);
                clock += Frame;
                if (clock >= next - 1e-4f)
                {
                    log.Append(Line(clock, a));
                    next += every;
                }
            }
        }

        /// <summary>Weight on the nose wheels, and any node that starts out cut off from the body.</summary>
        public static string Static()
        {
            var ground = GroundField.Create();
            var log = new StringBuilder("STANDING ON THE RUNWAY\n");
            using (var a = Make(ground, new float3(0, GroundField.BaseHeight(0, 0) + 0.02f, 0), 0f, 0f, true))
            {
                a.throttle = 0f;
                float total = 0, cg = 0;
                for (int i = 0; i < a.pos.Length; i++)
                {
                    total += a.frame.mass[i];
                    cg += a.frame.mass[i] * a.frame.pos[i].z;
                }
                cg /= total;
                float rear = 0, count = 0, nose = 0;
                foreach (var leg in a.frame.gear)
                    foreach (int w in leg.wheels)
                        if (leg.name == "Gear_Nose") nose = a.frame.pos[w].z;
                        else
                        {
                            rear += a.frame.pos[w].z;
                            count++;
                        }
                rear /= count;
                float area = 0, drag = 0;
                foreach (var p in a.frame.panels) area += p.area;
                for (int i = 0; i < a.pos.Length; i++)
                    if (a.info[i].wheel == 0) drag += a.info[i].drag;
                log.Append($"  mass={total:0} cg z={cg:0.00}  nose share={(cg - rear) / (nose - rear):0.0%}  panel area={area:0}  clean node drag={drag:0.00}\n");
                float t = 0;
                Run(a, 6, new PilotInput { brake = true }, log, 2, ref t);
            }
            ground.Dispose();
            return log.ToString();
        }

        /// <summary>Hands off, then a tug on the stick, then hands off again: does it keep its speed?</summary>
        public static string Cruise()
        {
            var ground = GroundField.Create();
            var log = new StringBuilder("CRUISE: 30 s hands off, 3 s pull, 90 s hands off\n");
            using (var a = Make(ground, new float3(0, 900, -20000), 130f, 2.6f))
            {
                float t = 0;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Run(a, 30, new PilotInput(), log, 5, ref t);
                log.Append($"  physics ms per frame: {watch.Elapsed.TotalMilliseconds / 1800:0.00}\n");
                Run(a, 3, new PilotInput { pitch = 1 }, log, 1, ref t);
                Run(a, 90, new PilotInput(), log, 10, ref t);
                log.Append("  roll right 4 s, then hands off\n");
                Run(a, 4, new PilotInput { roll = 1 }, log, 1, ref t);
                Run(a, 8, new PilotInput(), log, 4, ref t);
            }
            ground.Dispose();
            return log.ToString();
        }

        /// <summary>Idle glide: distance flown for each metre dropped.</summary>
        public static string Glide(bool landing)
        {
            var ground = GroundField.Create();
            var log = new StringBuilder(landing ? "IDLE GLIDE, gear down, flaps 50\n" : "IDLE GLIDE, clean\n");
            using (var a = Make(ground, new float3(0, 3000, -20000), landing ? 74f : 130f, landing ? 2f : 2.6f, landing))
            {
                if (landing)
                {
                    a.flapSetting = 3;
                    a.flaps = 1f;
                    a.throttle = 0.35f;
                }
                float t = 0;
                Run(a, 14, new PilotInput(), log, 7, ref t);
                a.throttle = 0f;
                Run(a, 40, new PilotInput(), log, 10, ref t);
                float3 from = a.centre;
                Run(a, 40, new PilotInput(), log, 20, ref t);
                float along = math.distance(from.xz, a.centre.xz), down = from.y - a.centre.y;
                log.Append($"  lift/drag = {along / math.max(down, 1f):0.0}\n");
            }
            ground.Dispose();
            return log.ToString();
        }

        /// <summary>Holds height with the stick while the speed bleeds away, until it cannot.</summary>
        public static string Stall(int notch)
        {
            var ground = GroundField.Create();
            var log = new StringBuilder($"1 g STALL, flap notch {notch}\n");
            using (var a = Make(ground, new float3(0, 2500, -20000), notch == 0 ? 120f : 95f, 3f))
            {
                a.flapSetting = notch;
                a.flaps = notch / 3f;
                float t = 0, slowest = 999f, mass = 0;
                foreach (float m in a.frame.mass) mass += m;
                Run(a, 14, new PilotInput(), log, 7, ref t);
                a.throttle = 0.18f;
                float last = a.airspeed, accel = 0f, held = 0f;
                for (int f = 0; f < 60 * 240; f++)
                {
                    // lose about one knot a second, as a stall test does, and hold the height with the stick
                    accel += ((a.airspeed - last) / Frame - accel) * 0.02f;
                    last = a.airspeed;
                    a.throttle = math.clamp(a.throttle + (-0.4f - accel) * Frame * 0.1f, 0f, 1f);
                    held = math.clamp(held - a.verticalSpeed * Frame * 0.12f, -0.3f, 0.8f);
                    float want = math.clamp(held - a.verticalSpeed * 0.2f, -0.6f, 1f);
                    a.Step(Frame, new PilotInput { pitch = want });
                    if (f % 480 == 0)
                        log.Append($"    ias={a.airspeed * Ias:0} vs={a.verticalSpeed:0.0} pitch={math.degrees(a.pitch):0.0} aoa={math.degrees(math.atan2(-math.dot(a.velocity, a.up), math.dot(a.velocity, a.forward))):0.0} stick={want:0.00} elevator={a.controls.elevator:0.00} slats={a.controls.slats.x:0.0} flaps={a.controls.flaps:0.00}\n");
                    if (a.verticalSpeed < -9f) break;
                    if (a.verticalSpeed > -3f) slowest = math.min(slowest, a.airspeed);
                }
                log.Append($"  slowest speed it could hold height = {slowest * Ias:0} kt IAS  (CL {mass * 9.81f / (0.55f * slowest * slowest * 367.7f):0.00})\n");
            }
            ground.Dispose();
            return log.ToString();
        }

        /// <summary>From a standstill: roll, rotate at VR, climb away.</summary>
        public static string Takeoff(bool keyboard)
        {
            var ground = GroundField.Create();
            var log = new StringBuilder("TAKEOFF, flaps 10, full power, rotate at " + Rotate + " kt\n");
            using (var a = Make(ground, new float3(0, GroundField.BaseHeight(0, -1400) + 0.02f, -1400), 0f, 0f, true))
            {
                a.flapSetting = 1;
                a.flaps = 1f / 3f;
                a.throttle = 1f;
                float t = 0, rotated = -1, off = -1, offZ = 0, offSpeed = 0, offPitch = 0, rate = 0;
                for (int f = 0; f < 60 * 75; f++)
                {
                    float ias = a.airspeed * Ias;
                    float stick = 0f;
                    // after 25 s of climbing the keys are let go, to see that it does not run away into a stall
                    if (ias > Rotate && (off < 0 || t < off + 25f))
                    {
                        if (rotated < 0) rotated = t;
                        float target = a.altitude > 5f ? ClimbPitch : LiftPitch;
                        stick = math.clamp((target - math.degrees(a.pitch)) * 0.2f - math.degrees(a.pitchRate) * 0.15f, -0.6f, 0.8f);
                        // a keyboard player: all or nothing, tapping to hold the attitude
                        if (keyboard) stick = math.degrees(a.pitch) + math.degrees(a.pitchRate) < target ? 1f : 0f;
                    }
                    a.Step(Frame, new PilotInput { pitch = stick });
                    t += Frame;
                    if (rotated >= 0 && off < 0) rate = math.max(rate, math.degrees(a.pitchRate));
                    if (off < 0 && a.altitude > 2f)
                    {
                        off = t;
                        offZ = a.centre.z + 1400f;
                        offSpeed = ias;
                        offPitch = math.degrees(a.pitch);
                    }
                    if (f % 300 == 0) log.Append(Line(t, a));
                    if (off > 0 && t > off + 85f) break;
                }
                log.Append($"  rotate at t={rotated:0.0}  liftoff t={off:0.0} after {offZ:0} m, {offSpeed:0} kt, pitch {offPitch:0.0}, peak rotation {rate:0.0} deg/s\n");
                log.Append(Line(t, a));
                log.Append($"  broken={a.brokenCount}\n");
            }
            ground.Dispose();
            return log.ToString();
        }

        /// <summary>Touches down on the runway at a chosen sink rate, then brakes.</summary>
        public static string Landing(float sink)
        {
            var ground = GroundField.Create();
            var log = new StringBuilder($"LANDING at {sink} m/s sink\n");
            using (var a = Make(ground, new float3(0, GroundField.BaseHeight(0, -1200) + 1.5f, -1200), TouchDown, 4f, true))
            {
                a.flapSetting = 3;
                a.flaps = 1f;
                for (int i = 0; i < a.vel.Length; i++) a.vel[i] = new float3(0, -sink, TouchDown);
                a.throttle = 0f;
                float t = 0;
                Run(a, 4, new PilotInput { brake = true }, log, 1, ref t);
                Run(a, 22, new PilotInput { brake = true }, log, 11, ref t);
                int legs = 0;
                foreach (bool on in a.legAttached)
                    if (on) legs++;
                log.Append($"  rolled {a.centre.z + 1200f:0} m, legs {legs}/{a.legAttached.Length}, broken {a.brokenCount}, torn:");
                foreach (var j in a.frame.joints)
                    if (j.torn) log.Append($" {j.name};");
                log.Append('\n');
            }
            ground.Dispose();
            return log.ToString();
        }

        /// <summary>
        /// American 191: the left engine tears off just after liftoff. Flown at the normal engine-out speed it
        /// should roll left whatever the pilot does; with speed to spare it should stay the right way up.
        /// </summary>
        public static string Chicago(float holdKnots)
        {
            var ground = GroundField.Create();
            var log = new StringBuilder($"LEFT ENGINE LOSS after takeoff, nose held for {holdKnots} kt\n");
            using (var a = Make(ground, new float3(0, GroundField.BaseHeight(0, -20000) + 400f, -20000), 88f, 10f))
            {
                a.flapSetting = 1;
                a.flaps = 1f / 3f;
                a.throttle = 1f;
                float t = 0;
                Run(a, 2, new PilotInput(), log, 2, ref t);
                a.TearEngine(0);
                float next = t + 3f;
                float over = 0f;
                for (int f = 0; f < 60 * 40; f++)
                {
                    // fly the speed with the nose, and hold the wings level as hard as needed
                    over = math.clamp(over + (a.airspeed * Ias - holdKnots) * Frame * 0.2f, -6f, 8f);
                    float pitchWanted = math.clamp(8f + over + (a.airspeed * Ias - holdKnots) * 0.6f, -5f, 20f);
                    float stick = math.clamp((pitchWanted - math.degrees(a.pitch)) * 0.15f - math.degrees(a.pitchRate) * 0.1f, -1f, 1f);
                    float roll = math.clamp(-math.degrees(a.bank) * 0.12f - math.degrees(a.rollRate) * 0.1f, -1f, 1f);
                    float rudder = math.clamp(-math.degrees(a.heading) * 0.2f, -1f, 1f);
                    a.Step(Frame, new PilotInput { pitch = stick, roll = roll, yaw = rudder });
                    t += Frame;
                    if (t >= next)
                    {
                        log.Append(Line(t, a));
                        next += 3f;
                    }
                    if (a.altitude < 8f || math.abs(a.bank) > 1.9f) break;
                }
                log.Append(Line(t, a));
                log.Append($"  slats={a.slatOut} {(math.abs(a.bank) > 1f ? "ROLLED OVER" : "stayed upright")}\n");
            }
            ground.Dispose();
            return log.ToString();
        }

        /// <summary>United 232: the tail engine goes and every control freezes. Steer with the wing engines.</summary>
        public static string SiouxCity()
        {
            var ground = GroundField.Create();
            var log = new StringBuilder("TAIL ENGINE LOSS: stick does nothing, rudder keys split the throttles\n");
            using (var a = Make(ground, new float3(0, 3000, -20000), 140f, 2.4f))
            {
                float t = 0;
                a.throttle = 0.4f;
                Run(a, 10, new PilotInput(), log, 5, ref t);
                a.TearEngine(2);
                Run(a, 5, new PilotInput(), log, 5, ref t);
                log.Append($"  hydraulicsLost={a.hydraulicsLost}\n  full stick left and back for 6 s\n");
                Run(a, 6, new PilotInput { roll = -1, pitch = 1 }, log, 3, ref t);
                log.Append("  left alone\n");
                Run(a, 40, new PilotInput(), log, 5, ref t);
                log.Append("  'Q' held 10 s (left engine back, right up)\n");
                Run(a, 10, new PilotInput { yaw = -1 }, log, 2.5f, ref t);
            }
            ground.Dispose();
            return log.ToString();
        }

        /// <summary>Gear and flaps lowered in level flight, power set once, then hands off.</summary>
        public static string Approach(float power)
        {
            var ground = GroundField.Create();
            var log = new StringBuilder($"APPROACH: flaps 50 and gear at 165 kt, throttle {power}, hands off\n");
            using (var a = Make(ground, new float3(0, 900, -20000), 90f, 3f))
            {
                float t = 0;
                Run(a, 16, new PilotInput(), log, 8, ref t);
                a.flapSetting = 3;
                a.gearDown = true;
                a.throttle = power;
                Run(a, 70, new PilotInput(), log, 5, ref t);
            }
            ground.Dispose();
            return log.ToString();
        }

        /// <summary>A whole approach and flare flown the way a keyboard player would: every key on or off.</summary>
        public static string KeyboardLanding(float knots)
        {
            var ground = GroundField.Create();
            var log = new StringBuilder($"KEYBOARD LANDING, aiming for {knots} kt down a 3 degree path\n");
            const float Aim = -900f, Start = -3800f, Slope = 0.0524f;
            float height = GroundField.BaseHeight(0, Aim) + (Aim - Start) * Slope;
            using (var a = Make(ground, new float3(0, height, Start), knots / Ias, 4f, true))
            {
                a.flapSetting = 3;
                a.flaps = 1f;
                a.throttle = 0.4f;
                for (int i = 0; i < a.vel.Length; i++) a.vel[i] = new float3(0, -knots / Ias * Slope, knots / Ias);
                float t = 0, touched = -1, sink = 0, speed = 0, pitch = 0, at = 0, next = 0, nose = 3f;
                for (int f = 0; f < 60 * 80; f++)
                {
                    float stick = 0f, ias = a.airspeed * Ias;
                    bool brake = false;
                    if (touched < 0)
                    {
                        float target = math.max((Aim - a.centre.z) * Slope, 0f);
                        float wanted = -a.airspeed * Slope + math.clamp((target - a.altitude) * 0.12f, -2f, 2f);
                        if (a.altitude < 12f) wanted = -0.8f - a.altitude * 0.15f;      // flare
                        // a player watches the nose: pick an attitude for the sink wanted, then tap towards it
                        nose = math.clamp(nose + (wanted - a.verticalSpeed) * Frame * 0.5f, -3f, 8f);
                        float aim = math.clamp(nose + (wanted - a.verticalSpeed) * 0.7f, -4f, 10f);
                        float soon = math.degrees(a.pitch) + math.degrees(a.pitchRate) * 0.9f;
                        if (soon < aim - 0.8f) stick = 1f;
                        else if (soon > aim + 0.8f) stick = -1f;
                        a.throttle = math.clamp(a.throttle + (knots - ias) * Frame * 0.004f, 0f, 1f);
                        if (a.altitude < 6f) a.throttle = 0f;
                    }
                    else
                    {
                        a.throttle = 0f;
                        brake = true;
                    }
                    float before = a.verticalSpeed;
                    a.Step(Frame, new PilotInput { pitch = stick, brake = brake });
                    t += Frame;
                    if (touched < 0 && a.altitude < 0.3f)
                    {
                        touched = t;
                        sink = -before;
                        speed = ias;
                        pitch = math.degrees(a.pitch);
                        at = a.centre.z;
                    }
                    if (t >= next)
                    {
                        log.Append(Line(t, a));
                        next += 4f;
                    }
                    if (touched >= 0 && t > touched + 15f) break;
                }
                int legs = 0;
                foreach (bool on in a.legAttached)
                    if (on) legs++;
                log.Append($"  touchdown t={touched:0.0} z={at:0} sink={sink:0.0} m/s at {speed:0} kt pitch {pitch:0.0}, legs {legs}/{a.legAttached.Length}, broken {a.brokenCount}\n");
            }
            ground.Dispose();
            return log.ToString();
        }

        /// <summary>Flaps raised in level flight: the slats must wait for them, and nothing should stall.</summary>
        public static string FlapsUp(int from)
        {
            var ground = GroundField.Create();
            var log = new StringBuilder($"FLAPS UP from notch {from} at 180 kt" + '\n');
            using (var a = Make(ground, new float3(0, 2500, -20000), 98f, 3f))
            {
                a.flapSetting = from;
                a.flaps = from / 3f;
                a.throttle = 0.4f;
                float t = 0;
                Run(a, 16, new PilotInput(), log, 8, ref t);
                a.flapSetting = 0;
                a.throttle = 0.5f;
                float worst = 0, warned = 0, low = 999;
                for (int f = 0; f < 60 * 30; f++)
                {
                    a.Step(Frame, new PilotInput());
                    worst = math.min(worst, a.verticalSpeed);
                    low = math.min(low, a.airspeed * Ias);
                    if (a.Stalling) warned += Frame;
                    if (f % 180 == 0) log.Append(Line(t + f * Frame, a).TrimEnd() + $" slats={a.slatOut.x:0.0} flaps={a.flaps:0.00}" + '\n');
                }
                log.Append($"  fastest sink {-worst:0.0} m/s, slowest {low:0} kt, stall warning for {warned:0.0} s" + '\n');
            }
            ground.Dispose();
            return log.ToString();
        }

        /// <summary>Gear up and down again in flight.</summary>
        public static string GearCycle()
        {
            var ground = GroundField.Create();
            var log = new StringBuilder("GEAR CYCLE\n");
            using (var a = Make(ground, new float3(0, 900, -20000), 110f, 3f))
            {
                float t = 0;
                a.gearDown = true;
                Run(a, 8, new PilotInput(), log, 8, ref t);
                foreach (var leg in a.frame.gear)
                {
                    double3 mid = 0;
                    foreach (int w in leg.wheels) mid += a.pos[w] / leg.wheels.Length;
                    float3 rel = (float3)mid - a.centre;
                    log.Append($"  {leg.name}: right={math.dot(rel, a.right):0.00} up={math.dot(rel, a.up):0.00} fwd={math.dot(rel, a.forward):0.00}\n");
                }
                a.gearDown = false;
                Run(a, 8, new PilotInput(), log, 8, ref t);
            }
            ground.Dispose();
            return log.ToString();
        }
    }
}
