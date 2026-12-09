using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace PlaneCrash
{
    // Unity axes: +Z nose, +Y up, +X right wing. The aircraft's left side is -X.

    public enum Part { Nose, Cabin1, Cabin2, Cabin3, Cabin4, Tail, WingL, WingR, StabL, StabR, Fin, EngineL, EngineR, EngineC, EngineL2, EngineR2, Gear, Rotor }

    public enum PlaneType { Airliner, Dc10, Dc8, Comet, Dc9, Helicopter }

    public enum BeamKind { Frame, Brace, Seam, Spar, Mount, Pylon, Strut, Axle }

    public struct Beam
    {
        public int a, b;
        public float rest, rest0, compliance, damping, yield, snap;
        public int broken;
        public int kind;
        public int tough;      // 1 = nothing in a crash breaks it (the tail section)
    }

    public struct NodeInfo
    {
        public float radius;   // ground contact radius
        public float drag;     // drag area, m^2
        public int wheel;      // 1 = rolls, 2 = rolls and steers
        public int solid;      // 1 = takes part in node/node collision
    }

    public struct Panel
    {
        public int4 n;         // leading inner, leading outer, trailing inner, trailing outer
        public float area, incidence, sign, restSpan;
        public float lead;     // share of the force on each leading node (the trailing ones get the rest of a half)
        public float4 gain;    // radians of angle of attack per unit aileron, elevator, rudder; flaps add the same lift without nearing the stall
        public float spoil;    // share of this panel's lift a raised spoiler takes away
        public float wing;     // slatted wing panels only: -1/-2 left inboard/outboard, 1/2 right; 0 otherwise
        public float locked;   // 1 = its aileron stays in neutral until the slats are out
        public float flapJam, spoilJam;   // jammed at this position plus 1; 0 = follows the lever
    }

    public struct EngineSpec
    {
        public int start, count, front, back;
    }

    public class GearLeg
    {
        public string name;
        public int[] wheels;
        public readonly List<int> beams = new List<int>();
        public readonly List<float3> anchors = new List<float3>();   // rest position of the far end of each beam
        public readonly List<int> anchorNodes = new List<int>();
        public readonly List<int> beamWheel = new List<int>();       // which wheel node each beam holds
        public float3 hinge, axis;
        public float upAngle;                                        // radians about axis to retract
        public float3 slide;                                         // how far the whole leg shifts as it goes up
        public float3 restWheelMid;
    }

    /// <summary>
    /// A place the airframe is built to come apart. Once enough of it has failed, or it bends too far,
    /// the rest tears through.
    /// </summary>
    public class Joint
    {
        public string name;
        public readonly List<int> beams = new List<int>();
        public int[] a0, a1, b0, b1;          // two directions, one either side, for the bend angle
        public float bendLimit, brokenLimit;
        public bool torn;
        public bool armoured;                 // a crash cannot part it, only the failures menu
        public float rate = 14f;              // how fast it rips once started
        // ground impact that parts it: these nodes (scaled by reach) meeting the ground faster than limit, m/s
        public readonly List<int> feel = new List<int>();
        public readonly List<float> reach = new List<float>();
        public float limit;
        public int needed = 3;
        public Joint takes;                   // another joint that goes with this one

        public void Feels(IEnumerable<int> nodes, float scale)
        {
            foreach (int n in nodes)
            {
                feel.Add(n);
                reach.Add(scale);
            }
        }    }

    /// <summary>Monotone cubic spline, same one the Blender model was drawn with.</summary>
    class Pchip
    {
        readonly float[] x, y, m;

        public Pchip(float[] xs, float[] ys, float? m0 = null, float? m1 = null)
        {
            x = xs;
            y = ys;
            int n = xs.Length;
            var d = new float[n - 1];
            var h = new float[n - 1];
            for (int i = 0; i < n - 1; i++)
            {
                h[i] = xs[i + 1] - xs[i];
                d[i] = (ys[i + 1] - ys[i]) / h[i];
            }
            m = new float[n];
            for (int i = 1; i < n - 1; i++)
            {
                if (d[i - 1] * d[i] <= 0) continue;
                float w1 = 2 * h[i] + h[i - 1], w2 = h[i] + 2 * h[i - 1];
                m[i] = (w1 + w2) / (w1 / d[i - 1] + w2 / d[i]);
            }
            m[0] = m0 ?? d[0];
            m[n - 1] = m1 ?? d[n - 2];
        }

        public float At(float v)
        {
            v = math.clamp(v, x[0], x[x.Length - 1]);
            int i = 0;
            while (i < x.Length - 2 && v >= x[i + 1]) i++;
            float h = x[i + 1] - x[i], t = (v - x[i]) / h, t2 = t * t, t3 = t2 * t;
            return (2 * t3 - 3 * t2 + 1) * y[i] + (t3 - 2 * t2 + t) * h * m[i] + (-2 * t3 + 3 * t2) * y[i + 1] + (t3 - t2) * h * m[i + 1];
        }
    }

    /// <summary>A plane's node-and-beam skeleton, laid out from the same dimensions as its Blender model.</summary>
    public partial class Airframe
    {
        // what differs from one plane to another; these are the airliner's, the others overwrite them
        public PlaneType type;
        public string title = "AIRLINER";
        public string model = "airliner";                  // Resources/Plane/<model>.bytes
        public int around = 12;                            // nodes round each fuselage ring
        public float totalMass = 64000f;
        public float maxThrust = 125000f, idleThrust = 6000f;
        public float attitudeSpan = 7.2f;                  // rings this far fore and aft give the pitch and heading
        public float centreHeight = 4f;                    // middle ring's centre above the ground line
        public float legFrom = 0f, legTo = 1f;             // part of the gear cycle the legs move in; doors use the rest
        public float cockpitForward = 18.6f, cockpitUp = 0.9f, cockpitMin = 16f, chaseDistance = 54f;
        public float barrelHull = 2f, engineHull = 1.2f, engineHullLength = 6f;
        public float flipScale = 1f;                       // size of the arc a departing engine takes over the wing
        public string[] engineNames = { "ENGINE 1", "ENGINE 2" };       // on the gauges
        public string[] engineTitles = { "Left engine", "Right engine" };  // in the failures menu
        public int[] gaugeOrder = { 0, 1 };                // gauges left to right, as the engines sit
        public int hydraulicEngine = -1;                   // losing this engine cuts every hydraulic line
        public bool slats;                                 // hydraulically held leading edge slats
        public bool twoAilerons;                           // an inner and an outer one on each wing
        public float iasScale = 1f;                        // indicated over true, so the dial matches the real numbers
        public string[] flapNames = { "0", "1", "2", "3" };
        public float flapRate = 0.22f, spoolRate = 0.9f;
        public float lapseFloor = 1f, lapseRise = 0f;      // how thrust falls away with speed (conventional only)
        public float reverseThrust = 0.3f;                 // of full thrust; 0 where there are no reversers
        public float startThrottle = 0.4f, takeoffTrim = 0.1f;
        public float stallAt;                              // wing's stalling angle in radians; 0 = the usual one
        public float intakeLimit;                          // angle of attack past which buried intakes starve; 0 = never
        public float flowIdle = 0.35f, flowRange = 3.9f;   // fuel flow gauge, tonnes an hour
        float centreOfGravityZ = 0.6f, balanceArm = 19f, stiffness = 1f, wheelMass = 520f;

        public static bool IsEngine(Part p) => p >= Part.EngineL && p <= Part.EngineR2;

        static bool Marked(string name, string mark) => name.EndsWith("_" + mark) || name.Contains("_" + mark + "_");

        /// <summary>
        /// Which engine a model part belongs to, from its name: _L or _R, plus _O for the outboard pair of
        /// four, or _C for a tail engine. 0 left, 1 right, 2 tail or left outboard, 3 right outboard.
        /// </summary>
        public static int EngineOf(string name) =>
            Marked(name, "C") ? 2 : (Marked(name, "L") ? 0 : 1) + (Marked(name, "O") ? 2 : 0);

        public static Part EnginePartOf(string name)
        {
            if (Marked(name, "C")) return Part.EngineC;
            bool left = Marked(name, "L");
            if (Marked(name, "O")) return left ? Part.EngineL2 : Part.EngineR2;
            return left ? Part.EngineL : Part.EngineR;
        }

        /// <summary>-1 for an engine on the left, 1 on the right, 0 in the tail.</summary>
        public int EngineSide(int engine)
        {
            Part p = part[engines[engine].start];
            return p == Part.EngineC ? 0 : p == Part.EngineL || p == Part.EngineL2 ? -1 : 1;
        }

        public static PlaneType Next(PlaneType type) => (PlaneType)(((int)type + 1) % Enum.GetValues(typeof(PlaneType)).Length);

        public static string CallName(PlaneType type) => type == PlaneType.Helicopter ? "helicopter" : type == PlaneType.Dc10 ? "DC-10" : type == PlaneType.Dc8 ? "DC-8" : type == PlaneType.Comet ? "Comet" : type == PlaneType.Dc9 ? "DC-9" : "airliner";

        /// <summary>The nose-up angle that holds roughly level flight where each one starts.</summary>
        public static float StartPitch(PlaneType type) => type == PlaneType.Helicopter ? 0f : type == PlaneType.Dc10 ? 2.6f : type == PlaneType.Dc8 ? 2.4f : type == PlaneType.Comet ? 1.5f : type == PlaneType.Dc9 ? 2.4f : 5.4f;

        /// <summary>How far round its swing each gear leg is, from where the gear lever has got to.</summary>
        public float LegUp(float gearUp) => math.smoothstep(legFrom, legTo, gearUp);

        public readonly List<float3> pos = new List<float3>();
        public readonly List<float> mass = new List<float>();
        public readonly List<NodeInfo> info = new List<NodeInfo>();
        public readonly List<Part> part = new List<Part>();
        public readonly List<Beam> beams = new List<Beam>();
        public readonly List<Panel> panels = new List<Panel>();
        public readonly List<EngineSpec> engines = new List<EngineSpec>();
        public readonly List<List<int>> engineMounts = new List<List<int>>();
        public readonly List<Joint> engineJoints = new List<Joint>();
        public readonly List<GearLeg> gear = new List<GearLeg>();
        public readonly List<int[]> rings = new List<int[]>();        // fuselage rings, nose to tail
        public readonly List<float> ringZ = new List<float>();
        public readonly List<List<int>> seams = new List<List<int>>(); // beams joining ring i to ring i+1
        public readonly List<int>[] rootBeams = { new List<int>(), new List<int>() };   // left, right wing
        public readonly List<int>[] rootNodes = { new List<int>(), new List<int>() };
        public int noseTip, tailTip;
        public bool conventional;      // hydraulic controls and a trim, instead of fly-by-wire
        public float[] looseDrag;      // drag area of each node once torn off the body; null if it never changes
        public readonly List<Joint> joints = new List<Joint>();
        List<int[]> leftStab, rightStab, finStations;

        readonly HashSet<long> joined = new HashSet<long>();

        // ------------------------------------------------------------ fuselage shape
        static readonly float[] NoseS = Array.ConvertAll(new[] { 0f, .15f, .5f, 1f, 1.9f, 2.5f, 3.1f, 4f, 5f, 6.5f }, v => math.sqrt(v));
        static readonly Pchip[] NoseCurves =
        {
            new Pchip(NoseS, new[] { 3.45f, 3.83f, 4.16f, 4.46f, 4.86f, 5.24f, 5.57f, 5.82f, 5.95f, 6f }, null, 0),
            new Pchip(NoseS, new[] { 3.45f, 3.07f, 2.78f, 2.55f, 2.30f, 2.20f, 2.12f, 2.07f, 2.05f, 2.05f }, null, 0),
            new Pchip(NoseS, new[] { 0f, .40f, .74f, 1.04f, 1.43f, 1.60f, 1.72f, 1.83f, 1.88f, 1.90f }, null, 0),
            new Pchip(NoseS, new[] { 3.45f, 3.46f, 3.50f, 3.57f, 3.72f, 3.81f, 3.89f, 3.96f, 3.99f, 4f }, null, 0)
        };
        static readonly float[] TailY = { 6.5f, 8.5f, 10.5f, 12.5f, 14.5f, 16.5f, 17.8f, 18.6f };
        static readonly Pchip[] TailCurves =
        {
            new Pchip(TailY, new[] { 6f, 6f, 5.98f, 5.93f, 5.86f, 5.74f, 5.62f, 5.50f }, 0),
            new Pchip(TailY, new[] { 2.05f, 2.22f, 2.72f, 3.40f, 4.10f, 4.75f, 5.05f, 5.20f }, 0),
            new Pchip(TailY, new[] { 1.9f, 1.85f, 1.65f, 1.35f, .98f, .58f, .34f, .17f }, 0),
            new Pchip(TailY, new[] { 4f, 4.08f, 4.32f, 4.65f, 4.95f, 5.22f, 5.34f, 5.35f }, 0)
        };

        /// <summary>top, belly, half width, height of the widest point at station z.</summary>
        public static float4 Profile(float z)
        {
            float y = -z;
            if (y < -11.5f)
            {
                float s = math.sqrt(math.max(y + 18f, 0f));
                return new float4(NoseCurves[0].At(s), NoseCurves[1].At(s), NoseCurves[2].At(s), NoseCurves[3].At(s));
            }
            if (y > 6.5f) return new float4(TailCurves[0].At(y), TailCurves[1].At(y), TailCurves[2].At(y), TailCurves[3].At(y));
            return new float4(6f, 2.05f, 1.9f, 4f);
        }

        public static float3 Skin(float z, float angle)
        {
            float4 p = Profile(z);
            float s = math.sin(angle);
            return new float3(p.z * math.cos(angle), p.w + s * (s >= 0 ? p.x - p.w : p.w - p.y), z);
        }

        public static Part SectionAt(float z)
        {
            if (z > 12.5f) return Part.Nose;
            if (z > 7f) return Part.Cabin1;
            if (z > 1f) return Part.Cabin2;
            if (z > -5f) return Part.Cabin3;
            if (z > -10.5f) return Part.Cabin4;
            return Part.Tail;
        }

        static float Lerp(float x, float[] xs, float[] v)
        {
            if (x <= xs[0]) return v[0];
            for (int i = 1; i < xs.Length; i++)
                if (x <= xs[i]) return math.lerp(v[i - 1], v[i], (x - xs[i - 1]) / (xs[i] - xs[i - 1]));
            return v[v.Length - 1];
        }

        // ------------------------------------------------------------ building blocks
        int Node(float3 p, float m, Part group, float radius = 0.05f, float drag = 0f, int wheel = 0, bool solid = true)
        {
            pos.Add(p);
            mass.Add(m);
            part.Add(group);
            info.Add(new NodeInfo { radius = radius, drag = drag, wheel = wheel, solid = solid ? 1 : 0 });
            return pos.Count - 1;
        }

        int Join(int a, int b, BeamKind kind)
        {
            long key = ((long)math.min(a, b) << 32) | (uint)math.max(a, b);
            if (a == b || !joined.Add(key)) return -1;
            float k, d, y, s;
            switch (kind)
            {
                case BeamKind.Frame: k = 1.2e7f; d = 3e4f; y = .008f; s = .15f; break;
                case BeamKind.Brace: k = 7.2e6f; d = 2e4f; y = .0096f; s = .17f; break;
                case BeamKind.Seam: k = 1.2e7f; d = 3e4f; y = .008f; s = .049f; break;
                case BeamKind.Spar: k = 1.1e8f; d = 9e4f; y = .022f; s = .15f; break;
                case BeamKind.Mount: k = 9e7f; d = 5e4f; y = .02f; s = .075f; break;
                case BeamKind.Pylon: k = 6e7f; d = 5e4f; y = .015f; s = .055f; break;
                case BeamKind.Strut: k = 1.8e6f; d = 6e4f; y = .13f; s = .36f; break;
                default: k = 3e7f; d = 3e4f; y = .05f; s = .25f; break;
            }
            k *= stiffness;
            d *= stiffness;
            float len = math.distance(pos[a], pos[b]);
            beams.Add(new Beam { a = a, b = b, rest = len, rest0 = len, compliance = 1f / k, damping = d, yield = y, snap = s, kind = (int)kind });
            return beams.Count - 1;
        }

        List<int> Nearest(float3 p, int count, Predicate<int> allowed, float maxDistance = 1e9f)
        {
            var found = new List<(float, int)>();
            for (int i = 0; i < pos.Count; i++)
            {
                if (!allowed(i)) continue;
                float d = math.distance(pos[i], p);
                if (d <= maxDistance) found.Add((d, i));
            }
            found.Sort((x, y) => x.Item1.CompareTo(y.Item1));
            var result = new List<int>();
            for (int i = 0; i < found.Count && i < count; i++) result.Add(found[i].Item2);
            return result;
        }

        bool IsFuselage(int i) => part[i] <= Part.Tail;

        public static Airframe Build(PlaneType type = PlaneType.Airliner)
        {
            var a = new Airframe { type = type };
            if (type == PlaneType.Helicopter)
            {
                a.BuildHelicopter();
                return a;
            }
            if (type == PlaneType.Dc10) a.BuildDc10();
            else if (type == PlaneType.Dc8) a.BuildDc8();
            else if (type == PlaneType.Comet) a.BuildComet();
            else if (type == PlaneType.Dc9) a.BuildDc9();
            else
            {
                a.Fuselage();
                a.Wings();
                a.Tailplanes();
                a.Engines();
                a.LandingGear();
                a.Balance();
                a.Joints();
            }
            a.ReinforceTail();
            return a;
        }

        void Fuselage()
        {
            float[] stations =
            {
                17.45f, 16.6f, 15.6f, 14.4f, 13.2f, 12f, 10.8f, 9.6f, 8.4f, 7.2f, 6f, 4.8f, 3.6f, 2.4f, 1.2f, 0f,
                -1.2f, -2.4f, -3.6f, -4.8f, -6f, -7.2f, -8.4f, -9.6f, -10.8f, -12f, -13.2f, -14.4f, -15.6f, -16.8f, -18f
            };
            float each = 29000f / (stations.Length * around);
            float drag = 2.4f / (stations.Length * around);
            foreach (float z in stations)
            {
                var ring = new int[around];
                Part section = SectionAt(z);
                for (int k = 0; k < around; k++)
                    ring[k] = Node(Skin(z, 2 * math.PI * k / around), each, section, 0.05f, drag);
                rings.Add(ring);
                ringZ.Add(z);
            }
            noseTip = Node(new float3(0, 3.45f, 17.97f), 90f, Part.Nose);
            tailTip = Node(new float3(0, 5.35f, -18.55f), 90f, Part.Tail);
            JoinBarrel();
        }

        /// <summary>The beams round and along the fuselage rings.</summary>
        void JoinBarrel()
        {
            for (int r = 0; r < rings.Count; r++)
            {
                var ring = rings[r];
                for (int k = 0; k < around; k++)
                {
                    Join(ring[k], ring[(k + 1) % around], BeamKind.Frame);
                    Join(ring[k], ring[(k + around / 3) % around], BeamKind.Brace);
                    if (k < around / 2) Join(ring[k], ring[k + around / 2], BeamKind.Brace);
                }
            }
            for (int r = 0; r + 1 < rings.Count; r++)
            {
                var near = rings[r];
                var far = rings[r + 1];
                bool seam = false;      // where it parts is decided by the joints, so that tears can be ragged
                var list = new List<int>();
                for (int k = 0; k < around; k++)
                {
                    int n = (k + 1) % around;
                    list.Add(Join(near[k], far[k], seam ? BeamKind.Seam : BeamKind.Frame));
                    list.Add(Join(near[k], far[n], seam ? BeamKind.Seam : BeamKind.Brace));
                    list.Add(Join(near[n], far[k], seam ? BeamKind.Seam : BeamKind.Brace));
                }
                if (r + 2 < rings.Count)
                    for (int k = 0; k < around; k++)
                        list.Add(Join(near[k], rings[r + 2][k], seam ? BeamKind.Seam : BeamKind.Frame));
                seams.Add(list);
            }
            for (int r = 0; r < 2; r++)
                for (int k = 0; k < around; k++)
                {
                    Join(noseTip, rings[r][k], BeamKind.Frame);
                    Join(tailTip, rings[rings.Count - 1 - r][k], BeamKind.Frame);
                }
        }

        void Wings()
        {
            // the wingtip fence has no nodes of its own: a tiny cluster on long, nearly parallel beams only flaps itself apart
            float[] xs = { 1.35f, 2.6f, 4.1f, 5.75f, 7.4f, 9f, 10.8f, 12.6f, 14.4f, 16f, 17.3f };
            float[] chordAt = { .05f, .42f, .96f };
            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? -1f : 1f;
                Part group = s == 0 ? Part.WingL : Part.WingR;
                var station = new List<int[]>();
                var leading = new List<float>();
                float total = 0;
                var weights = new float[xs.Length];
                for (int i = 0; i < xs.Length; i++)
                {
                    float x = xs[i];
                    float c = Lerp(x, new[] { 1.2f, 1.7f, 6.5f, 17.2f }, new[] { 6.66f, 6.4f, 3.95f, 1.55f });
                    weights[i] = math.max(c * c, 6f);
                    total += weights[i];
                }
                for (int i = 0; i < xs.Length; i++)
                {
                    float x = xs[i];
                    float lez = -Lerp(x, new[] { 1.2f, 1.7f, 17.2f }, new[] { -4.46f, -4.2f, 3.86f });
                    float chord = Lerp(x, new[] { 1.2f, 1.7f, 6.5f, 17.2f }, new[] { 6.66f, 6.4f, 3.95f, 1.55f });
                    float y = 2.85f + (x - 1.7f) * .09f;
                    float th = Lerp(x, new[] { 1.7f, 6.5f, 17.2f }, new[] { .14f, .115f, .10f });
                    float each = 8200f * weights[i] / total / 6f;
                    var n = new int[6];   // upper leading, mid, trailing; lower leading, mid, trailing
                    for (int j = 0; j < 3; j++)
                    {
                        float half = math.max(th * chord * (j == 1 ? .5f : j == 0 ? .3f : .15f), .17f);
                        float z = lez - chordAt[j] * chord;
                        n[j] = Node(new float3(side * x, y + half, z), each, group, 0.04f, 0.01f);
                        n[3 + j] = Node(new float3(side * x, y - half, z), each, group, 0.04f, 0.01f);
                    }
                    station.Add(n);
                    leading.Add(lez);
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
                    // Long diagonals across the box. Short ones alone leave the outer wing free to twist,
                    // because the solver cannot carry stiffness station by station out to the tip.
                    if (i + 3 < station.Count)
                        foreach (var (a, b) in new[] { (0, 2), (2, 0), (3, 5), (5, 3), (0, 0), (2, 2) })
                            Join(station[i][a], station[i + 3][b], BeamKind.Spar);
                }
                // root joint into the fuselage
                for (int i = 0; i < 2; i++)
                    foreach (int w in station[i])
                    {
                        foreach (int f in Nearest(pos[w], i == 0 ? 10 : 5, IsFuselage))
                        {
                            int beam = Join(w, f, BeamKind.Mount);
                            if (beam >= 0) rootBeams[s].Add(beam);
                        }
                        if (i == 0) rootNodes[s].Add(w);
                    }
                // lifting panels
                for (int i = 0; i + 1 < station.Count; i++)
                {
                    float mid = (xs[i] + xs[i + 1]) * .5f;
                    var gain = float4.zero;
                    // the roll force is spread well inboard: all of it out at the tip twisted the wing like a giant aileron
                    if (mid > 5.5f && mid < 16.8f) gain.x = side < 0 ? .095f : -.095f;
                    if (mid > 2f && mid < 12.6f) gain.w = .32f;
                    AddPanel(station[i][0], station[i + 1][0], station[i][2], station[i + 1][2], .052f, new float3(0, 1, 0), gain);
                }
                if (s == 0) leftWing = station;
                else rightWing = station;
            }
            for (int p = 0; p < 6; p++)
                for (int q = 0; q < 6; q++) Join(leftWing[0][p], rightWing[0][q], BeamKind.Spar);
        }

        List<int[]> leftWing, rightWing;

        void AddPanel(int li, int lo, int ti, int to, float incidence, float3 up, float4 gain, float spoil = 0f, float wing = 0f, float locked = 0f)
        {
            float3 chord = (pos[li] + pos[lo]) * .5f - (pos[ti] + pos[to]) * .5f;
            float3 span = (pos[lo] + pos[to]) * .5f - (pos[li] + pos[ti]) * .5f;
            float3 n = math.cross(chord, span);
            float area = math.length(n);
            if (area < 0.05f) return;
            panels.Add(new Panel
            {
                n = new int4(li, lo, ti, to), area = area, incidence = incidence,
                sign = math.dot(n, up) >= 0 ? 1f : -1f, restSpan = math.length(span), gain = gain, lead = .3125f, spoil = spoil, wing = wing, locked = locked
            });
        }

        void Surface(List<int[]> station, float incidence, float3 up, float4 gain, Predicate<int> into = null)
        {
            for (int i = 0; i < station.Count; i++)
            {
                for (int p = 0; p < 4; p++)
                    for (int q = p + 1; q < 4; q++) Join(station[i][p], station[i][q], BeamKind.Spar);
                if (i + 1 < station.Count)
                {
                    for (int p = 0; p < 4; p++)
                        for (int q = 0; q < 4; q++) Join(station[i][p], station[i + 1][q], BeamKind.Spar);
                    AddPanel(station[i][0], station[i + 1][0], station[i][1], station[i + 1][1], incidence, up, gain);
                }
                if (i + 2 < station.Count)
                    for (int p = 0; p < 4; p++) Join(station[i][p], station[i + 2][p], BeamKind.Spar);
            }
            for (int i = 0; i < 2; i++)
                foreach (int w in station[i])
                    foreach (int f in Nearest(pos[w], i == 0 ? 10 : 4, into ?? IsFuselage)) Join(w, f, BeamKind.Mount);
        }

        void Tailplanes()
        {
            var roots = new List<int[]>();
            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? -1f : 1f;
                var station = new List<int[]>();
                foreach (float x in new[] { .6f, 1.9f, 3.5f, 5f, 6.3f })
                {
                    float lez = -Lerp(x, new[] { .4f, 6.3f }, new[] { 13.3f, 17.2f });
                    float chord = Lerp(x, new[] { .4f, 5.9f, 6.3f }, new[] { 3.7f, 1.55f, 1.2f });
                    float y = Lerp(x, new[] { .4f, 6.3f }, new[] { 5.02f, 5.55f });
                    float half = math.max(chord * .05f, .16f);
                    var n = new int[4];   // upper leading, upper trailing, lower leading, lower trailing
                    for (int j = 0; j < 2; j++)
                    {
                        float z = lez - (j == 0 ? .06f : .92f) * chord;
                        n[j] = Node(new float3(side * x, y + half, z), 38f, s == 0 ? Part.StabL : Part.StabR, 0.04f, 0.008f);
                        n[2 + j] = Node(new float3(side * x, y - half, z), 38f, s == 0 ? Part.StabL : Part.StabR, 0.04f, 0.008f);
                    }
                    station.Add(n);
                }
                if (s == 0) leftStab = station;
                else rightStab = station;
                Surface(station, -.115f, new float3(0, 1, 0), new float4(0, -.30f, 0, 0));   // trimmed for level cruise
                roots.Add(station[0]);
            }
            foreach (int p in roots[0])
                foreach (int q in roots[1]) Join(p, q, BeamKind.Spar);

            var fin = new List<int[]>();
            foreach (float y in new[] { 6.2f, 7.4f, 8.8f, 10.2f, 11.6f })
            {
                float lez = -Lerp(y, new[] { 5.55f, 11.7f }, new[] { 10.7f, 16.55f });
                float chord = Lerp(y, new[] { 5.55f, 11.35f, 11.7f }, new[] { 5.6f, 2.08f, 1.55f });
                float half = math.max(chord * .045f, .16f);
                var n = new int[4];   // right leading, right trailing, left leading, left trailing
                for (int j = 0; j < 2; j++)
                {
                    float z = lez - (j == 0 ? .06f : .92f) * chord;
                    n[j] = Node(new float3(half, y, z), 55f, Part.Fin, 0.04f, 0.008f);
                    n[2 + j] = Node(new float3(-half, y, z), 55f, Part.Fin, 0.04f, 0.008f);
                }
                fin.Add(n);
            }
            Surface(fin, 0f, new float3(1, 0, 0), new float4(0, 0, -.28f, 0));
            finStations = fin;
        }

        void Engines()
        {
            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? -1f : 1f;
                Part group = s == 0 ? Part.EngineL : Part.EngineR;
                int start = pos.Count;
                float[] zs = { 5.35f, 3.5f, 1.6f };
                var ringsOfEngine = new List<int[]>();
                var centres = new List<int>();
                for (int r = 0; r < zs.Length; r++)
                {
                    float radius = r == 0 ? 1.12f : r == 1 ? 1.22f : .85f;
                    var ring = new int[8];
                    for (int k = 0; k < 8; k++)
                    {
                        float a = 2 * math.PI * k / 8;
                        ring[k] = Node(new float3(side * 5.75f + radius * math.cos(a), 1.66f + radius * math.sin(a), zs[r]), 125f, group, 0.1f, 0.04f);
                    }
                    ringsOfEngine.Add(ring);
                    centres.Add(Node(new float3(side * 5.75f, 1.66f, zs[r]), 300f, group, 0.1f));
                }
                for (int r = 0; r < zs.Length; r++)
                    for (int k = 0; k < 8; k++)
                    {
                        var ring = ringsOfEngine[r];
                        Join(ring[k], ring[(k + 1) % 8], BeamKind.Spar);
                        Join(ring[k], ring[(k + 3) % 8], BeamKind.Spar);
                        Join(ring[k], centres[r], BeamKind.Spar);
                        if (r + 1 < zs.Length)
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

                var mounts = new List<int>();
                var wing = s == 0 ? leftWing : rightWing;
                var anchors = new List<int>();
                for (int i = 2; i <= 4; i++) anchors.AddRange(wing[i]);
                foreach (var ring in ringsOfEngine)
                    foreach (int k in new[] { 1, 2, 3 })
                    {
                        int top = ring[k];
                        var near = new List<int>(anchors);
                        near.Sort((p, q) => math.distance(pos[p], pos[top]).CompareTo(math.distance(pos[q], pos[top])));
                        for (int i = 0; i < 3; i++)
                        {
                            int beam = Join(top, near[i], BeamKind.Pylon);
                            if (beam >= 0) mounts.Add(beam);
                        }
                    }
                engineMounts.Add(mounts);
            }
        }

        void LandingGear()
        {
            Leg("Gear_Nose", new[] { new float3(-.31f, .45f, 13.4f), new float3(.31f, .45f, 13.4f) }, .45f,
                new float3(0, 2.4f, 13.4f), new float3(1, 0, 0), -math.radians(96f),
                new[] { new float3(-1.2f, 2.3f, 14.6f), new float3(1.2f, 2.3f, 14.6f), new float3(-1.2f, 2.3f, 12f), new float3(1.2f, 2.3f, 12f), new float3(0, 2.1f, 13.2f), new float3(-1.8f, 4f, 13.2f), new float3(1.8f, 4f, 13.2f) });
            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? -1f : 1f;
                Leg(s == 0 ? "Gear_Main_L" : "Gear_Main_R",
                    new[] { new float3(side * 2.65f, .68f, -.95f), new float3(side * 3.65f, .68f, -.95f) }, .68f,
                    new float3(side * 3.15f, 2.9f, -.95f), new float3(0, 0, 1), -side * math.radians(90f),
                    new[]
                    {
                        new float3(side * 2.6f, 2.6f, 1.2f), new float3(side * 2.6f, 2.6f, -3f), new float3(side * 4.1f, 2.8f, .6f),
                        new float3(side * 4.1f, 2.8f, -2.4f), new float3(side * 1.4f, 2.3f, .6f), new float3(side * 1.4f, 2.3f, -2.4f),
                        new float3(side * 1.9f, 4f, -1.2f), new float3(side * 2.6f, 3.4f, -.9f)
                    });
            }
        }

        void Leg(string name, float3[] wheels, float radius, float3 hinge, float3 axis, float upAngle, float3[] anchorPoints, float3 slide = default)
        {
            var leg = new GearLeg { name = name, hinge = hinge, axis = axis, upAngle = upAngle, slide = slide, wheels = new int[wheels.Length] };
            var anchors = new List<int>();
            foreach (var p in anchorPoints)
                foreach (int n in Nearest(p, 1, i => part[i] != Part.Gear && !IsEngine(part[i])))
                    if (!anchors.Contains(n)) anchors.Add(n);
            for (int w = 0; w < wheels.Length; w++)
            {
                leg.wheels[w] = Node(wheels[w], wheelMass, Part.Gear, radius, 0.5f, name == "Gear_Nose" ? 2 : 1, false);
                leg.restWheelMid += wheels[w] / wheels.Length;
            }
            for (int w = 0; w < wheels.Length; w++)
                foreach (int n in anchors)
                {
                    int beam = Join(leg.wheels[w], n, BeamKind.Strut);
                    if (beam < 0) continue;
                    leg.beams.Add(beam);
                    leg.anchors.Add(pos[n]);
                    leg.anchorNodes.Add(n);
                    leg.beamWheel.Add(w);
                }
            for (int w = 0; w < wheels.Length; w++)
                for (int v = w + 1; v < wheels.Length; v++) Join(leg.wheels[w], leg.wheels[v], BeamKind.Axle);
            gear.Add(leg);
        }

        // ------------------------------------------------------------ where it breaks apart
        void Joints()
        {
            var ringOf = new Dictionary<int, int> { { noseTip, 0 }, { tailTip, rings.Count - 1 } };
            for (int r = 0; r < rings.Count; r++)
                foreach (int n in rings[r]) ringOf[n] = r;

            var aroundOf = new Dictionary<int, int>();
            foreach (var ring in rings)
                for (int k = 0; k < around; k++) aroundOf[ring[k]] = k;

            // Places the fuselage can part, clear of the wing box. Each tear line zig-zags a station
            // either way round the barrel, so a break looks ripped rather than sawn.
            int[] jag = { 0, 0, 1, 1, 0, -1, 0, 1, 0, -1, -1, 0 };
            float[] cuts = { 13.2f, 9.6f, 7.2f, -4.8f, -7.2f, -9.6f, -12f };
            for (int c = 0; c < cuts.Length; c++)
            {
                int r = RingNear(cuts[c]);
                var j = new Joint { name = "fuselage " + ringZ[r], a0 = rings[r - 2], a1 = rings[r], b0 = rings[r + 1], b1 = rings[r + 3], bendLimit = math.radians(cuts[c] == 9.6f || cuts[c] == -7.2f || cuts[c] == -12f ? 24f : 15f), brokenLimit = .22f };
                for (int b = 0; b < beams.Count; b++)
                {
                    if (!ringOf.TryGetValue(beams[b].a, out int ra) || !ringOf.TryGetValue(beams[b].b, out int rb)) continue;
                    int ka = aroundOf.TryGetValue(beams[b].a, out int x) ? x : 0;
                    int kb = aroundOf.TryGetValue(beams[b].b, out int y) ? y : 0;
                    if ((ra <= r + jag[(ka + c * 5) % around]) != (rb <= r + jag[(kb + c * 5) % around])) j.beams.Add(b);
                }
                Add(j);
            }
            CentreSection();
            Shocks();
        }

        /// <summary>The wing box is the toughest part of the airframe: only a real smash splits it.</summary>
        void CentreSection()
        {
            var box = new HashSet<int>();
            for (int i = 0; i < pos.Count; i++)
                if (IsFuselage(i) || ((part[i] == Part.WingL || part[i] == Part.WingR) && math.abs(pos[i].x) < 5f)) box.Add(i);
            int r = RingNear(1.2f);
            var j = new Joint { name = "centre section", a0 = rings[r - 5], a1 = rings[r - 3], b0 = rings[r + 3], b1 = rings[r + 5], bendLimit = math.radians(30f), brokenLimit = .3f };
            for (int b = 0; b < beams.Count; b++)
            {
                var kind = (BeamKind)beams[b].kind;
                if (kind == BeamKind.Strut || !box.Contains(beams[b].a) || !box.Contains(beams[b].b)) continue;
                float za = pos[beams[b].a].z - 0.7f * math.sin(pos[beams[b].a].y * 2.3f + pos[beams[b].a].x);
                float zb = pos[beams[b].b].z - 0.7f * math.sin(pos[beams[b].b].y * 2.3f + pos[beams[b].b].x);
                if ((za > 0.6f) != (zb > 0.6f)) j.beams.Add(b);
            }
            Add(j);
        }

        void SurfaceJoints()
        {
            Cut("left wing root", leftWing, 1, rightWing[0], leftWing[0], 20f, .22f);
            Cut("right wing root", rightWing, 1, leftWing[0], rightWing[0], 20f, .22f);
            Cut("left wing middle", leftWing, 3, leftWing[0], leftWing[2], 28f, .24f);
            Cut("right wing middle", rightWing, 3, rightWing[0], rightWing[2], 28f, .24f);
            Cut("left wing outer", leftWing, 6, leftWing[3], leftWing[5], 24f, .2f);
            Cut("right wing outer", rightWing, 6, rightWing[3], rightWing[5], 24f, .2f);
            Cut("left tailplane", leftStab, 1, rightStab[0], leftStab[0], 22f, .22f);
            Cut("right tailplane", rightStab, 1, leftStab[0], rightStab[0], 22f, .22f);
            Cut("fin", finStations, 1, rings[RingNear(-12f)], finStations[0], 22f, .22f);

            for (int e = 0; e < engineMounts.Count; e++)
            {
                var j = new Joint { name = e == 0 ? "left engine" : "right engine", brokenLimit = .25f };
                j.beams.AddRange(engineMounts[e]);
                Add(j);
                engineJoints.Add(j);
            }
            foreach (var leg in gear)
            {
                var j = new Joint { name = leg.name, brokenLimit = .4f };
                j.beams.AddRange(leg.beams);
                Add(j);
            }
        }

        /// <summary>How hard a knock each joint survives, in metres per second into the ground.</summary>
        void Shocks()
        {
            SurfaceJoints();
            var fuselage = new List<int>();
            for (int i = 0; i < pos.Count; i++)
                if (IsFuselage(i)) fuselage.Add(i);

            Joint centre = Named("centre section");
            centre.limit = 55f;
            centre.needed = 5;
            centre.Feels(fuselage, 1f);

            foreach (var j in joints)
            {
                if (j.name.StartsWith("fuselage"))
                {
                    // behind the wing goes first, then ahead of it, then the tail, last the cockpit
                    float z = ringZ[rings.IndexOf(j.a1)];
                    // behind the wing goes first, then ahead of it; the rest need a real smash
                    j.limit = z > 12f ? 24f : z > 8f ? 26f : z > 0f ? 15f : z > -6f ? 11f : z > -8f ? 24f : z > -11f ? 19f : 30f;
                    j.needed = 5;
                    foreach (int i in fuselage)
                    {
                        j.feel.Add(i);
                        j.reach.Add(math.clamp(1f - math.abs(pos[i].z - z) * 0.025f, 0.45f, 1f));
                    }
                }
            }

            for (int s = 0; s < 2; s++)
            {
                var wing = s == 0 ? leftWing : rightWing;
                var inner = new List<int>();
                var outer = new List<int>();
                for (int i = 0; i < wing.Count; i++) (i < 6 ? inner : outer).AddRange(wing[i]);

                Joint root = Named(s == 0 ? "left wing root" : "right wing root");
                root.limit = 18f;
                root.Feels(inner, 1f);
                root.Feels(outer, 0.85f);
                root.Feels(fuselage, 0.72f);

                Joint middle = Named(s == 0 ? "left wing middle" : "right wing middle");
                middle.limit = 27f;
                middle.Feels(inner, 1f);
                middle.Feels(outer, 0.8f);
                middle.Feels(fuselage, 0.55f);

                Joint tip = Named(s == 0 ? "left wing outer" : "right wing outer");
                tip.limit = 9f;
                tip.Feels(outer, 1f);
                tip.Feels(inner, 0.55f);

                Joint stab = Named(s == 0 ? "left tailplane" : "right tailplane");
                stab.limit = 12f;
                foreach (var station in s == 0 ? leftStab : rightStab) stab.Feels(station, 1f);

                Joint engine = Named(s == 0 ? "left engine" : "right engine");
                engine.limit = 7f;
                for (int i = engines[s].start; i < engines[s].start + engines[s].count; i++)
                {
                    engine.feel.Add(i);
                    engine.reach.Add(1f);
                }
            }

            Joint fin = Named("fin");
            fin.limit = 12f;
            foreach (var station in finStations) fin.Feels(station, 1f);

            foreach (var leg in gear)
            {
                Joint j = Named(leg.name);
                j.limit = 11f;
                j.needed = 1;
                j.Feels(leg.wheels, 1f);
            }
            // the nose gear is bolted either side of the cockpit joint
            foreach (var j in joints)
                if (j.name.StartsWith("fuselage") && ringZ[rings.IndexOf(j.a1)] > 12f) j.takes = Named("Gear_Nose");
        }

        Joint Named(string name) => joints.Find(j => j.name == name);

        int RingNear(float z)
        {
            int best = 0;
            for (int r = 1; r < ringZ.Count; r++)
                if (math.abs(ringZ[r] - z) < math.abs(ringZ[best] - z)) best = r;
            return best;
        }

        /// <summary>Everything holding stations <paramref name="from"/> and beyond to the rest of the aircraft.</summary>
        void Cut(string name, List<int[]> station, int from, int[] a0, int[] a1, float bend, float broken, List<int[]> carried = null)
        {
            var outer = new HashSet<int>();
            for (int i = from; i < station.Count; i++) outer.UnionWith(station[i]);
            if (carried != null)
                foreach (var more in carried) outer.UnionWith(more);
            var j = new Joint { name = name, a0 = a0, a1 = a1, b0 = station[from], b1 = station[math.min(from + 2, station.Count - 1)], bendLimit = math.radians(bend), brokenLimit = broken };
            for (int b = 0; b < beams.Count; b++)
            {
                var kind = (BeamKind)beams[b].kind;
                if (kind != BeamKind.Pylon && kind != BeamKind.Strut && outer.Contains(beams[b].a) != outer.Contains(beams[b].b))
                    j.beams.Add(b);
            }
            Add(j);
        }

        void Add(Joint j) => joints.Add(j);

        /// <summary>Sets the total mass and puts the centre of gravity just ahead of the wing's lift.</summary>
        void Balance()
        {
            float total = 0;
            foreach (float m in mass) total += m;
            for (int i = 0; i < mass.Count; i++) mass[i] *= totalMass / total;

            float lo = -0.9f, hi = 0.9f;
            for (int it = 0; it < 40; it++)
            {
                float k = (lo + hi) * .5f, sum = 0, moment = 0;
                for (int i = 0; i < mass.Count; i++)
                {
                    float m = mass[i] * (IsFuselage(i) ? 1f + k * pos[i].z / balanceArm : 1f);
                    sum += m;
                    moment += m * pos[i].z;
                }
                if (moment / sum > centreOfGravityZ) hi = k;
                else lo = k;
            }
            for (int i = 0; i < mass.Count; i++)
                if (IsFuselage(i)) mass[i] *= 1f + lo * pos[i].z / balanceArm;
        }
    }
}
