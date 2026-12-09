using System.Diagnostics;
using System.IO;
using System.Text;
using Unity.Mathematics;

namespace PlaneCrash.EditorTools
{
    /// <summary>
    /// Puts every aircraft through cruise, a belly landing, a hard arrival and a dive and reports what the
    /// dummies did: how many stayed belted or inside, and whether any went somewhere impossible.
    /// </summary>
    public static class DummyTests
    {
        public static void Run(string path)
        {
            var log = new StringBuilder();
            foreach (PlaneType type in System.Enum.GetValues(typeof(PlaneType)))
            {
                One(log, type, "cruise", new float3(900, 500, -700), new float3(0, 0, 120), 0f, 6f);
                One(log, type, "belly", new float3(-120, 6, -950), new float3(0, -4, 78), 4f, 25f);
                One(log, type, "hard", new float3(-120, 14, -800), new float3(0, -13, 90), -8f, 14f);
                One(log, type, "dive", new float3(-120, 60, -700), new float3(0, -95, 95), -42f, 12f);
                File.WriteAllText(path, log.ToString());
            }
            Aircraft.NextType = PlaneType.Airliner;
            File.WriteAllText(path, log + "DONE\n");
        }

        static void One(StringBuilder log, PlaneType type, string name, float3 at, float3 velocity, float pitch, float seconds)
        {
            Aircraft.NextType = type;
            var ground = GroundField.Create();
            using (var a = new Aircraft(ground, at, math.length(velocity), pitch))
            {
                if (name != "cruise") a.throttle = 0f;
                for (int i = 0; i < a.vel.Length; i++) a.vel[i] = velocity;
                using (var d = new Dummies(a, ground))
                {
                    var clock = new Stopwatch();
                    float worstSeat = 0f, nodding = 0f, highest = 0f, quickest = 0f;
                    int frames = (int)(seconds * 60f);
                    for (int f = 0; f < frames; f++)
                    {
                        a.Step(1f / 60f, new PilotInput());
                        clock.Start();
                        d.Step(1f / 60f);
                        clock.Stop();
                        // flung into the sky, or faster than the aircraft ever went
                        for (int k = 0; f > 90 && k < d.Count; k++)
                        {
                            if (d.riders[k].inside != 0) continue;
                            double3 hip = d.pos[k * Body.Count];
                            highest = math.max(highest, (float)hip.y - ground.Height((float)hip.x, (float)hip.z));
                            quickest = math.max(quickest, (float)math.distance(hip, d.prev[k * Body.Count]) * 480f);
                        }
                        if (name != "cruise" || f < 60) continue;
                        for (int k = 0; k < d.Count; k++)
                        {
                            Rider r = d.riders[k];
                            double3 hips = (d.pos[k * Body.Count + Body.HipL] + d.pos[k * Body.Count + Body.HipR]) * 0.5;
                            worstSeat = math.max(worstSeat, math.abs((float)math.distance(hips, r.anchor) - 0.107f));
                            // the head against where a head sits
                            nodding = math.max(nodding, math.abs((float)math.distance(d.pos[k * Body.Count + Body.Head], r.anchor) - 0.79f));
                        }
                    }
                    int belted = 0, inside = 0, asleep = 0, bad = 0, buried = 0, crew = 0;
                    float stretched = 0f, farthest = 0f;
                    var links = Body.Links();
                    for (int k = 0; k < d.Count; k++)
                    {
                        Rider r = d.riders[k];
                        belted += r.belted;
                        inside += r.inside;
                        asleep += r.asleep;
                        crew += r.crew;
                        for (int i = 0; i < Body.Count; i++)
                        {
                            double3 p = d.pos[k * Body.Count + i];
                            if (math.any(math.isnan(p)) || math.any(math.isinf(p))) bad++;
                            else if (r.inside == 0 && p.y < ground.Height((float)p.x, (float)p.z) - 0.05f) buried++;
                        }
                        foreach (var link in links)
                        {
                            if (link.min != link.max || link.stiff < 1f) continue;
                            float length = (float)math.distance(d.pos[k * Body.Count + link.a], d.pos[k * Body.Count + link.b]);
                            stretched = math.max(stretched, math.abs(length - link.min));
                        }
                        farthest = math.max(farthest, (float)math.distance(d.pos[k * Body.Count], (double3)a.centre));
                    }
                    log.Append($"{type,-9} {name,-6} dummies={d.Count} crew={crew} belted={belted} inside={inside} lyingStill={asleep} NaN={bad} underground={buried} worstStretch={stretched:0.00}m farthestFromPlane={farthest:0}m highestAfter1.5s={highest:0}m quickest={quickest:0}m/s ms={clock.Elapsed.TotalMilliseconds / frames:0.00}");
                    if (name == "cruise") log.Append($" seatSlip={worstSeat:0.00}m headSway={nodding:0.00}m");
                    var peaks = new System.Collections.Generic.List<float>();
                    for (int k = 0; k < d.Count; k++) peaks.Add(d.riders[k].peak);
                    peaks.Sort();
                    log.Append($" peakG={peaks[0]:0}/{peaks[peaks.Count / 2]:0}/{peaks[peaks.Count - 1]:0}\n");
                }
            }
            ground.Dispose();
        }
    }
}
