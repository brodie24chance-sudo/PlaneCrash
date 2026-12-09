using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// The measurements of a jet and the code that turns them into a skeleton. "d" is metres aft of the nose,
    /// as in the Blender builders, so Unity z = noseZ - d. The DC-8, the Comet and the DC-9 are built from this.
    /// </summary>
    public class JetSpec
    {
        public float noseZ;

        // fuselage: top, belly, half width and height of the widest point at each station
        public float[] d, top, belly, half, wide;
        public float split;                                   // the nose is curved in the square root of d up to here
        public float4 fairing;                                // d where the belly fairing starts, is full, starts to go, ends
        public float3 fairShape;                              // its half width, height of its centre, half depth
        public float[] ringAt, sections;                      // ring stations; d where nose and each cabin section end
        public float fuselageMass, fuselageDrag, noseTipY, tailTipY;

        // wing
        public float[] wingX;                                 // spanwise stations
        public Func<float, float> leading, trailing, height, thickness;
        public float wingMass, incidence, aileronGain, flapGain;
        public float2[] flaps, spoilers;
        public float2 aileronIn, aileronOut;
        public float boxX;                                    // how far out the centre section box reaches
        public int middleCut, outerCut;                       // wing stations where it breaks

        // tail
        public float[] stabX, finY;
        public Func<float, float> stabLeading, stabTrailing, stabHeight, finLeading, finTrailing;
        public float stabMass, stabIncidence, elevatorGain, finMass, rudderGain;
        public bool tee;                                      // the tailplane sits on top of the fin

        public JetEngine[] engines;
        public float[] cuts, cutLimits;                       // fuselage breaks (Unity z, nose end first) and their strength
        public float centreSplit, finRoot;                    // z of the centre section break and of the fin's foot
        public bool softTail;                                 // the last break is just behind the wing, so it is no stiffer than most
    }

    public class JetEngine
    {
        public string name;
        public Part group;
        public float3[] hubs;                                 // front, middle, back
        public float[] radii;
        public int2 stations;                                 // wing stations it hangs from, or sits in
        public bool buried;                                   // inside the wing rather than slung below it
        public bool aft;                                      // carried on a stub on the side of the rear fuselage
        public float ringMass, hubMass, limit;
    }

    public partial class Airframe
    {
        public bool buriedEngines;                            // they cannot swing up over the wing when they let go
        public Joint fuelLine;                                // engines on the tail are fed through this break; null otherwise

        Pchip[] jetFront, jetRear;

        float4 JetProfile(JetSpec s, float d)
        {
            if (jetFront == null)
            {
                float[][] columns = { s.top, s.belly, s.half, s.wide };
                int split = Array.IndexOf(s.d, s.split);
                int rear = s.d.Length - split;
                jetFront = new Pchip[4];
                jetRear = new Pchip[4];
                var roots = new float[split + 1];
                for (int i = 0; i <= split; i++) roots[i] = math.sqrt(s.d[i]);
                var aft = new float[rear];
                Array.Copy(s.d, split, aft, 0, rear);
                for (int c = 0; c < 4; c++)
                {
                    var head = new float[split + 1];
                    var tail = new float[rear];
                    Array.Copy(columns[c], 0, head, 0, split + 1);
                    Array.Copy(columns[c], split, tail, 0, rear);
                    jetFront[c] = new Pchip(roots, head, null, 0f);
                    jetRear[c] = new Pchip(aft, tail, 0f);
                }
            }
            float at = d <= s.split ? math.sqrt(math.max(d, 0f)) : d;
            Pchip[] curve = d <= s.split ? jetFront : jetRear;
            return new float4(curve[0].At(at), curve[1].At(at), curve[2].At(at), curve[3].At(at));
        }

        /// <summary>A point on the outer skin, belly fairing and all. Angle -pi/2 is the keel.</summary>
        float3 JetSkin(JetSpec j, float d, float angle)
        {
            float4 p = JetProfile(j, d);
            float s = math.sin(angle);
            float x = p.z * math.cos(angle);
            float rise = s * (s >= 0f ? p.x - p.w : p.w - p.y);

            float amount = math.smoothstep(j.fairing.x, j.fairing.y, d) * (1f - math.smoothstep(j.fairing.z, j.fairing.w, d));
            float r = math.length(new float2(x, rise));
            if (amount > 0f && s < -0.02f && r > 1e-6f)
            {
                float ux = x / r, uy = rise / r, lo = 0f, hi = 10f;
                for (int i = 0; i < 30; i++)
                {
                    float mid = (lo + hi) * .5f;
                    bool inside = math.pow(math.abs(mid * ux / j.fairShape.x), 3f)
                                  + math.pow(math.abs((p.w + mid * uy - j.fairShape.y) / j.fairShape.z), 3f) < 1f;
                    if (inside) lo = mid;
                    else hi = mid;
                }
                const float blend = .3f;
                float h = math.max(blend - math.abs(lo - r), 0f) / blend;
                float grown = r + (math.max(r, lo) + h * h * h * blend / 6f - r) * amount;
                x = ux * grown;
                rise = uy * grown;
            }
            return new float3(x, p.w + rise, j.noseZ - d);
        }

        void BuildJet(JetSpec s)
        {
            JetFuselage(s);
            JetWings(s);
            JetTail(s);
            JetEngines(s);
        }

        void FinishJet(JetSpec s)
        {
            Balance();
            JetJoints(s);
            Dc10Streamline();                 // the same for any of the big jets
        }

        void JetFuselage(JetSpec s)
        {
            float each = s.fuselageMass / (s.ringAt.Length * around);
            float drag = s.fuselageDrag / (s.ringAt.Length * around);
            foreach (float d in s.ringAt)
            {
                int section = 0;
                while (section < s.sections.Length && d >= s.sections[section]) section++;
                var ring = new int[around];
                for (int k = 0; k < around; k++)
                    ring[k] = Node(JetSkin(s, d, 2 * math.PI * k / around), each, (Part)section, 0.05f, drag);
                rings.Add(ring);
                ringZ.Add(s.noseZ - d);
            }
            noseTip = Node(new float3(0, s.noseTipY, s.noseZ), 150f, Part.Nose);
            tailTip = Node(new float3(0, s.tailTipY, s.noseZ - s.d[s.d.Length - 1]), 150f, Part.Tail);
            JoinBarrel();
        }

        void JetWings(JetSpec s)
        {
            float[] xs = s.wingX;
            float[] chordAt = { .05f, .42f, .96f };
            for (int side_ = 0; side_ < 2; side_++)
            {
                float side = side_ == 0 ? -1f : 1f;
                Part group = side_ == 0 ? Part.WingL : Part.WingR;
                var station = new List<int[]>();
                var weights = new float[xs.Length];
                float total = 0;
                for (int i = 0; i < xs.Length; i++)
                {
                    float c = s.trailing(xs[i]) - s.leading(xs[i]);
                    weights[i] = math.max(c * c, 9f);
                    total += weights[i];
                }
                for (int i = 0; i < xs.Length; i++)
                {
                    float x = xs[i];
                    float chord = s.trailing(x) - s.leading(x);
                    float y = s.height(x);
                    float each = s.wingMass * weights[i] / total / 6f;
                    var n = new int[6];   // upper leading, mid, trailing; lower leading, mid, trailing
                    for (int j = 0; j < 3; j++)
                    {
                        float thick = math.max(s.thickness(x) * chord * (j == 1 ? .5f : j == 0 ? .3f : .15f), .18f);
                        float z = s.noseZ - (s.leading(x) + chordAt[j] * chord);
                        n[j] = Node(new float3(side * x, y + thick, z), each, group, 0.04f, 0.016f);
                        n[3 + j] = Node(new float3(side * x, y - thick, z), each, group, 0.04f, 0.016f);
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
                    // long diagonals: without them the solver lets a long wing twist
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
                            if (beam >= 0) rootBeams[side_].Add(beam);
                        }
                        if (i == 0) rootNodes[side_].Add(w);
                    }
                for (int i = 0; i + 1 < station.Count; i++)
                {
                    float mid = (xs[i] + xs[i + 1]) * .5f;
                    bool inner = mid > s.aileronIn.x && mid < s.aileronIn.y, outer = mid > s.aileronOut.x && mid < s.aileronOut.y;
                    var gain = float4.zero;
                    if (inner || outer) gain.x = side < 0 ? s.aileronGain : -s.aileronGain;
                    foreach (float2 f in s.flaps)
                        if (mid > f.x && mid < f.y) gain.w = s.flapGain;
                    float spoil = 0f;
                    foreach (float2 f in s.spoilers)
                        if (mid > f.x && mid < f.y) spoil = 1f;
                    float half = side * (mid > xs[xs.Length - 1] * .36f ? 2f : 1f);      // which wing, for roll spoilers
                    AddPanel(station[i][0], station[i + 1][0], station[i][2], station[i + 1][2], s.incidence, new float3(0, 1, 0), gain, spoil, half, outer ? 1f : 0f);
                }
                if (side_ == 0) leftWing = station;
                else rightWing = station;
            }
            for (int p = 0; p < 6; p++)
                for (int q = 0; q < 6; q++) Join(leftWing[0][p], rightWing[0][q], BeamKind.Spar);

            // the wing carries on through the belly and lifts there too
            AddPanel(leftWing[0][0], rightWing[0][0], leftWing[0][2], rightWing[0][2], s.incidence, new float3(0, 1, 0), float4.zero);

            // balance it just ahead of where the wing lifts (39% of the chord, as the panels push)
            float lift = 0f, area = 0f;
            foreach (Panel p in panels)
            {
                float lead = (pos[p.n.x].z + pos[p.n.y].z) * .5f, trail = (pos[p.n.z].z + pos[p.n.w].z) * .5f;
                lift += p.area * (.625f * lead + .375f * trail);
                area += p.area;
            }
            centreOfGravityZ = lift / area + 0.8f;
        }

        void JetTail(JetSpec s)
        {
            // a tailplane on top of the fin needs the fin there first
            if (s.tee) JetFin(s);
            JetStabilisers(s);
            if (!s.tee) JetFin(s);
        }

        void JetStabilisers(JetSpec s)
        {
            Predicate<int> into = null;
            if (s.tee)
            {
                float low = s.finY[s.finY.Length - 3] - .1f;
                into = i => part[i] == Part.Fin && pos[i].y > low;
            }
            var roots = new List<int[]>();
            for (int side_ = 0; side_ < 2; side_++)
            {
                float side = side_ == 0 ? -1f : 1f;
                var station = new List<int[]>();
                foreach (float x in s.stabX)
                {
                    float leading = s.stabLeading(x), chord = s.stabTrailing(x) - leading;
                    float y = s.stabHeight(x);
                    float half = math.max(chord * .05f, .16f);
                    var n = new int[4];   // upper leading, upper trailing, lower leading, lower trailing
                    for (int j = 0; j < 2; j++)
                    {
                        float z = s.noseZ - (leading + (j == 0 ? .06f : .92f) * chord);
                        n[j] = Node(new float3(side * x, y + half, z), s.stabMass, side_ == 0 ? Part.StabL : Part.StabR, 0.04f, 0.016f);
                        n[2 + j] = Node(new float3(side * x, y - half, z), s.stabMass, side_ == 0 ? Part.StabL : Part.StabR, 0.04f, 0.016f);
                    }
                    station.Add(n);
                }
                if (side_ == 0) leftStab = station;
                else rightStab = station;
                Surface(station, s.stabIncidence, new float3(0, 1, 0), new float4(0, s.elevatorGain, 0, 0), into);
                roots.Add(station[0]);
                if (!s.tee) continue;
                // struts out of sight inside the skin, from half way out back down the fin, or the top would nod
                var below = finStations[finStations.Count - 3];
                for (int i = 2; i <= 3; i++)
                    foreach (int p in station[i])
                        foreach (int q in below) Join(p, q, BeamKind.Spar);
            }
            foreach (int p in roots[0])
                foreach (int q in roots[1]) Join(p, q, BeamKind.Spar);
        }

        void JetFin(JetSpec s)
        {
            var fin = new List<int[]>();
            foreach (float y in s.finY)
            {
                float leading = s.finLeading(y), chord = s.finTrailing(y) - leading;
                float half = math.max(chord * .045f, .16f);
                var n = new int[4];   // right leading, right trailing, left leading, left trailing
                for (int j = 0; j < 2; j++)
                {
                    float z = s.noseZ - (leading + (j == 0 ? .06f : .92f) * chord);
                    n[j] = Node(new float3(half, y, z), s.finMass, Part.Fin, 0.04f, 0.016f);
                    n[2 + j] = Node(new float3(-half, y, z), s.finMass, Part.Fin, 0.04f, 0.016f);
                }
                fin.Add(n);
            }
            Surface(fin, 0f, new float3(1, 0, 0), new float4(0, 0, s.rudderGain, 0));
            finStations = fin;
            if (!s.tee) return;
            // a fin carrying the tailplane has to be far stiffer: long diagonals up it and down into the body
            for (int i = 0; i + 3 < fin.Count; i++)
                foreach (int p in fin[i])
                    foreach (int q in fin[i + 3]) Join(p, q, BeamKind.Spar);
            foreach (int level in new[] { fin.Count / 2, fin.Count - 1 })
                foreach (int p in fin[level])
                    foreach (int f in Nearest(pos[p] - new float3(0, pos[p].y - s.finY[0], 0), 3, IsFuselage)) Join(p, f, BeamKind.Spar);
        }

        void JetEngines(JetSpec s)
        {
            foreach (JetEngine spec in s.engines)
            {
                int start = pos.Count;
                var ringsOfEngine = new List<int[]>();
                var centres = new List<int>();
                for (int r = 0; r < 3; r++)
                {
                    var ring = new int[8];
                    for (int k = 0; k < 8; k++)
                    {
                        float a = 2 * math.PI * k / 8;
                        ring[k] = Node(spec.hubs[r] + new float3(spec.radii[r] * math.cos(a), spec.radii[r] * math.sin(a), 0),
                                       spec.ringMass, spec.group, 0.1f, spec.buried ? 0f : 0.05f);
                    }
                    ringsOfEngine.Add(ring);
                    centres.Add(Node(spec.hubs[r], spec.hubMass, spec.group, 0.1f));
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

                // a pod hangs by its top from the wing; a buried engine is held all round; one on the
                // rear fuselage is held by the side that faces the body
                bool left = spec.group == Part.EngineL || spec.group == Part.EngineL2;
                var anchors = new List<int>();
                if (spec.aft)
                {
                    // stay well behind the fuselage break ahead of them, or the engines would hold the two halves together
                    float front = spec.hubs[0].z - .3f, back = spec.hubs[2].z + .3f;
                    for (int i = 0; i < start; i++)
                        if (IsFuselage(i) && pos[i].x * (left ? -1f : 1f) > .4f && pos[i].z <= front && pos[i].z >= back) anchors.Add(i);
                }
                else
                {
                    var wing = left ? leftWing : rightWing;
                    for (int i = spec.stations.x; i <= spec.stations.y; i++) anchors.AddRange(wing[i]);
                }
                var mounts = new List<int>();
                int[] holds = spec.buried ? new[] { 0, 2, 4, 6 } : !spec.aft ? new[] { 1, 2, 3 } : left ? new[] { 7, 0, 1 } : new[] { 3, 4, 5 };
                foreach (var ring in ringsOfEngine)
                    foreach (int k in holds)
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

        // ------------------------------------------------------------ where it breaks apart
        void JetJoints(JetSpec s)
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
            for (int c = 0; c < s.cuts.Length; c++)
            {
                int r = RingNear(s.cuts[c]);
                bool stiff = c == 0 || (c == s.cuts.Length - 1 && !s.softTail);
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

            if (s.engines[0].aft) fuelLine = joints[joints.Count - 1];     // the break just ahead of the engines

            // the wing box, the toughest part of the airframe
            var box = new HashSet<int>();
            for (int i = 0; i < pos.Count; i++)
                if (IsFuselage(i) || ((part[i] == Part.WingL || part[i] == Part.WingR) && math.abs(pos[i].x) < s.boxX)) box.Add(i);
            int middleRing = RingNear(s.centreSplit);
            var centre = new Joint { name = "centre section", a0 = rings[middleRing - 5], a1 = rings[middleRing - 3], b0 = rings[middleRing + 3], b1 = rings[middleRing + 5], bendLimit = math.radians(30f), brokenLimit = .3f };
            for (int b = 0; b < beams.Count; b++)
            {
                var kind = (BeamKind)beams[b].kind;
                if (kind == BeamKind.Strut || !box.Contains(beams[b].a) || !box.Contains(beams[b].b)) continue;
                float za = pos[beams[b].a].z - 0.7f * math.sin(pos[beams[b].a].y * 2.3f + pos[beams[b].a].x);
                float zb = pos[beams[b].b].z - 0.7f * math.sin(pos[beams[b].b].y * 2.3f + pos[beams[b].b].x);
                if ((za > s.centreSplit - 0.2f) != (zb > s.centreSplit - 0.2f)) centre.beams.Add(b);
            }
            Add(centre);

            int mid = s.middleCut, tip = s.outerCut;
            for (int side = 0; side < 2; side++)
            {
                string hand = side == 0 ? "left" : "right";
                var wing = side == 0 ? leftWing : rightWing;
                var other = side == 0 ? rightWing : leftWing;
                Cut(hand + " wing root", wing, 1, other[0], wing[0], 20f, .22f);
                Cut(hand + " wing middle", wing, mid, wing[mid - 3], wing[mid - 1], 28f, .24f);
                Cut(hand + " wing outer", wing, tip, wing[tip - 3], wing[tip - 1], 24f, .2f);
            }
            Cut("left tailplane", leftStab, 1, rightStab[0], leftStab[0], 22f, .22f);
            Cut("right tailplane", rightStab, 1, leftStab[0], rightStab[0], 22f, .22f);
            // on a T-tail the tailplane leaves with the fin
            var top = new List<int[]>();
            if (s.tee) { top.AddRange(leftStab); top.AddRange(rightStab); }
            Cut("fin", finStations, 1, rings[RingNear(s.finRoot)], finStations[0], 22f, .22f, top);

            for (int e = 0; e < engineMounts.Count; e++)
            {
                var j = new Joint { name = s.engines[e].name, brokenLimit = .25f };
                j.beams.AddRange(engineMounts[e]);
                j.limit = s.engines[e].limit;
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
                var j = new Joint { name = leg.name, brokenLimit = .4f, limit = 6f, needed = 1 };
                j.beams.AddRange(leg.beams);
                j.Feels(leg.wheels, 1f);
                Add(j);
            }
            JetShocks(s);
        }

        /// <summary>How hard a knock each joint survives, in metres per second into the ground.</summary>
        void JetShocks(JetSpec s)
        {
            var fuselage = new List<int>();
            for (int i = 0; i < pos.Count; i++)
                if (IsFuselage(i)) fuselage.Add(i);

            Joint centre = Named("centre section");
            centre.limit = 55f;
            centre.needed = 5;
            centre.Feels(fuselage, 1f);

            int c = 0;
            foreach (var j in joints)
            {
                if (!j.name.StartsWith("fuselage")) continue;
                float z = ringZ[rings.IndexOf(j.a1)];
                j.limit = s.cutLimits[c++];
                j.needed = 5;
                foreach (int i in fuselage)
                {
                    j.feel.Add(i);
                    j.reach.Add(math.clamp(1f - math.abs(pos[i].z - z) * 0.02f, 0.45f, 1f));
                }
                if (c == 1) j.takes = Named("Gear_Nose");        // the nose leg is bolted either side of the first break
            }

            for (int side = 0; side < 2; side++)
            {
                string hand = side == 0 ? "left" : "right";
                var wing = side == 0 ? leftWing : rightWing;
                var inner = new List<int>();
                var outer = new List<int>();
                for (int i = 0; i < wing.Count; i++) (i < s.outerCut ? inner : outer).AddRange(wing[i]);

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

                Joint tipJoint = Named(hand + " wing outer");
                tipJoint.limit = 9f;
                tipJoint.Feels(outer, 1f);
                tipJoint.Feels(inner, 0.55f);

                Joint stab = Named(hand + " tailplane");
                stab.limit = 12f;
                foreach (var station in side == 0 ? leftStab : rightStab) stab.Feels(station, 1f);
            }

            Joint fin = Named("fin");
            fin.limit = 12f;
            foreach (var station in finStations) fin.Feels(station, 1f);
        }
    }
}
