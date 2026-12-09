using System.Collections.Generic;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// The DC-10's skeleton. "d" is metres aft of the nose, as in build_dc10.py, so Unity z = 29 - d.
    /// Two engines under the wings and a third through the foot of the fin, four gear legs.
    /// </summary>
    public partial class Airframe
    {
        const float Dc10Nose = 29f;

        // ------------------------------------------------------------ fuselage shape
        static readonly float[] Dc10D = { 0f, .2f, .4f, .7f, 1f, 1.5f, 2f, 2.5f, 3f, 3.5f, 4f, 5f, 6f, 7f, 8f, 10f, 12f, 14f, 34f, 36f, 38f, 40f, 42f, 44f, 46f, 48f, 50f, 51.5f, 52.6f, 53.4f };
        static readonly float[] Dc10Top = { 4.56f, 4.98f, 5.24f, 5.43f, 5.62f, 5.99f, 6.42f, 6.68f, 6.93f, 7.12f, 7.31f, 7.59f, 7.8f, 7.92f, 7.99f, 8.02f, 8.02f, 8.02f, 8.01f, 7.95f, 7.86f, 7.75f, 7.63f, 7.49f, 7.32f, 7.15f, 6.92f, 6.68f, 6.42f, 6.05f };
        static readonly float[] Dc10Belly = { 4.56f, 4.14f, 3.88f, 3.67f, 3.53f, 3.31f, 3.13f, 2.99f, 2.84f, 2.75f, 2.66f, 2.47f, 2.33f, 2.21f, 2.14f, 2.03f, 2f, 1.99f, 1.99f, 2f, 2.02f, 2.12f, 2.3f, 2.55f, 2.95f, 3.5f, 4.12f, 4.62f, 5.1f, 5.62f };
        static readonly float[] Dc10Half = { 0f, .34f, .58f, .82f, 1f, 1.27f, 1.48f, 1.65f, 1.81f, 1.96f, 2.1f, 2.35f, 2.55f, 2.7f, 2.82f, 2.93f, 2.99f, 3.01f, 3.01f, 2.97f, 2.88f, 2.74f, 2.55f, 2.22f, 1.8f, 1.35f, .95f, .65f, .4f, .12f };
        static readonly float[] Dc10Wide = { 4.56f, 4.56f, 4.57f, 4.58f, 4.6f, 4.66f, 4.74f, 4.8f, 4.84f, 4.87f, 4.9f, 4.93f, 4.96f, 4.98f, 4.99f, 5f, 5f, 5f, 5f, 5f, 5f, 5.05f, 5.15f, 5.3f, 5.48f, 5.68f, 5.82f, 5.88f, 5.9f, 5.85f };

        static Pchip[] dc10Front, dc10Rear;

        /// <summary>top, belly, half width, height of the widest point, d metres aft of the nose.</summary>
        static float4 Dc10Profile(float d)
        {
            if (dc10Front == null)
            {
                float[][] columns = { Dc10Top, Dc10Belly, Dc10Half, Dc10Wide };
                int split = System.Array.IndexOf(Dc10D, 10f);
                int rear = Dc10D.Length - split;
                dc10Front = new Pchip[4];
                dc10Rear = new Pchip[4];
                var roots = new float[split + 1];
                for (int i = 0; i <= split; i++) roots[i] = math.sqrt(Dc10D[i]);
                var aft = new float[rear];
                System.Array.Copy(Dc10D, split, aft, 0, rear);
                for (int c = 0; c < 4; c++)
                {
                    var head = new float[split + 1];
                    var tail = new float[rear];
                    System.Array.Copy(columns[c], 0, head, 0, split + 1);
                    System.Array.Copy(columns[c], split, tail, 0, rear);
                    dc10Front[c] = new Pchip(roots, head, null, 0f);
                    dc10Rear[c] = new Pchip(aft, tail, 0f);
                }
            }
            float s = d <= 10f ? math.sqrt(math.max(d, 0f)) : d;
            Pchip[] curve = d <= 10f ? dc10Front : dc10Rear;
            return new float4(curve[0].At(s), curve[1].At(s), curve[2].At(s), curve[3].At(s));
        }

        /// <summary>A point on the outer skin, belly fairing and all. Angle -pi/2 is the keel.</summary>
        static float3 Dc10Skin(float d, float angle)
        {
            float4 p = Dc10Profile(d);
            float s = math.sin(angle);
            float x = p.z * math.cos(angle);
            float rise = s * (s >= 0f ? p.x - p.w : p.w - p.y);

            float amount = math.smoothstep(19f, 25.5f, d) * (1f - math.smoothstep(35f, 41.5f, d));
            float r = math.length(new float2(x, rise));
            if (amount > 0f && s < -0.02f && r > 1e-6f)
            {
                float ux = x / r, uy = rise / r, lo = 0f, hi = 10f;
                for (int i = 0; i < 30; i++)
                {
                    float mid = (lo + hi) * .5f;
                    bool inside = math.pow(math.abs(mid * ux / 3.55f), 3f) + math.pow(math.abs((p.w + mid * uy - 3.55f) / 1.75f), 3f) < 1f;
                    if (inside) lo = mid;
                    else hi = mid;
                }
                const float blend = .4f;
                float h = math.max(blend - math.abs(lo - r), 0f) / blend;
                float grown = r + (math.max(r, lo) + h * h * h * blend / 6f - r) * amount;
                x = ux * grown;
                rise = uy * grown;
            }
            return new float3(x, p.w + rise, Dc10Nose - d);
        }

        static Part Dc10Section(float d) => d < 8.5f ? Part.Nose : d < 16f ? Part.Cabin1 : d < 24f ? Part.Cabin2 : d < 33f ? Part.Cabin3 : d < 41f ? Part.Cabin4 : Part.Tail;

        // ------------------------------------------------------------ build
        void BuildDc10()
        {
            title = "DC-10";
            model = "dc10";
            around = 16;
            totalMass = 160000f;
            maxThrust = 217000f;          // with idle, the 227 kN of a CF6-50C
            conventional = true;
            idleThrust = 10000f;
            attitudeSpan = 12f;
            centreHeight = 5f;
            legFrom = 0.15f;
            legTo = 0.85f;
            cockpitForward = 29.4f;
            cockpitMin = 26f;
            chaseDistance = 82f;
            barrelHull = 3.1f;
            engineHull = 1.7f;
            engineHullLength = 11f;
            flipScale = 1.35f;
            engineNames = new[] { "LEFT", "RIGHT", "TAIL" };
            engineTitles = new[] { "Left engine", "Right engine", "Tail engine" };
            gaugeOrder = new[] { 0, 2, 1 };
            hydraulicEngine = 2;                    // as over Sioux City
            slats = true;
            twoAilerons = true;
            iasScale = 0.9476f;
            flapNames = new[] { "UP", "10", "22", "50" };
            flapRate = 0.09f;                       // the big flaps take about 11 s from up to full
            spoolRate = 0.5f;                       // a big fan takes about 6 s to spool up
            lapseFloor = 0.568f;                    // a high-bypass fan loses push as it speeds up
            lapseRise = 0.25f;
            startThrottle = 0.22f;                  // about what level flight at 250 kt takes
            flowIdle = 0.6f;
            flowRange = 7.9f;
            balanceArm = 29f;
            stiffness = 2.4f;
            wheelMass = 700f;

            Dc10Fuselage();
            Dc10Wings();
            Dc10Tail();
            Dc10Engines();
            Dc10Gear();
            Balance();
            Dc10Joints();
            Dc10Streamline();
        }

        /// <summary>
        /// Whole, it slips through the air (about 17 to 1 clean). The bluff drag each node started with
        /// is kept for when its piece comes away and tumbles.
        /// </summary>
        void Dc10Streamline()
        {
            looseDrag = new float[pos.Count];
            for (int i = 0; i < pos.Count; i++)
            {
                NodeInfo node = info[i];
                looseDrag[i] = node.drag;
                if (node.wheel != 0) continue;
                node.drag *= IsFuselage(i) ? 0.25f : IsEngine(part[i]) ? 0.08f : 0f;
                info[i] = node;
            }
        }

        void Dc10Fuselage()
        {
            var stations = new List<float> { .9f, 2.2f, 3.6f };
            for (int i = 0; i <= 30; i++) stations.Add(5f + i * 1.44f);
            stations.AddRange(new[] { 49.8f, 51.4f, 52.8f });

            float each = 62000f / (stations.Count * around);
            float drag = 5.5f / (stations.Count * around);
            foreach (float d in stations)
            {
                var ring = new int[around];
                for (int k = 0; k < around; k++)
                    ring[k] = Node(Dc10Skin(d, 2 * math.PI * k / around), each, Dc10Section(d), 0.05f, drag);
                rings.Add(ring);
                ringZ.Add(Dc10Nose - d);
            }
            noseTip = Node(new float3(0, 4.56f, Dc10Nose), 200f, Part.Nose);
            tailTip = Node(new float3(0, 5.85f, Dc10Nose - 53.4f), 200f, Part.Tail);
            JoinBarrel();
        }

        void Dc10Wings()
        {
            float[] xs = { 2.6f, 4.2f, 5.8f, 7f, 8.17f, 9.5f, 11.4f, 13.3f, 15.2f, 17.45f, 19.4f, 21.4f, 23.3f, 25f };
            float[] chordAt = { .05f, .42f, .96f };
            float Leading(float x) => Lerp(x, new[] { 2f, 3.4f, 25.2f }, new[] { 21.26f, 22.36f, 39.4f });
            float Trailing(float x) => Lerp(x, new[] { 2f, 3.4f, 9.5f, 25.2f }, new[] { 33.93f, 34.11f, 35f, 42.35f });

            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? -1f : 1f;
                Part group = s == 0 ? Part.WingL : Part.WingR;
                var station = new List<int[]>();
                var weights = new float[xs.Length];
                float total = 0;
                for (int i = 0; i < xs.Length; i++)
                {
                    float c = Trailing(xs[i]) - Leading(xs[i]);
                    weights[i] = math.max(c * c, 16f);
                    total += weights[i];
                }
                for (int i = 0; i < xs.Length; i++)
                {
                    float x = xs[i];
                    float chord = Trailing(x) - Leading(x);
                    float y = 3.45f + (x - 5f) * .083f;
                    float th = Lerp(x, new[] { 2f, 9.5f, 25.2f }, new[] { .118f, .1f, .09f });
                    float each = 24000f * weights[i] / total / 6f;
                    var n = new int[6];   // upper leading, mid, trailing; lower leading, mid, trailing
                    for (int j = 0; j < 3; j++)
                    {
                        float half = math.max(th * chord * (j == 1 ? .5f : j == 0 ? .3f : .15f), .2f);
                        float z = Dc10Nose - (Leading(x) + chordAt[j] * chord);
                        n[j] = Node(new float3(side * x, y + half, z), each, group, 0.04f, 0.016f);
                        n[3 + j] = Node(new float3(side * x, y - half, z), each, group, 0.04f, 0.016f);
                    }
                    station.Add(n);
                }
                for (int i = 0; i < station.Count; i++)
                {
                    for (int p = 0; p < 6; p++)
                        for (int q = p + 1; q < 6; q++) Join(station[i][p], station[i][q], BeamKind.Spar);
                    if (i + 1 < station.Count)
                        for (int p = 0; p < 6; p++)
                            for (int q = 0; q < 6; q++) Join(station[i][p], station[i + 1][q], BeamKind.Spar);
                    if (i + 2 < station.Count)
                        for (int p = 0; p < 6; p++) Join(station[i][p], station[i + 2][p], BeamKind.Spar);
                    // long diagonals, as on the airliner: without them the solver lets a long wing twist
                    if (i + 3 < station.Count)
                        foreach (var (a, b) in new[] { (0, 2), (2, 0), (3, 5), (5, 3), (0, 0), (2, 2) })
                            Join(station[i][a], station[i + 3][b], BeamKind.Spar);
                    if (i + 4 < station.Count)
                        foreach (var (a, b) in new[] { (1, 1), (4, 4) })
                            Join(station[i][a], station[i + 4][b], BeamKind.Spar);
                }
                // root joint into the fuselage
                for (int i = 0; i < 2; i++)
                    foreach (int w in station[i])
                    {
                        foreach (int f in Nearest(pos[w], i == 0 ? 14 : 8, IsFuselage))
                        {
                            int beam = Join(w, f, BeamKind.Mount);
                            if (beam >= 0) rootBeams[s].Add(beam);
                        }
                        if (i == 0) rootNodes[s].Add(w);
                    }
                // lifting panels, with the DC-10's inboard and outboard ailerons, flaps and spoilers
                for (int i = 0; i + 1 < station.Count; i++)
                {
                    float mid = (xs[i] + xs[i + 1]) * .5f;
                    bool inner = mid > 7.45f && mid < 9.9f, outer = mid > 17.55f && mid < 23.6f;
                    var gain = float4.zero;
                    if (inner || outer) gain.x = side < 0 ? .11f : -.11f;
                    if (mid > 3.05f && mid < 17.35f && !inner) gain.w = .34f;
                    float spoil = (mid > 3.8f && mid < 7.05f) || (mid > 10.4f && mid < 17.3f) ? 1f : 0f;
                    float slatted = side * (mid > 8.2f ? 2f : 1f);
                    AddPanel(station[i][0], station[i + 1][0], station[i][2], station[i + 1][2], .052f, new float3(0, 1, 0), gain, spoil, slatted, outer ? 1f : 0f);
                }
                if (s == 0) leftWing = station;
                else rightWing = station;
            }
            for (int p = 0; p < 6; p++)
                for (int q = 0; q < 6; q++) Join(leftWing[0][p], rightWing[0][q], BeamKind.Spar);

            // the wing carries on through the belly and lifts there too
            AddPanel(leftWing[0][0], rightWing[0][0], leftWing[0][2], rightWing[0][2], .052f, new float3(0, 1, 0), float4.zero);

            // balance it just ahead of where the wing lifts (39% of the chord, as the panels push)
            float lift = 0f, area = 0f;
            foreach (Panel p in panels)
            {
                float lead = (pos[p.n.x].z + pos[p.n.y].z) * .5f, trail = (pos[p.n.z].z + pos[p.n.w].z) * .5f;
                lift += p.area * (.625f * lead + .375f * trail);
                area += p.area;
            }
            centreOfGravityZ = lift / area + 1f;
        }

        /// <summary>Height of the tail engine's axis, d metres aft of the nose.</summary>
        static float Dc10TailAxis(float d) => 9.55f - (d - 42.9f) / 9.4f * .5f;

        void Dc10Tail()
        {
            // the "banjo": the arches that carry the fin over the tail engine
            float[] angles = { -25f, 15f, 52f, 90f, 128f, 165f, 205f };
            var arches = new List<int[]>();
            foreach (float d in new[] { 44.4f, 47.4f, 50.4f })
            {
                var arch = new int[angles.Length];
                for (int k = 0; k < angles.Length; k++)
                {
                    float a = math.radians(angles[k]);
                    arch[k] = Node(new float3(1.75f * math.cos(a), Dc10TailAxis(d) + 1.75f * math.sin(a), Dc10Nose - d), 120f, Part.Tail, 0.05f, 0.01f);
                }
                arches.Add(arch);
            }
            var barrel = new HashSet<int>();
            foreach (int[] ring in rings) barrel.UnionWith(ring);
            for (int r = 0; r < arches.Count; r++)
                for (int k = 0; k < angles.Length; k++)
                {
                    int here = arches[r][k];
                    if (k + 1 < angles.Length) Join(here, arches[r][k + 1], BeamKind.Spar);
                    if (k + 2 < angles.Length) Join(here, arches[r][k + 2], BeamKind.Spar);
                    if (r + 1 < arches.Count)
                        for (int j = math.max(k - 1, 0); j <= math.min(k + 1, angles.Length - 1); j++)
                            Join(here, arches[r + 1][j], BeamKind.Spar);
                    int down = k == 0 || k == angles.Length - 1 ? 10 : k == 1 || k == angles.Length - 2 ? 4 : 0;
                    foreach (int f in Nearest(pos[here], down, barrel.Contains)) Join(here, f, BeamKind.Spar);
                }
            Join(arches[0][0], arches[0][6], BeamKind.Spar);
            Join(arches[2][0], arches[2][6], BeamKind.Spar);

            var roots = new List<int[]>();
            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? -1f : 1f;
                var station = new List<int[]>();
                foreach (float x in new[] { 1.6f, 3.4f, 5.4f, 7.4f, 9.2f, 10.7f })
                {
                    float leading = 46.19f + (x - 3.4f) * .806f;
                    float chord = 52.37f + (x - 3.4f) * .342f - leading;
                    float y = 5.45f + (x - 1.5f) * .172f;
                    float half = math.max(chord * .05f, .18f);
                    var n = new int[4];   // upper leading, upper trailing, lower leading, lower trailing
                    for (int j = 0; j < 2; j++)
                    {
                        float z = Dc10Nose - (leading + (j == 0 ? .06f : .92f) * chord);
                        n[j] = Node(new float3(side * x, y + half, z), 90f, s == 0 ? Part.StabL : Part.StabR, 0.04f, 0.016f);
                        n[2 + j] = Node(new float3(side * x, y - half, z), 90f, s == 0 ? Part.StabL : Part.StabR, 0.04f, 0.016f);
                    }
                    station.Add(n);
                }
                if (s == 0) leftStab = station;
                else rightStab = station;
                Surface(station, -.115f, new float3(0, 1, 0), new float4(0, -.30f, 0, 0));
                roots.Add(station[0]);
            }
            foreach (int p in roots[0])
                foreach (int q in roots[1]) Join(p, q, BeamKind.Spar);

            var fin = new List<int[]>();
            foreach (float y in new[] { 10.9f, 12f, 13.3f, 14.6f, 16f, 17.3f })
            {
                float leading = 46.6f + (y - 11f) * .98f;
                float chord = 52.7f + (y - 11.05f) * .496f - leading;
                float half = math.max(chord * .045f, .18f);
                var n = new int[4];   // right leading, right trailing, left leading, left trailing
                for (int j = 0; j < 2; j++)
                {
                    float z = Dc10Nose - (leading + (j == 0 ? .06f : .92f) * chord);
                    n[j] = Node(new float3(half, y, z), 160f, Part.Fin, 0.04f, 0.016f);
                    n[2 + j] = Node(new float3(-half, y, z), 160f, Part.Fin, 0.04f, 0.016f);
                }
                fin.Add(n);
            }
            Surface(fin, 0f, new float3(1, 0, 0), new float4(0, 0, -.28f, 0));
            finStations = fin;
        }

        void Dc10Engines()
        {
            for (int e = 0; e < 3; e++)
            {
                bool under = e < 2;
                float side = e == 0 ? -1f : 1f;
                Part group = e == 0 ? Part.EngineL : e == 1 ? Part.EngineR : Part.EngineC;
                float3[] hubs = under
                    ? new[] { new float3(side * 8.17f, 1.95f, 7.7f), new float3(side * 8.17f, 1.95f, 5.2f), new float3(side * 8.17f, 1.95f, 2.6f) }
                    : new[]
                    {
                        new float3(0, Dc10TailAxis(43.6f), Dc10Nose - 43.6f), new float3(0, Dc10TailAxis(47.5f), Dc10Nose - 47.5f),
                        new float3(0, Dc10TailAxis(51.4f), Dc10Nose - 51.4f)
                    };
                float[] radii = under ? new[] { 1.3f, 1.4f, .95f } : new[] { 1.35f, 1.45f, 1.2f };

                int start = pos.Count;
                var ringsOfEngine = new List<int[]>();
                var centres = new List<int>();
                for (int r = 0; r < 3; r++)
                {
                    var ring = new int[8];
                    for (int k = 0; k < 8; k++)
                    {
                        float a = 2 * math.PI * k / 8;
                        ring[k] = Node(hubs[r] + new float3(radii[r] * math.cos(a), radii[r] * math.sin(a), 0), 225f, group, 0.1f, 0.07f);
                    }
                    ringsOfEngine.Add(ring);
                    centres.Add(Node(hubs[r], 500f, group, 0.1f));
                }
                for (int r = 0; r < 3; r++)
                    for (int k = 0; k < 8; k++)
                    {
                        var ring = ringsOfEngine[r];
                        Join(ring[k], ring[(k + 1) % 8], BeamKind.Spar);
                        Join(ring[k], ring[(k + 3) % 8], BeamKind.Spar);
                        Join(ring[k], centres[r], BeamKind.Spar);
                        if (r + 1 < 3)
                        {
                            Join(ring[k], ringsOfEngine[r + 1][k], BeamKind.Spar);
                            Join(ring[k], ringsOfEngine[r + 1][(k + 1) % 8], BeamKind.Spar);
                            Join(ring[(k + 1) % 8], ringsOfEngine[r + 1][k], BeamKind.Spar);
                            Join(ring[k], centres[r + 1], BeamKind.Spar);
                            Join(centres[r], ringsOfEngine[r + 1][k], BeamKind.Spar);
                        }
                    }
                Join(centres[0], centres[1], BeamKind.Spar);
                Join(centres[1], centres[2], BeamKind.Spar);
                engines.Add(new EngineSpec { start = start, count = pos.Count - start, front = centres[0], back = centres[2] });

                // wing engines hang by their tops from the wing; the tail engine sits in the banjo
                var anchors = new List<int>();
                if (under)
                {
                    var wing = e == 0 ? leftWing : rightWing;
                    for (int i = 3; i <= 5; i++) anchors.AddRange(wing[i]);
                }
                else
                    for (int i = 0; i < start; i++)
                        if (IsFuselage(i)) anchors.Add(i);
                var mounts = new List<int>();
                foreach (var ring in ringsOfEngine)
                    foreach (int k in under ? new[] { 1, 2, 3 } : new[] { 0, 4, 5, 6, 7 })
                    {
                        int hang = ring[k];
                        var near = new List<int>(anchors);
                        near.Sort((p, q) => math.distance(pos[p], pos[hang]).CompareTo(math.distance(pos[q], pos[hang])));
                        for (int i = 0; i < 3; i++)
                        {
                            int beam = Join(hang, near[i], BeamKind.Pylon);
                            if (beam >= 0) mounts.Add(beam);
                        }
                    }
                engineMounts.Add(mounts);
            }
        }

        void Dc10Gear()
        {
            Leg("Gear_Nose", new[] { new float3(-.33f, .55f, 19.9f), new float3(.33f, .55f, 19.9f) }, .55f,
                new float3(0, 2.6f, 19.9f), new float3(1, 0, 0), -math.radians(101f),
                new[] { new float3(-1.3f, 2.4f, 21.4f), new float3(1.3f, 2.4f, 21.4f), new float3(-1.3f, 2.4f, 18.4f), new float3(1.3f, 2.4f, 18.4f), new float3(0, 2.2f, 19.7f), new float3(-2.2f, 4.6f, 19.9f), new float3(2.2f, 4.6f, 19.9f) });
            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? -1f : 1f, x = side * 5.33f;
                Leg(s == 0 ? "Gear_Main_L" : "Gear_Main_R",
                    new[] { new float3(x - .62f, .66f, -1.18f), new float3(x + .62f, .66f, -1.18f), new float3(x - .62f, .66f, -2.82f), new float3(x + .62f, .66f, -2.82f) }, .66f,
                    new float3(x, 3.25f, -2f), new float3(0, 0, 1), -side * math.radians(99f),
                    new[]
                    {
                        new float3(side * 4.2f, 3f, .6f), new float3(side * 4.2f, 3f, -4.6f), new float3(side * 6.8f, 3.2f, .4f),
                        new float3(side * 6.8f, 3.3f, -4.4f), new float3(side * 2.8f, 2.2f, -.4f), new float3(side * 2.8f, 2.2f, -3.8f),
                        new float3(side * 3f, 5f, -2.2f), new float3(side * 5.6f, 4f, -1.6f)
                    },
                    new float3(-side * .24f, .13f, 0));
            }
            Leg("Gear_Center", new[] { new float3(-.66f, .66f, -2.8f), new float3(.66f, .66f, -2.8f) }, .66f,
                new float3(0, 3.05f, -2.8f), new float3(1, 0, 0), -math.radians(96f),
                new[] { new float3(-1.4f, 2.1f, -.8f), new float3(1.4f, 2.1f, -.8f), new float3(-1.4f, 2.1f, -4.8f), new float3(1.4f, 2.1f, -4.8f), new float3(0, 2f, -2.8f), new float3(-2.6f, 3.4f, -2.8f), new float3(2.6f, 3.4f, -2.8f) });
        }

        // ------------------------------------------------------------ where it breaks apart
        void Dc10Joints()
        {
            var ringOf = new Dictionary<int, int> { { noseTip, 0 }, { tailTip, rings.Count - 1 } };
            var aroundOf = new Dictionary<int, int>();
            for (int r = 0; r < rings.Count; r++)
                for (int k = 0; k < around; k++)
                {
                    ringOf[rings[r][k]] = r;
                    aroundOf[rings[r][k]] = k;
                }

            int[] jag = { 0, 0, 1, 1, 0, 0, -1, -1, 0, 1, 1, 0, -1, -1, 0, 0 };
            float[] cuts = { 20f, 15f, 9.5f, -7.5f, -11.5f };
            for (int c = 0; c < cuts.Length; c++)
            {
                int r = RingNear(cuts[c]);
                bool stiff = c == 0 || c == cuts.Length - 1;
                var j = new Joint { name = "fuselage " + ringZ[r].ToString("0.0"), a0 = rings[r - 2], a1 = rings[r], b0 = rings[r + 1], b1 = rings[r + 3], bendLimit = math.radians(stiff ? 24f : 16f), brokenLimit = .22f };
                for (int b = 0; b < beams.Count; b++)
                {
                    if (!ringOf.TryGetValue(beams[b].a, out int ra) || !ringOf.TryGetValue(beams[b].b, out int rb)) continue;
                    int ka = aroundOf.TryGetValue(beams[b].a, out int x) ? x : 0;
                    int kb = aroundOf.TryGetValue(beams[b].b, out int y) ? y : 0;
                    if ((ra <= r + jag[(ka + c * 5) % around]) != (rb <= r + jag[(kb + c * 5) % around])) j.beams.Add(b);
                }
                Add(j);
            }

            // the wing box, the toughest part of the airframe
            var box = new HashSet<int>();
            for (int i = 0; i < pos.Count; i++)
                if (IsFuselage(i) || ((part[i] == Part.WingL || part[i] == Part.WingR) && math.abs(pos[i].x) < 7.5f)) box.Add(i);
            int middleRing = RingNear(1f);
            var centre = new Joint { name = "centre section", a0 = rings[middleRing - 5], a1 = rings[middleRing - 3], b0 = rings[middleRing + 3], b1 = rings[middleRing + 5], bendLimit = math.radians(30f), brokenLimit = .3f };
            for (int b = 0; b < beams.Count; b++)
            {
                var kind = (BeamKind)beams[b].kind;
                if (kind == BeamKind.Strut || !box.Contains(beams[b].a) || !box.Contains(beams[b].b)) continue;
                float za = pos[beams[b].a].z - 0.7f * math.sin(pos[beams[b].a].y * 2.3f + pos[beams[b].a].x);
                float zb = pos[beams[b].b].z - 0.7f * math.sin(pos[beams[b].b].y * 2.3f + pos[beams[b].b].x);
                if ((za > 0.8f) != (zb > 0.8f)) centre.beams.Add(b);
            }
            Add(centre);

            for (int s = 0; s < 2; s++)
            {
                string hand = s == 0 ? "left" : "right";
                var wing = s == 0 ? leftWing : rightWing;
                var other = s == 0 ? rightWing : leftWing;
                Cut(hand + " wing root", wing, 1, other[0], wing[0], 20f, .22f);
                Cut(hand + " wing middle", wing, 5, wing[2], wing[4], 28f, .24f);
                Cut(hand + " wing outer", wing, 9, wing[6], wing[8], 24f, .2f);
            }
            Cut("left tailplane", leftStab, 1, rightStab[0], leftStab[0], 22f, .22f);
            Cut("right tailplane", rightStab, 1, leftStab[0], rightStab[0], 22f, .22f);
            Cut("fin", finStations, 1, rings[RingNear(-18f)], finStations[0], 22f, .22f);

            string[] engineName = { "left engine", "right engine", "centre engine" };
            for (int e = 0; e < engineMounts.Count; e++)
            {
                var j = new Joint { name = engineName[e], brokenLimit = .25f };
                j.beams.AddRange(engineMounts[e]);
                j.limit = e < 2 ? 7f : 17f;       // the tail engine is buried in the structure
                for (int i = engines[e].start; i < engines[e].start + engines[e].count; i++)
                {
                    j.feel.Add(i);
                    j.reach.Add(1f);
                }
                Add(j);
                engineJoints.Add(j);
            }
            foreach (var leg in gear)
            {
                // built for 3 m/s (10 ft/s) touchdowns; past about twice that it gives way
                var j = new Joint { name = leg.name, brokenLimit = .4f, limit = 6f, needed = 1 };
                j.beams.AddRange(leg.beams);
                j.Feels(leg.wheels, 1f);
                Add(j);
            }
            Dc10Shocks();
        }

        /// <summary>How hard a knock each joint survives, in metres per second into the ground.</summary>
        void Dc10Shocks()
        {
            var fuselage = new List<int>();
            for (int i = 0; i < pos.Count; i++)
                if (IsFuselage(i)) fuselage.Add(i);

            Joint centre = Named("centre section");
            centre.limit = 55f;
            centre.needed = 5;
            centre.Feels(fuselage, 1f);

            foreach (var j in joints)
            {
                if (!j.name.StartsWith("fuselage")) continue;
                float z = ringZ[rings.IndexOf(j.a1)];
                // behind the wing goes first, then ahead of it; the cockpit and the engine mounting need a real smash
                j.limit = z > 18f ? 24f : z > 12f ? 26f : z > 0f ? 15f : z > -9f ? 12f : 24f;
                j.needed = 5;
                foreach (int i in fuselage)
                {
                    j.feel.Add(i);
                    j.reach.Add(math.clamp(1f - math.abs(pos[i].z - z) * 0.018f, 0.45f, 1f));
                }
                if (z > 18f) j.takes = Named("Gear_Nose");
            }

            for (int s = 0; s < 2; s++)
            {
                string hand = s == 0 ? "left" : "right";
                var wing = s == 0 ? leftWing : rightWing;
                var inner = new List<int>();
                var outer = new List<int>();
                for (int i = 0; i < wing.Count; i++) (i < 9 ? inner : outer).AddRange(wing[i]);

                Joint root = Named(hand + " wing root");
                root.limit = 18f;
                root.Feels(inner, 1f);
                root.Feels(outer, 0.85f);
                root.Feels(fuselage, 0.72f);

                Joint middle = Named(hand + " wing middle");
                middle.limit = 27f;
                middle.Feels(inner, 1f);
                middle.Feels(outer, 0.8f);
                middle.Feels(fuselage, 0.55f);

                Joint tip = Named(hand + " wing outer");
                tip.limit = 9f;
                tip.Feels(outer, 1f);
                tip.Feels(inner, 0.55f);

                Joint stab = Named(hand + " tailplane");
                stab.limit = 12f;
                foreach (var station in s == 0 ? leftStab : rightStab) stab.Feels(station, 1f);
            }

            Joint fin = Named("fin");
            fin.limit = 12f;
            foreach (var station in finStations) fin.Feels(station, 1f);
        }
    }
}
