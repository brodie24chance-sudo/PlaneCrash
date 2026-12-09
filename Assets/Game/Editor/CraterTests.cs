using System.IO;
using System.Text;
using Unity.Mathematics;

namespace PlaneCrash.EditorTools
{
    /// <summary>Drops an airliner into the grass at several speeds and measures how deep and wide the hole is.</summary>
    public static class CraterTests
    {
        public static void Survey(string path)
        {
            var log = new StringBuilder();
            float[] levels = { -40f, -20f, -10f, -5f, 0f, 5f, 10f, 20f, 40f };
            foreach (var (name, lo, hi) in new[] { ("near 1-4 km", 1000f, 4000f), ("mid 4-9 km", 4000f, 9000f) })
            {
                var below = new int[levels.Length];
                int n = 0;
                for (float x = -hi; x <= hi; x += 100f)
                    for (float z = -hi; z <= hi; z += 100f)
                    {
                        float r = math.max(math.abs(x), math.abs(z));
                        if (r < lo || r > hi) continue;
                        n++;
                        float h = GroundField.BaseHeight(x, z);
                        for (int i = 0; i < levels.Length; i++) if (h < levels[i]) below[i]++;
                    }
                log.Append(name + ": ");
                for (int i = 0; i < levels.Length; i++) log.Append($"<{levels[i]}m {100f * below[i] / n:0}%  ");
                log.Append((char)10);
            }
            File.WriteAllText(path, log + "DONE" + (char)10);
        }

        public static void Run(string path)
        {
            var log = new StringBuilder();
            foreach (var (speed, dive) in new[] { (50f, 10f), (70f, 20f), (90f, 25f), (120f, 40f), (160f, 60f), (220f, 80f) })
            {
                Aircraft.NextType = PlaneType.Airliner;
                var ground = GroundField.Create();
                float vy = -speed * math.sin(math.radians(dive)), vz = speed * math.cos(math.radians(dive));
                using (var a = new Aircraft(ground, new float3(-120, 80f, -950), 78f, 4f))
                {
                    for (int i = 0; i < a.vel.Length; i++) a.vel[i] = new float3(0, vy, vz);
                    for (int f = 0; f < 900; f++) a.Step(1f / 60f, new PilotInput());
                    float deepest = 0f, rim = 0f, minX = 1e9f, maxX = -1e9f, minZ = 1e9f, maxZ = -1e9f;
                    for (float x = -220f; x <= -20f; x += 1f)
                        for (float z = -1100f; z <= 400f; z += 1f)
                        {
                            float d = ground.Delta(x, z);
                            if (d < deepest) deepest = d;
                            if (d > rim) rim = d;
                            if (d < -0.3f) { minX = math.min(minX, x); maxX = math.max(maxX, x); minZ = math.min(minZ, z); maxZ = math.max(maxZ, z); }
                        }
                    log.Append($"{speed,4:0} m/s dive {dive,2:0} deg: deepest {-deepest:0.0} m, highest rim {rim:0.0} m, dug area {(maxX - minX):0} x {(maxZ - minZ):0} m, broken={a.brokenCount}\n");
                }
                ground.Dispose();
                File.WriteAllText(path, log.ToString());
            }
            File.WriteAllText(path, log + "DONE\n");
        }
    }
}
