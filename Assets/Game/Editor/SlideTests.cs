using System.IO;
using System.Text;
using Unity.Mathematics;

namespace PlaneCrash.EditorTools
{
    /// <summary>
    /// Lands every aircraft on its belly on the grass and reports how far it slid, whether it stayed
    /// whole, and how wide and deep a trail it left behind.
    /// </summary>
    public static class SlideTests
    {
        /// <summary>
        /// How far each aircraft travels from a belly arrival until it stops, on grass and on the runway,
        /// with the throttle closed or left where a pilot might leave it.
        /// </summary>
        public static void Distances(string path, params PlaneType[] types)
        {
            if (types.Length == 0) types = (PlaneType[])System.Enum.GetValues(typeof(PlaneType));
            var log = new StringBuilder();
            foreach (PlaneType type in types)
                foreach (float x in new[] { -120f, 0f })
                    foreach (float throttle in new[] { 0f, 0.4f, 1f })
                    {
                        Aircraft.NextType = type;
                        var ground = GroundField.Create();
                        float z = x == 0f ? -1450f : -950f;
                        using (var a = new Aircraft(ground, new float3(x, 6f, z), 78f, 4f))
                        {
                            a.throttle = throttle;
                            for (int i = 0; i < a.vel.Length; i++) a.vel[i] = new float3(0, -4f, 78f);
                            float from = a.centre.z, at10 = 0f;
                            float time = 0f;
                            int early = 0;
                            for (int f = 0; f < 3600; f++)
                            {
                                a.Step(1f / 60f, new PilotInput());
                                time = (f + 1) / 60f;
                                if (f == 299) foreach (bool on in a.engineRunning) if (on) early++;
                                if (f == 599) at10 = math.length(a.velocity);
                                if (f > 120 && math.length(a.velocity) < 2f) break;
                            }
                            int running = 0;
                            foreach (bool on in a.engineRunning) if (on) running++;
                            log.Append($"{type,-9} {(x == 0f ? "runway" : "grass "),-6} thr={throttle:0.0} travelled={a.centre.z - from:0}m in {time:0.0}s speedAt10s={at10:0} left={math.length(a.velocity):0} engines5s={early} enginesEnd={running} broken={a.brokenCount}\n");
                        }
                        ground.Dispose();
                        File.WriteAllText(path, log.ToString());
                    }
            Aircraft.NextType = PlaneType.Airliner;
            File.WriteAllText(path, log + "DONE\n");
        }

        public static void Run(string path)
        {
            var log = new StringBuilder();
            foreach (PlaneType type in System.Enum.GetValues(typeof(PlaneType)))
            {
                Aircraft.NextType = type;
                var ground = GroundField.Create();
                using (var a = new Aircraft(ground, new float3(-120, 6f, -950), 78f, 4f))
                {
                    a.throttle = 0f;
                    for (int i = 0; i < a.vel.Length; i++) a.vel[i] = new float3(0, -4f, 78f);
                    float from = a.centre.z;
                    for (int f = 0; f < 1500; f++) a.Step(1f / 60f, new PilotInput());
                    float slid = a.centre.z - from;

                    // across the trail every 5 m: how much of the ground is dug at all, and how deep
                    float widest = 0f, wide = 0f, deepest = 0f;
                    int rows = 0;
                    for (float z = from + 60f; z < a.centre.z - 30f; z += 5f)
                    {
                        float dug = 0f;
                        for (float x = -150f; x <= -90f; x += 0.5f)
                        {
                            float d = ground.Delta(x, z);
                            if (d < -0.08f) dug += 0.5f;
                            deepest = math.min(deepest, d);
                        }
                        wide += dug;
                        widest = math.max(widest, dug);
                        rows++;
                    }
                    int muddy = 0;
                    for (int i = 0; i < a.dirt.Length; i++) if (a.dirt[i] > 0.4f) muddy++;
                    var root = new int[a.pos.Length];
                    for (int i = 0; i < root.Length; i++) root[i] = i;
                    int Find(int n) { while (root[n] != n) n = root[n] = root[root[n]]; return n; }
                    foreach (Beam beam in a.beams)
                        if (beam.broken == 0 && beam.kind != (int)BeamKind.Strut && beam.kind != (int)BeamKind.Axle) root[Find(beam.a)] = Find(beam.b);
                    var size = new int[root.Length];
                    for (int i = 0; i < root.Length; i++) if (a.frame.part[i] != Part.Gear) size[Find(i)]++;
                    int sections = 0;
                    foreach (int n in size) if (n >= 12) sections++;
                    log.Append($"{type,-9} sections={sections} muddyNodes={muddy} slid={slid:0}m broken={a.brokenCount} dugWidth avg={wide / math.max(rows, 1):0.0}m max={widest:0.0}m deepest={deepest:0.00}m\n");
                }
                ground.Dispose();
            }
            Aircraft.NextType = PlaneType.Airliner;
            File.WriteAllText(path, log + "DONE\n");
        }
    }
}
