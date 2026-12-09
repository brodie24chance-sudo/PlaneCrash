using System.Collections.Generic;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// The skeleton of a light utility helicopter: a glazed cabin, a thin tail boom, a mast carrying a
    /// four bladed rotor, a turbine buried under the roof and two skids. The rotor blades are not part of the soft
    /// body; they are flown and struck in HeliFlight and drawn in HeliView.
    /// </summary>
    public partial class Airframe
    {
        public const float RotorRadius = 5.2f, TailRotorRadius = 0.82f;

        public bool helicopter;
        public int hubNode = -1, tailHubNode = -1;
        public readonly List<int> mastNodes = new List<int>();
        public float cockpitRight;                     // the pilot sits off to one side

        void BuildHelicopter()
        {
            helicopter = true;
            title = "HELICOPTER";
            model = "heli";
            around = 8;
            totalMass = 2100f;
            maxThrust = idleThrust = 0f;               // the lift comes from the rotor, not out of the engine
            attitudeSpan = 1.5f;
            centreHeight = 1.47f;
            cockpitForward = 2.04f;
            cockpitUp = 0.4f;
            cockpitRight = 0.36f;
            cockpitMin = 2f;
            chaseDistance = 17f;
            barrelHull = 0.8f;
            engineHull = 0.35f;
            engineHullLength = 1.2f;
            engineNames = new[] { "ENGINE" };
            engineTitles = new[] { "Engine and rotor" };
            gaugeOrder = new[] { 0 };
            startThrottle = 0f;
            spoolRate = 1.5f;
            flowIdle = 0.04f;
            flowRange = 0.12f;
            reverseThrust = 0f;
            centreOfGravityZ = 0f;                     // right under the mast, so it hangs level
            balanceArm = 5f;
            stiffness = 0.22f;
            wheelMass = 12f;

            HeliBody();
            HeliTail();
            HeliMast();
            HeliEngine();
            HeliSkids();
            Balance();
            HeliJoints();
            reinforced = new bool[pos.Count];          // nothing here is armoured: the boom is what gives
            tailEnd = tailTip;
        }

        // fuselage stations: how far forward, height of the middle, half width, half height
        static readonly float4[] Hull_ =
        {
            new float4(2.8f, 1.28f, .56f, .52f), new float4(2f, 1.40f, .74f, .74f), new float4(1.1f, 1.46f, .80f, .84f),
            new float4(0f, 1.47f, .80f, .85f), new float4(-.9f, 1.50f, .76f, .82f), new float4(-1.7f, 1.65f, .56f, .62f),
            new float4(-2.5f, 1.76f, .30f, .33f), new float4(-3.5f, 1.82f, .23f, .24f), new float4(-4.4f, 1.86f, .20f, .20f),
            new float4(-5.3f, 1.90f, .18f, .18f), new float4(-6.2f, 1.94f, .16f, .18f)
        };

        void HeliBody()
        {
            for (int r = 0; r < Hull_.Length; r++)
            {
                float4 s = Hull_[r];
                float z = s.x;
                Part section = z > 2.4f ? Part.Nose : z > 1f ? Part.Cabin1 : z > -.4f ? Part.Cabin2 : z > -1.4f ? Part.Cabin3 : z > -2f ? Part.Cabin4 : Part.Tail;
                bool cabin = r < 6;
                float square = cabin ? 2.6f : 2f;
                var ring = new int[around];
                for (int k = 0; k < around; k++)
                {
                    float angle = 2 * math.PI * k / around;
                    float c = math.cos(angle), n = math.sin(angle);
                    var p = new float3(s.z * math.sign(c) * math.pow(math.abs(c), 2f / square), s.y + s.w * math.sign(n) * math.pow(math.abs(n), 2f / square), z);
                    ring[k] = Node(p, cabin ? (r < 2 ? 24f : 20f) : 3.5f, section, 0.05f, 2f / (Hull_.Length * around));
                }
                rings.Add(ring);
                ringZ.Add(z);
            }
            noseTip = Node(new float3(0, 1.12f, 3.35f), 12f, Part.Nose);
            tailTip = Node(new float3(0, 1.98f, -6.75f), 3f, Part.Tail);
            JoinBarrel();

            // the fuel cell is under the rear seats: this is where a fire starts
            rootNodes[0].Add(rings[3][5]);
            rootNodes[0].Add(rings[4][5]);
            rootNodes[1].Add(rings[3][7]);
            rootNodes[1].Add(rings[4][7]);
        }

        void HeliTail()
        {
            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? -1f : 1f;
                var station = new List<int[]>();
                foreach (float x in new[] { .42f, 1.05f })
                {
                    var n = new int[4];      // upper leading, upper trailing, lower leading, lower trailing
                    for (int j = 0; j < 2; j++)
                    {
                        float z = -4.2f - (j == 0 ? .03f : .42f);
                        n[j] = Node(new float3(side * x, 1.92f, z), 2.2f, s == 0 ? Part.StabL : Part.StabR, 0.04f, 0.006f);
                        n[2 + j] = Node(new float3(side * x, 1.82f, z), 2.2f, s == 0 ? Part.StabL : Part.StabR, 0.04f, 0.006f);
                    }
                    station.Add(n);
                }
                if (s == 0) leftStab = station;
                else rightStab = station;
                Surface(station, -.03f, new float3(0, 1, 0), float4.zero);
            }

            var fin = new List<int[]>();
            float[] ys = { 2.25f, 2.7f, 3.15f }, leading = { -5.95f, -6.28f, -6.6f }, chord = { .6f, .5f, .38f };
            for (int i = 0; i < ys.Length; i++)
            {
                var n = new int[4];          // right leading, right trailing, left leading, left trailing
                for (int j = 0; j < 2; j++)
                {
                    float z = leading[i] - (j == 0 ? .04f : .92f) * chord[i];
                    n[j] = Node(new float3(.08f, ys[i], z), 2.5f, Part.Fin, 0.04f, 0.01f);
                    n[2 + j] = Node(new float3(-.08f, ys[i], z), 2.5f, Part.Fin, 0.04f, 0.01f);
                }
                fin.Add(n);
            }
            Surface(fin, 0f, new float3(1, 0, 0), float4.zero);
            finStations = fin;

            tailHubNode = Node(new float3(-.36f, 2.35f, -6.5f), 7f, Part.Fin, 0.05f);
            foreach (int n in fin[0]) Join(tailHubNode, n, BeamKind.Spar);
            foreach (int n in fin[1]) Join(tailHubNode, n, BeamKind.Spar);
            foreach (int n in Nearest(pos[tailHubNode], 5, IsFuselage)) Join(tailHubNode, n, BeamKind.Mount);
        }

        void HeliMast()
        {
            for (int i = 0; i < 4; i++)
                mastNodes.Add(Node(new float3((i & 1) == 0 ? -.3f : .3f, 2.27f, (i & 2) == 0 ? .38f : -.38f), 22f, Part.Rotor, 0.05f, 0.01f));
            hubNode = Node(new float3(0, 2.68f, 0), 60f, Part.Rotor, 0.1f, 0.05f);
            for (int i = 0; i < 4; i++)
            {
                for (int j = i + 1; j < 4; j++) Join(mastNodes[i], mastNodes[j], BeamKind.Spar);
                Join(hubNode, mastNodes[i], BeamKind.Spar);
                foreach (int n in Nearest(pos[mastNodes[i]], 7, IsFuselage)) Join(mastNodes[i], n, BeamKind.Mount);
            }
            mastNodes.Add(hubNode);
        }

        void HeliEngine()
        {
            int start = pos.Count;
            float[] zs = { -.62f, -1.45f };
            var made = new List<int[]>();
            var centres = new int[2];
            for (int r = 0; r < 2; r++)
            {
                var ring = new int[4];
                for (int k = 0; k < 4; k++)
                {
                    float a = 2 * math.PI * (k + .5f) / 4;
                    ring[k] = Node(new float3(.28f * math.cos(a), 2f + .2f * math.sin(a), zs[r]), 13f, Part.EngineL, 0.05f, 0.01f);
                }
                made.Add(ring);
                centres[r] = Node(new float3(0, 2f, zs[r]), 24f, Part.EngineL, 0.05f);
            }
            for (int r = 0; r < 2; r++)
                for (int k = 0; k < 4; k++)
                {
                    Join(made[r][k], made[r][(k + 1) % 4], BeamKind.Spar);
                    Join(made[r][k], made[r][(k + 2) % 4], BeamKind.Spar);
                    Join(made[r][k], centres[r], BeamKind.Spar);
                    if (r > 0) continue;
                    Join(made[0][k], made[1][k], BeamKind.Spar);
                    Join(made[0][k], made[1][(k + 1) % 4], BeamKind.Spar);
                    Join(made[0][(k + 1) % 4], made[1][k], BeamKind.Spar);
                    Join(made[0][k], centres[1], BeamKind.Spar);
                    Join(centres[0], made[1][k], BeamKind.Spar);
                }
            Join(centres[0], centres[1], BeamKind.Spar);
            engines.Add(new EngineSpec { start = start, count = pos.Count - start, front = centres[0], back = centres[1] });

            var mounts = new List<int>();
            foreach (var ring in made)
                for (int k = 0; k < 4; k++)
                    foreach (int n in Nearest(pos[ring[k]], 3, IsFuselage))
                    {
                        int beam = Join(ring[k], n, BeamKind.Pylon);
                        if (beam >= 0) mounts.Add(beam);
                    }
            engineMounts.Add(mounts);
        }

        /// <summary>Each skid is a gear leg that never folds, on points that slide and dig in rather than roll.</summary>
        void HeliSkids()
        {
            float[] zs = { 1.95f, .95f, -.35f, -1.35f };
            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? -1f : 1f;
                var leg = new GearLeg
                {
                    name = s == 0 ? "Gear_Skid_L" : "Gear_Skid_R", hinge = new float3(side * .7f, .65f, .2f), axis = new float3(1, 0, 0),
                    wheels = new int[zs.Length]
                };
                float3[] points =
                {
                    new float3(side * .55f, .7f, 1.1f), new float3(side * .55f, .7f, -.9f), new float3(side * .3f, .65f, 0f),
                    new float3(side * .8f, 1.15f, 1.1f), new float3(side * .8f, 1.15f, -.9f), new float3(-side * .5f, .7f, 0f)
                };
                var anchors = new List<int>();
                foreach (var p in points)
                    foreach (int n in Nearest(p, 1, IsFuselage))
                        if (!anchors.Contains(n)) anchors.Add(n);
                for (int w = 0; w < zs.Length; w++)
                {
                    var at = new float3(side * 1.08f, .09f, zs[w]);
                    leg.wheels[w] = Node(at, wheelMass, Part.Gear, .09f, .02f, 0, false);
                    leg.restWheelMid += at / zs.Length;
                }
                for (int w = 0; w < zs.Length; w++)
                    foreach (int n in anchors)
                    {
                        int beam = Join(leg.wheels[w], n, BeamKind.Strut);
                        if (beam < 0) continue;
                        leg.beams.Add(beam);
                        leg.anchors.Add(pos[n]);
                        leg.anchorNodes.Add(n);
                        leg.beamWheel.Add(w);
                    }
                for (int w = 0; w < zs.Length; w++)
                    for (int v = w + 1; v < zs.Length; v++) Join(leg.wheels[w], leg.wheels[v], BeamKind.Axle);
                gear.Add(leg);
            }
        }

        // ------------------------------------------------------------ where it breaks apart
        void HeliJoints()
        {
            var ringOf = new Dictionary<int, int> { { noseTip, 0 }, { tailTip, rings.Count - 1 } };
            var aroundOf = new Dictionary<int, int>();
            for (int r = 0; r < rings.Count; r++)
                for (int k = 0; k < around; k++)
                {
                    ringOf[rings[r][k]] = r;
                    aroundOf[rings[r][k]] = k;
                }
            var fuselage = new List<int>();
            for (int i = 0; i < pos.Count; i++)
                if (IsFuselage(i)) fuselage.Add(i);

            int[] jag = { 0, 0, 1, 0, 0, -1, 0, 0 };
            void Barrel(string name, int r, float bend, float limit, int c)
            {
                var j = new Joint { name = name, a0 = rings[r - 1], a1 = rings[r], b0 = rings[r + 1], b1 = rings[r + 2], bendLimit = math.radians(bend), brokenLimit = .25f };
                for (int b = 0; b < beams.Count; b++)
                {
                    if (!ringOf.TryGetValue(beams[b].a, out int ra) || !ringOf.TryGetValue(beams[b].b, out int rb)) continue;
                    int ka = aroundOf.TryGetValue(beams[b].a, out int x) ? x : 0;
                    int kb = aroundOf.TryGetValue(beams[b].b, out int y) ? y : 0;
                    if ((ra <= r + jag[(ka + c) % around]) != (rb <= r + jag[(kb + c) % around])) j.beams.Add(b);
                }
                j.limit = limit;
                j.needed = 4;
                float at = (ringZ[r] + ringZ[r + 1]) * .5f;
                foreach (int i in fuselage)
                {
                    j.feel.Add(i);
                    j.reach.Add(math.clamp(1f - math.abs(pos[i].z - at) * 0.07f, 0.5f, 1f));
                }
                Add(j);
            }
            // the cabin ones are named as airliner cabin breaks are, so seats and papers come out of them
            Barrel("fuselage 1.55", 1, 24f, 21f, 0);
            Barrel("fuselage -0.45", 3, 30f, 27f, 3);
            Barrel("boom", 5, 16f, 12f, 5);
            Barrel("boom end", 8, 18f, 15f, 2);

            // anything bolted on: every beam between it and the rest
            Joint Bolted(string name, System.Predicate<int> own, float limit, int needed, float broken)
            {
                var j = new Joint { name = name, brokenLimit = broken, limit = limit, needed = needed };
                var nodes = new List<int>();
                for (int i = 0; i < pos.Count; i++)
                    if (own(i)) nodes.Add(i);
                for (int b = 0; b < beams.Count; b++)
                    if (own(beams[b].a) != own(beams[b].b)) j.beams.Add(b);
                j.Feels(nodes, 1f);
                Add(j);
                return j;
            }
            Bolted("mast", i => part[i] == Part.Rotor, 18f, 2, .3f).Feels(fuselage, 0.6f);
            Bolted("left tailplane", i => part[i] == Part.StabL, 10f, 2, .25f);
            Bolted("right tailplane", i => part[i] == Part.StabR, 10f, 2, .25f);
            Bolted("fin", i => part[i] == Part.Fin, 11f, 3, .25f);

            var engine = new Joint { name = "left engine", brokenLimit = .25f, limit = 15f, needed = 3 };
            engine.beams.AddRange(engineMounts[0]);
            for (int i = engines[0].start; i < engines[0].start + engines[0].count; i++)
            {
                engine.feel.Add(i);
                engine.reach.Add(1f);
            }
            Add(engine);
            engineJoints.Add(engine);

            foreach (var leg in gear)
            {
                var j = new Joint { name = leg.name, brokenLimit = .4f, limit = 8f, needed = 1 };
                j.beams.AddRange(leg.beams);
                j.Feels(leg.wheels, 1f);
                Add(j);
            }
        }
    }
}
