using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Mathematics;

namespace PlaneCrash.EditorTools
{
    /// <summary>
    /// Crashes every aircraft a few ways and reports what became of the tail section: how many pieces it
    /// is in, how far off its built shape, and whether the rest of the aircraft still comes apart.
    /// </summary>
    public static class TailTests
    {
        enum Mode { Arrive, AlongNose, WingOff, FinOff }

        static readonly (string name, float height, float pitch, float speed, float sink, Mode mode)[] Cases =
        {
            ("belly runway",        6f,    4f,   75f,  2.5f, Mode.Arrive),
            ("rough dive 8deg 90",  14f,   -8f,  90f,  0f,   Mode.AlongNose),
            ("tail strike 16 up",   14f,   16f,  80f,  12f,  Mode.Arrive),
            ("steep 30deg 130",     60f,   -30f, 130f, 0f,   Mode.AlongNose),
            ("steep 42deg 134",     60f,   -42f, 134f, 0f,   Mode.AlongNose),
            ("straight down 150",   120f,  -80f, 150f, 0f,   Mode.AlongNose),
            ("wing off at speed",   1500f, 0f,   160f, 0f,   Mode.WingOff),
            ("fin off then dive",   400f,  -42f, 134f, 0f,   Mode.FinOff),
        };

        public static void Run(string path)
        {
            var log = new StringBuilder();
            foreach (PlaneType type in System.Enum.GetValues(typeof(PlaneType)))
            {
                Aircraft.NextType = type;
                log.Append(type).Append('\n');
                foreach (var c in Cases) log.Append(Crash(c.name, c.height, c.pitch, c.speed, c.sink, c.mode));
            }
            Aircraft.NextType = PlaneType.Airliner;
            File.WriteAllText(path, log + "DONE\n");
        }

        static string Crash(string name, float height, float pitch, float speed, float sink, Mode mode)
        {
            var ground = GroundField.Create();
            float x = name == "belly runway" ? 0f : -150f;
            string line;
            using (var a = new Aircraft(ground, new float3(x, GroundField.BaseHeight(x, -900) + height, -900), speed, pitch))
            {
                a.throttle = mode == Mode.WingOff ? 0.8f : 0f;
                float3 v = mode == Mode.Arrive ? new float3(0, -sink, speed) : a.forward * speed;
                if (mode != Mode.WingOff)
                    for (int i = 0; i < a.vel.Length; i++) a.vel[i] = v;
                for (int f = 0; f < 900; f++)
                {
                    if (mode == Mode.WingOff && f == 30) a.frame.joints.Find(j => j.name == "left wing root").torn = true;
                    if (mode == Mode.FinOff && f == 10) a.frame.joints.Find(j => j.name == "fin").torn = true;
                    a.Step(1f / 60f, new PilotInput());
                }
                line = Report(name, a);
            }
            ground.Dispose();
            return line;
        }

        static string Report(string name, Aircraft a)
        {
            var root = new int[a.pos.Length];
            for (int i = 0; i < root.Length; i++) root[i] = i;
            int Find(int n)
            {
                while (root[n] != n) n = root[n] = root[root[n]];
                return n;
            }

            int gone = 0;
            for (int b = 0; b < a.beams.Length; b++)
            {
                Beam beam = a.beams[b];
                if (beam.tough != 0 && beam.broken != 0) gone++;
                if (beam.broken == 0 && beam.kind != (int)BeamKind.Strut && beam.kind != (int)BeamKind.Axle) root[Find(beam.a)] = Find(beam.b);
            }
            var size = new int[root.Length];
            var tail = new HashSet<int>();
            bool nan = false;
            float fastest = 0f, lowest = float.MaxValue;
            for (int i = 0; i < root.Length; i++)
            {
                if (a.frame.part[i] != Part.Gear) size[Find(i)]++;
                nan |= math.any(math.isnan(a.pos[i]));
                if (!a.frame.reinforced[i]) continue;
                tail.Add(Find(i));
                fastest = math.max(fastest, math.length(a.vel[i]));
                lowest = math.min(lowest, (float)a.pos[i].y - GroundField.BaseHeight((float)a.pos[i].x, (float)a.pos[i].z));
            }
            int sections = 0, crumbs = 0;
            foreach (int s in size)
                if (s >= 12) sections++;
                else if (s > 0) crumbs++;
            var running = new StringBuilder();
            foreach (bool r in a.engineRunning) running.Append(r ? '1' : '0');
            return $"  {name,-20} sections={sections,-3} crumbs={crumbs,-3} tailPieces={tail.Count} tailBroken={gone} offShape={OffShape(a, Find):0.00}m tailSpeed={fastest:0.0} tailHeight={lowest:0.0} engines={running}{(nan ? " NaN!" : "")}\n";
        }

        /// <summary>Root-mean-square distance of the end of the tail from its built shape, however it lies.</summary>
        static float OffShape(Aircraft a, System.Func<int, int> find)
        {
            int end = find(a.frame.tailEnd);
            var nodes = new List<int>();
            for (int i = 0; i < a.pos.Length; i++)
                if (a.frame.reinforced[i] && find(i) == end) nodes.Add(i);
            float3 now = 0, was = 0;
            foreach (int i in nodes) { now += (float3)a.pos[i]; was += a.frame.pos[i]; }
            now /= nodes.Count;
            was /= nodes.Count;

            float3 c0 = 0, c1 = 0, c2 = 0;
            foreach (int i in nodes)
            {
                float3 p = (float3)a.pos[i] - now, q = a.frame.pos[i] - was;
                c0 += p * q.x;
                c1 += p * q.y;
                c2 += p * q.z;
            }
            float best = float.MaxValue;
            var random = new Unity.Mathematics.Random(5u);
            for (int start = 0; start < 12; start++)       // several starts, so it cannot stick upside down
            {
                quaternion turn = start == 0 ? quaternion.identity : random.NextQuaternionRotation();
                for (int it = 0; it < 80; it++)
                {
                    var r = new float3x3(turn);
                    float3 omega = (math.cross(r.c0, c0) + math.cross(r.c1, c1) + math.cross(r.c2, c2))
                                   / (math.abs(math.dot(r.c0, c0) + math.dot(r.c1, c1) + math.dot(r.c2, c2)) + 1e-9f);
                    float angle = math.length(omega);
                    if (angle < 1e-6f) break;
                    turn = math.normalize(math.mul(quaternion.AxisAngle(omega / angle, math.min(angle, 1f)), turn));
                }
                float error = 0f;
                foreach (int i in nodes) error += math.distancesq((float3)a.pos[i] - now, math.mul(turn, a.frame.pos[i] - was));
                best = math.min(best, math.sqrt(error / nodes.Count));
            }
            return best;
        }
    }
}
