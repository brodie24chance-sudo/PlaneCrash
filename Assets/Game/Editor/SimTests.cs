using System.Text;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace PlaneCrash.EditorTools
{
    /// <summary>Headless checks of the flight and crash physics. Run from the Plane Crash menu.</summary>
    public static class SimTests
    {
        const float Frame = 1f / 60f;

        [MenuItem("Plane Crash/Run physics checks")]
        public static void RunAll() => Debug.Log(Flight(20f) + Controls() + Gear() + Crash(-35f, 110f) + Crash(-6f, 85f) + Landing());

        static string Line(float t, Aircraft a)
        {
            float worst = 0;
            for (int i = 0; i < a.damage.Length; i++) worst = math.max(worst, a.damage[i]);
            bool nan = false;
            for (int i = 0; i < a.pos.Length; i++) nan |= math.any(math.isnan(a.pos[i])) || math.any(math.isinf(a.pos[i]));
            return $"  t={t,5:0.0} alt={a.altitude,7:0.0} spd={a.airspeed,6:0.0} vs={a.verticalSpeed,6:0.0} pitch={math.degrees(a.pitch),6:0.0} bank={math.degrees(a.bank),6:0.0} g={a.gLoad,5:0.00} broken={a.brokenCount,4} dmg={worst:0.00} gearUp={a.gearUp:0.00}{(nan ? " NaN!" : "")}\n";
        }

        static void Run(Aircraft a, float seconds, PilotInput input, StringBuilder log, float every, ref float clock)
        {
            float next = clock + every;
            float end = clock + seconds;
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

        public static string Flight(float seconds)
        {
            var ground = GroundField.Create();
            var log = new StringBuilder("HANDS-OFF FLIGHT\n");
            using (var a = new Aircraft(ground, new float3(0, 600, -5000), 130f, 5.4f))
            {
                log.Append($"  nodes={a.pos.Length} beams={a.beams.Length} panels={a.panels.Length}\n");
                float t = 0;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Run(a, seconds, new PilotInput(), log, seconds / 8f, ref t);
                log.Append($"  physics ms per 60 Hz frame: {watch.Elapsed.TotalMilliseconds / (seconds * 60):0.00}\n");
            }
            ground.Dispose();
            return log.ToString();
        }

        public static string Controls()
        {
            var ground = GroundField.Create();
            var log = new StringBuilder("CONTROLS: 3 s pull, 3 s hands off, 2 s roll right, 3 s hands off\n");
            using (var a = new Aircraft(ground, new float3(0, 900, -5000), 135f, 5.1f))
            {
                float t = 0;
                Run(a, 2, new PilotInput(), log, 2, ref t);
                Run(a, 3, new PilotInput { pitch = 1 }, log, 1, ref t);
                Run(a, 3, new PilotInput(), log, 1.5f, ref t);
                Run(a, 2, new PilotInput { roll = 1 }, log, 1, ref t);
                Run(a, 3, new PilotInput(), log, 1.5f, ref t);
                log.Append($"  heading={math.degrees(a.heading):0.0}\n");
            }
            ground.Dispose();
            return log.ToString();
        }

        public static string Gear()
        {
            var ground = GroundField.Create();
            var log = new StringBuilder("GEAR DOWN IN FLIGHT\n");
            using (var a = new Aircraft(ground, new float3(0, 600, -5000), 120f, 5f))
            {
                float t = 0;
                a.gearDown = true;
                Run(a, 8, new PilotInput(), log, 2, ref t);
                foreach (var leg in a.frame.gear)
                {
                    float3 mid = (float3)((a.pos[leg.wheels[0]] + a.pos[leg.wheels[1]]) * .5) - a.centre;
                    log.Append($"  {leg.name}: wheel relative to centre right={math.dot(mid, a.right):0.00} up={math.dot(mid, a.up):0.00} fwd={math.dot(mid, a.forward):0.00}\n");
                }
            }
            ground.Dispose();
            return log.ToString();
        }

        public static string Crash(float pitch, float speed)
        {
            var ground = GroundField.Create();
            var log = new StringBuilder($"CRASH pitch {pitch}, {speed} m/s into soft ground\n");
            float height = 18f + math.max(0, -pitch) * 1.2f;
            float3 at = new float3(900, GroundField.BaseHeight(900, 0) + height, 0);
            using (var a = new Aircraft(ground, at, speed, pitch))
            {
                // fly the velocity along the nose so it arrives the way it points
                float3 v = a.forward * speed;
                for (int i = 0; i < a.vel.Length; i++) a.vel[i] = v;
                a.throttle = 0.2f;
                float t = 0;
                Run(a, 6, new PilotInput(), log, 0.75f, ref t);
                float deepest = 0;
                for (int i = 0; i < ground.used[0] * GroundField.Stride * GroundField.Stride; i++) deepest = math.min(deepest, ground.delta[i]);
                int[] seamsOpen = new int[a.frame.seams.Count];
                var open = new StringBuilder();
                for (int s = 0; s < a.frame.seams.Count; s++)
                {
                    int intact = 0;
                    foreach (int b in a.frame.seams[s]) if (b >= 0 && a.beams[b].broken == 0) intact++;
                    if (intact < a.frame.seams[s].Count * 0.35f) open.Append($"{a.frame.ringZ[s]:0.0} ");
                }
                log.Append($"  craters: tiles={ground.used[0]} deepest={deepest:0.00} m   fuselage split behind z=[{open}]   engines running={a.engineRunning[0]},{a.engineRunning[1]}\n");
                log.Append(Pieces(a));
                foreach (var j in a.frame.joints) if (j.torn) log.Append($"  torn: {j.name}");
                log.Append('\n');
            }
            ground.Dispose();
            return log.ToString();
        }

        /// <summary>Which parts of the airframe are still holding together.</summary>
        public static string Pieces(Aircraft a)
        {
            var root = new int[a.pos.Length];
            for (int i = 0; i < root.Length; i++) root[i] = i;
            int Find(int i) { while (root[i] != i) { root[i] = root[root[i]]; i = root[i]; } return i; }
            for (int b = 0; b < a.beams.Length; b++)
                if (a.beams[b].broken == 0) root[Find(a.beams[b].a)] = Find(a.beams[b].b);
            var sizes = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.Dictionary<Part, int>>();
            for (int i = 0; i < root.Length; i++)
            {
                int r = Find(i);
                if (!sizes.ContainsKey(r)) sizes[r] = new System.Collections.Generic.Dictionary<Part, int>();
                sizes[r].TryGetValue(a.frame.part[i], out int n);
                sizes[r][a.frame.part[i]] = n + 1;
            }
            var text = new StringBuilder($"  pieces={sizes.Count}:");
            foreach (var piece in sizes.Values)
            {
                int total = 0;
                foreach (var kv in piece) total += kv.Value;
                if (total < 6) continue;
                text.Append(" [");
                foreach (var kv in piece) text.Append($"{kv.Key} {kv.Value},");
                text.Append("]");
            }
            return text.Append('\n').ToString();
        }

        /// <summary>One arrival: how many large sections and loose crumbs are left afterwards.</summary>
        public static string Arrive(string label, float x, float height, float pitch, float forward, float sink, float bank)
        {
            var ground = GroundField.Create();
            float z = x > 500f ? 0f : -900f;
            var text = new StringBuilder();
            using (var a = new Aircraft(ground, new float3(x, GroundField.BaseHeight(x, z) + height, z), forward, pitch))
            {
                a.throttle = 0f;
                if (math.abs(pitch) < 6f) { a.flapSetting = 3; a.flaps = 1f; }
                if (bank != 0f)
                {
                    double3 c = 0;
                    for (int i = 0; i < a.pos.Length; i++) c += a.pos[i] / a.pos.Length;
                    quaternion q = quaternion.AxisAngle(a.forward, math.radians(-bank));
                    for (int i = 0; i < a.pos.Length; i++) a.pos[i] = c + (double3)math.mul(q, (float3)(a.pos[i] - c));
                }
                float3 v = sink > 0 ? new float3(0, -sink, forward) : a.forward * forward;
                for (int i = 0; i < a.vel.Length; i++) a.vel[i] = v;
                for (int f = 0; f < 270; f++) a.Step(Frame, new PilotInput());

                var root = new int[a.pos.Length];
                for (int i = 0; i < root.Length; i++) root[i] = i;
                int Find(int i) { while (root[i] != i) { root[i] = root[root[i]]; i = root[i]; } return i; }
                for (int b = 0; b < a.beams.Length; b++)
                    if (a.beams[b].broken == 0 && a.beams[b].kind != (int)BeamKind.Strut && a.beams[b].kind != (int)BeamKind.Axle)
                        root[Find(a.beams[b].a)] = Find(a.beams[b].b);
                var size = new int[root.Length];
                bool nan = false;
                for (int i = 0; i < root.Length; i++)
                {
                    if (a.frame.part[i] != Part.Gear) size[Find(i)]++;
                    nan |= math.any(math.isnan(a.pos[i]));
                }
                int sections = 0, crumbs = 0;
                foreach (int s in size)
                    if (s >= 12) sections++;
                    else if (s > 0) crumbs++;
                text.Append($"{label,-34} sections={sections} crumbs={crumbs} snapped={a.brokenCount}{(nan ? " NaN!" : "")} torn:");
                foreach (var j in a.frame.joints) if (j.torn) text.Append($" {j.name};");
                text.Append('\n');
            }
            ground.Dispose();
            return text.ToString();
        }

        /// <summary>A crash with the flaps up: how many pieces, how much snapped and how much crushed.</summary>
        public static string Smash(string label, float x, float height, float pitch, float speed, float path, float bank)
        {
            var ground = GroundField.Create();
            float z = x > 500f ? 0f : -900f;
            string result;
            using (var a = new Aircraft(ground, new float3(x, GroundField.BaseHeight(x, z) + height, z), speed, pitch))
            {
                if (bank != 0f)
                {
                    double3 c = 0;
                    for (int i = 0; i < a.pos.Length; i++) c += a.pos[i] / a.pos.Length;
                    quaternion q = quaternion.AxisAngle(a.forward, math.radians(-bank));
                    for (int i = 0; i < a.pos.Length; i++)
                    {
                        a.pos[i] = c + (double3)math.mul(q, (float3)(a.pos[i] - c));
                        a.prev[i] = a.pos[i];
                    }
                }
                for (int i = 0; i < a.vel.Length; i++)
                    a.vel[i] = new float3(0, math.sin(math.radians(path)), math.cos(math.radians(path))) * speed;
                bool nan = false;
                float hit = 0f;
                float3 struck = 0f;
                for (int f = 0; f < 240; f++)
                {
                    a.Step(Frame, new PilotInput());
                    for (int i = 0; i < a.slam.Length; i++)
                    {
                        if (hit < 5f && a.slam[i] >= 5f) struck = (float3)a.pos[i];
                        hit = math.max(hit, a.slam[i]);
                    }
                }

                var parent = new int[a.pos.Length];
                for (int i = 0; i < parent.Length; i++)
                {
                    parent[i] = i;
                    nan |= math.any(math.isnan(a.pos[i]));
                }
                int Find(int n)
                {
                    while (parent[n] != n) n = parent[n] = parent[parent[n]];
                    return n;
                }
                int broken = 0, bent = 0, whole = 0;
                for (int b = 0; b < a.beams.Length; b++)
                {
                    Beam beam = a.beams[b];
                    if (beam.broken != 0) { broken++; continue; }
                    parent[Find(beam.a)] = Find(beam.b);
                    whole++;
                    if (math.abs((float)math.distance(a.pos[beam.a], a.pos[beam.b]) / beam.rest0 - 1f) > 0.15f) bent++;
                }
                var count = new System.Collections.Generic.Dictionary<int, int>();
                for (int i = 0; i < parent.Length; i++)
                {
                    int r = Find(i);
                    count.TryGetValue(r, out int n);
                    count[r] = n + 1;
                }
                var sizes = new System.Collections.Generic.List<int>();
                int loose = 0;
                foreach (var kv in count)
                    if (kv.Value >= 8) sizes.Add(kv.Value);
                    else loose += kv.Value;
                sizes.Sort((p, q) => q - p);
                // how far the pieces ended up from where it first hit
                var middle = new System.Collections.Generic.Dictionary<int, float3>();
                for (int i = 0; i < parent.Length; i++)
                {
                    int r = Find(i);
                    middle.TryGetValue(r, out float3 m);
                    middle[r] = m + (float3)a.pos[i] / count[r];
                }
                float spread = 0f, farthest = 0f;
                int measured = 0, largest = 0;
                foreach (var kv in count)
                {
                    largest = math.max(largest, kv.Value);
                    if (kv.Value < 3) continue;
                    float away = math.distance(middle[kv.Key].xz, struck.xz);
                    spread += away;
                    farthest = math.max(farthest, away);
                    measured++;
                }
                result = $"{label,-34} hit={hit:0} m/s largest={100 * largest / a.pos.Length}% spread={spread / math.max(measured, 1):0}m far={farthest:0}m pieces={sizes.Count} loose={loose} snapped={100 * broken / a.beams.Length}% crushed={100 * bent / math.max(whole, 1)}%{(nan ? " NaN!" : "")}\n";
            }
            ground.Dispose();
            return result;
        }

        public static string Landing()
        {
            var ground = GroundField.Create();
            var log = new StringBuilder("TOUCHDOWN on the runway, gear down, 2.5 m/s sink\n");
            using (var a = new Aircraft(ground, new float3(0, 5f, -900), 75f, 4f, true))
            {
                for (int i = 0; i < a.vel.Length; i++) a.vel[i] = new float3(0, -2.5f, 75f);
                a.throttle = 0f;
                a.flapSetting = 3;
                a.flaps = 1f;
                float t = 0;
                Run(a, 8, new PilotInput { brake = true }, log, 1, ref t);
            }
            ground.Dispose();
            return log.ToString();
        }
    }
}
