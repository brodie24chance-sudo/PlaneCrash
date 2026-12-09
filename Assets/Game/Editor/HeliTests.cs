using System;
using System.IO;
using System.Text;
using Unity.Mathematics;

namespace PlaneCrash.EditorTools
{
    /// <summary>Flies the helicopter with scripted stick inputs and writes down what it did.</summary>
    public static class HeliTests
    {
        const float Dt = 1f / 60f, Z = -1250f;
        static StringBuilder log;
        static string path;

        class Flight : IDisposable
        {
            public GroundField ground;
            public Aircraft a;
            public Dummies d;
            public float t, hardest, mostBank, mostPitch;
            public double3 start;

            public Flight(float height = 0.02f, float3 velocity = default)
            {
                Aircraft.NextType = PlaneType.Helicopter;
                ground = GroundField.Create();
                a = new Aircraft(ground, new float3(0, GroundField.BaseHeight(0, Z) + height, Z), 0f, 0f);
                for (int i = 0; i < a.vel.Length; i++) a.vel[i] = velocity;
                d = new Dummies(a, ground);
                start = (double3)a.centre;
            }

            public void Run(float seconds, PilotInput input, float every = 1f)
            {
                int frames = (int)math.round(seconds / Dt), step = math.max(1, (int)math.round(every / Dt));
                for (int f = 0; f < frames; f++)
                {
                    a.Step(Dt, input);
                    d.Step(Dt);
                    t += Dt;
                    mostBank = math.max(mostBank, math.abs(math.degrees(a.bank)));
                    mostPitch = math.max(mostPitch, math.abs(math.degrees(a.pitch)));
                    if ((f + 1) % step == 0) Sample();
                }
            }

            public void Sample()
            {
                float3 c = a.centre;
                int torn = 0;
                var names = new StringBuilder();
                foreach (var j in a.frame.joints)
                    if (j.torn)
                    {
                        torn++;
                        names.Append(j.name).Append(',');
                    }
                float worst = 0f;
                bool bad = false;
                for (int i = 0; i < a.pos.Length; i++)
                {
                    worst = math.max(worst, a.damage[i]);
                    bad |= math.any(math.isnan(a.pos[i]));
                }
                log.Append($"  t={t,5:0.0} up={c.y - ground.Height(c.x, c.z),6:0.00} vy={a.velocity.y,6:0.0} speed={math.length(a.velocity.xz),5:0.0} " +
                           $"moved=({c.x - (float)start.x,6:0.0},{c.z - (float)start.z,6:0.0}) pitch={math.degrees(a.pitch),6:0.0} bank={math.degrees(a.bank),6:0.0} " +
                           $"hdg={math.degrees(a.heading),6:0} load={a.lift / (2100f * 9.81f),4:0.00} rpm={a.rotorSpeed,4:0.00} gnd={(a.grounded ? 1 : 0)} " +
                           $"blades={a.bladesLeft} tail={(a.tailRotorLost ? 0 : 1)} dmg={worst:0.00} torn={torn} {names}{(bad ? " NAN" : "")}\n");
                File.WriteAllText(path, log.ToString());
            }

            public void Riders(string when)
            {
                int belted = 0, inside = 0;
                for (int k = 0; k < d.Count; k++)
                {
                    belted += d.riders[k].belted;
                    inside += d.riders[k].inside;
                }
                log.Append($"  dummies {when}: {d.Count}, belted {belted}, inside {inside}\n");
            }

            public void Dispose()
            {
                d.Dispose();
                a.Dispose();
                ground.Dispose();
            }
        }

        static PilotInput Stick(float throttle = 0f, float pitch = 0f, float roll = 0f, float yaw = 0f) =>
            new PilotInput { throttle = throttle, pitch = pitch, roll = roll, yaw = yaw };

        static void Case(string name, Action act)
        {
            log.Append($"== {name}\n");
            try { act(); }
            catch (Exception e) { log.Append("  EXCEPTION " + e + "\n"); }
            File.WriteAllText(path, log.ToString());
        }

        public static void Run(string file)
        {
            path = file;
            log = new StringBuilder();

            Case("parked, hands off 8 s", () =>
            {
                using var f = new Flight();
                f.Riders("at start");
                f.Run(8f, Stick(), 1f);
                f.Riders("after");
            });

            Case("lift off (Shift 4 s) then hands off", () =>
            {
                using var f = new Flight();
                f.Run(4f, Stick(1f));
                log.Append("  -- released\n");
                f.Run(14f, Stick(), 2f);
                log.Append($"  mostBank={f.mostBank:0.0} mostPitch={f.mostPitch:0.0}\n");
                log.Append("  -- forward (W) 12 s\n");
                f.Run(12f, Stick(0, -1f), 2f);
                log.Append("  -- bank right (W+D) 6 s\n");
                f.Run(6f, Stick(0, -1f, 1f), 1f);
                log.Append("  -- released\n");
                f.Run(16f, Stick(), 2f);
                log.Append("  -- sideways (D) 4 s then release\n");
                f.Run(4f, Stick(0, 0, 1f), 1f);
                f.Run(8f, Stick(), 2f);
                log.Append("  -- back (S) 3 s then release\n");
                f.Run(3f, Stick(0, 1f), 1f);
                f.Run(8f, Stick(), 2f);
                log.Append("  -- yaw (E) 3 s then release\n");
                f.Run(3f, Stick(0, 0, 0, 1f), 1f);
                f.Run(5f, Stick(), 1f);
                log.Append("  -- down (Ctrl) until landed\n");
                f.Run(18f, Stick(-1f), 1.5f);
                f.Run(4f, Stick(), 1f);
                f.Riders("after landing");
            });

            Case("engine out at height", () =>
            {
                using var f = new Flight(90f);
                f.Run(2f, Stick(), 1f);
                f.a.engineRunning[0] = false;
                f.Run(22f, Stick(), 1f);
            });

            Case("engine out while moving fast", () =>
            {
                using var f = new Flight(60f, new float3(0, 0, 35f));
                f.a.engineRunning[0] = false;
                f.Run(16f, Stick(), 1f);
            });

            Case("tail rotor lost in the hover", () =>
            {
                using var f = new Flight(40f);
                f.Run(2f, Stick(), 1f);
                f.a.LoseTailRotor();
                f.Run(8f, Stick(), 1f);
                log.Append("  -- down\n");
                f.Run(12f, Stick(-1f), 1f);
            });

            Case("one blade lost in the hover", () =>
            {
                using var f = new Flight(30f);
                f.Run(2f, Stick(), 1f);
                f.a.LoseBlade();
                f.Run(10f, Stick(), 0.5f);
                f.Riders("after");
            });

            Case("hard arrival, 14 m/s down", () =>
            {
                using var f = new Flight(8f, new float3(0, -14f, 8f));
                f.a.engineRunning[0] = false;
                f.a.rotorSpeed = 0.5f;
                f.Run(8f, Stick(), 0.5f);
                f.Riders("after");
            });

            Case("flown into the ground at 45 m/s", () =>
            {
                using var f = new Flight(25f, new float3(0, -18f, 45f));
                f.Run(10f, Stick(-1f, -1f), 0.5f);
                f.Riders("after");
            });

            Case("tail rotor lost at speed, then brought down", () =>
            {
                using var f = new Flight(50f, new float3(0, 0, 35f));
                f.Run(1f, Stick(0, -1f), 1f);
                f.a.LoseTailRotor();
                f.Run(6f, Stick(0, -1f), 1f);
                f.Run(16f, Stick(-1f, -0.3f), 1f);
            });

            Case("let go at 40 m/s only 4 m up", () =>
            {
                using var f = new Flight(4f, new float3(0, 0, 40f));
                f.Run(10f, Stick(), 1f);
            });

            Case("mashing the keys near the ground", () =>
            {
                using var f = new Flight(12f);
                var random = new Unity.Mathematics.Random(7u);
                for (int k = 0; k < 24; k++)
                    f.Run(0.7f, Stick(0f, random.NextInt(-1, 2), random.NextInt(-1, 2), random.NextInt(-1, 2)), 2.8f);
                f.Run(10f, Stick(), 2f);
            });

            Case("passengers through ordinary flying", () =>
            {
                foreach (float height in new[] { 18f, 40f })
                {
                    using var f = new Flight(height, new float3(0, 0, 25f));
                    f.Run(1.2f, Stick(), 1.2f);
                    f.Riders($"released at 25 m/s from {height} m");
                    f.Run(5f, Stick(1f, -1f, 1f), 5f);
                    f.Run(5f, Stick(-1f, 1f, -1f, 1f), 5f);
                    f.Riders("after throwing it about");
                }
            });

            Aircraft.NextType = PlaneType.Airliner;
            File.WriteAllText(path, log + "DONE\n");
        }
    }
}
