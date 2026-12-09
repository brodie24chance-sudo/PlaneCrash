using System.Globalization;
using System.IO;
using System.Text;
using Unity.Mathematics;

namespace PlaneCrash.EditorTools
{
    /// <summary>
    /// A fingerprint of how each aircraft flies, loses an engine, lands and crashes. Run it before and after
    /// a change that is not meant to alter the physics: the two files should be identical.
    /// </summary>
    public static class Gate
    {
        const float Frame = 1f / 60f;

        public static string Run(string path, params PlaneType[] types)
        {
            var log = new StringBuilder();
            foreach (PlaneType type in types)
            {
                Aircraft.NextType = type;
                log.Append(type).Append('\n');
                log.Append(Air("clean", 12f, -1, 0));
                log.Append(Air("hands on", 12f, -1, 1));
                for (int e = 0; e < Airframe.Build(type).engines.Count; e++) log.Append(Air("engine " + e + " ripped", 8f, e, 2));
                log.Append(Touchdown());
                log.Append(SimTests.Arrive("controlled belly runway", 0, 6f, 4f, 75f, 2.5f, 0));
                log.Append(SimTests.Arrive("rough: 8 deg dive at 90", -150, 14f, -8f, 90f, 0f, 0));
                log.Append(SimTests.Smash("straight down 150", -150, 120f, -80f, 150f, -80f, 0));
                Aircraft.NextType = PlaneType.Airliner;
            }
            File.WriteAllText(path, log.ToString());
            return log.ToString();
        }

        static string Sum(Aircraft a)
        {
            double3 s = 0;
            for (int i = 0; i < a.pos.Length; i++) s += a.pos[i];
            return s.x.ToString("0.000", CultureInfo.InvariantCulture) + "," + s.y.ToString("0.000", CultureInfo.InvariantCulture)
                   + "," + s.z.ToString("0.000", CultureInfo.InvariantCulture);
        }

        static string State(string label, Aircraft a)
        {
            var torn = new StringBuilder();
            foreach (var j in a.frame.joints) if (j.torn) torn.Append(j.name).Append("; ");
            return $"{label,-18} ias={a.airspeed:0.0} alt={a.altitude:0.0} pitch={math.degrees(a.pitch):0.0} bank={math.degrees(a.bank):0.0} hdg={math.degrees(a.heading):0.0} broken={a.brokenCount}{(a.Stalling ? " STALL" : "")} sum={Sum(a)} torn: {torn}\n";
        }

        /// <summary>mode 0: hands off. 1: pull, roll, rudder, flaps. 2: engine torn off, then flaps down.</summary>
        static string Air(string label, float seconds, int rip, int mode)
        {
            var ground = GroundField.Create();
            string line;
            using (var a = new Aircraft(ground, new float3(0, 900, -8000), 125f, 4f))
            {
                for (int f = 0; f < (int)(seconds * 60); f++)
                {
                    var input = new PilotInput();
                    if (mode == 1)
                    {
                        if (f > 60 && f < 180) input.pitch = 0.6f;
                        if (f > 240 && f < 330) input.roll = 0.7f;
                        if (f > 360 && f < 450) input.yaw = 0.7f;
                        if (f == 480) a.flapSetting = 2;
                    }
                    if (mode == 2)
                    {
                        if (f == 60) a.TearEngine(rip);
                        if (f == 240) a.flapSetting = 2;
                    }
                    a.Step(Frame, input);
                }
                line = State(label, a);
            }
            ground.Dispose();
            return line;
        }

        static string Touchdown()
        {
            var ground = GroundField.Create();
            string line;
            using (var a = new Aircraft(ground, new float3(0, 5f, -900), 75f, 4f, true))
            {
                for (int i = 0; i < a.vel.Length; i++) a.vel[i] = new float3(0, -2.5f, 75f);
                a.throttle = 0f;
                a.flapSetting = 3;
                a.flaps = 1f;
                for (int f = 0; f < 480; f++) a.Step(Frame, new PilotInput { brake = true });
                line = State("touchdown", a);
            }
            ground.Dispose();
            return line;
        }
    }
}
