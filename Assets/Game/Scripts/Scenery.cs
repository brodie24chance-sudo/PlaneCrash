using System;
using System.Collections.Generic;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace PlaneCrash
{
    /// <summary>
    /// Instanced woodland. Which trees are standing is the Forest's business; this draws them, as spruces,
    /// pines and broadleaves according to where they grow.
    /// </summary>
    public class Scenery : IDisposable
    {
        const float Reach = 1500f;
        const int Kinds = 3;
        const float Detail = 260f;      // nearer than this, a tree is worth its full shape
        static readonly ProfilerMarker drawing = new ProfilerMarker("PC.Trees");

        class Drawn
        {
            public Matrix4x4[][] trees = new Matrix4x4[Kinds][];
            public int[] kind, slot;          // where each of the wood's trees is in those lists
        }

        class Falling
        {
            public Drawn wood;
            public int tree;
            public Trunk trunk;
            public Vector3 way;
            public float angle, speed;
        }

        readonly Forest forest;
        readonly Mesh[] shapes, plain;
        readonly Material foliage;
        readonly Dictionary<long, Drawn> drawn = new Dictionary<long, Drawn>();
        readonly List<Falling> falling = new List<Falling>();
        int fallsSeen, generation;

        public Scenery(Forest forest)
        {
            this.forest = forest;
            shapes = new[] { Spruce(true), Pine(true), Broadleaf(true) };
            plain = new[] { Spruce(false), Pine(false), Broadleaf(false) };
            foliage = new Material(Shader.Find("PlaneCrash/Foliage")) { enableInstancing = true };
        }

        // ------------------------------------------------------------ the shapes
        // All stand about 8.6 m tall at size 1 with the crown from about 1.8 m up, which is what the
        // physics takes a tree to be.
        class Builder
        {
            readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            readonly List<Color> c = new List<Color>();
            readonly List<int> t = new List<int>();

            void Point(Vector3 at, Vector3 normal, Color colour, float leaf)
            {
                v.Add(at);
                n.Add(normal.normalized);
                c.Add(new Color(colour.r, colour.g, colour.b, leaf));
            }

            public void Trunk(float top, float foot, float head)
            {
                var bark = new Color(0.25f, 0.18f, 0.12f);
                const int sides = 6;
                int first = v.Count;
                for (int i = 0; i <= sides; i++)
                {
                    float a = i * Mathf.PI * 2f / sides;
                    var out_ = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Point(out_ * foot + Vector3.down * 0.5f, out_, bark * 0.75f, 0f);
                    Point(out_ * head + Vector3.up * top, out_, bark, 0f);
                }
                for (int i = 0; i < sides; i++)
                {
                    int a = first + i * 2;
                    t.AddRange(new[] { a, a + 1, a + 3, a, a + 3, a + 2 });
                }
            }

            /// <summary>A few leaves standing clear of the crown, so its outline is not a smooth edge.</summary>
            void Sprig(Vector3 at, Vector3 outward, float size, Color colour, System.Random random)
            {
                Func<float> any = () => (float)random.NextDouble() * 2f - 1f;
                Vector3 along = (outward + new Vector3(any(), any(), any()) * 0.9f).normalized;
                Vector3 across = Vector3.Cross(along, new Vector3(any(), any(), any())).normalized;
                int first = v.Count;
                Point(at - across * size * 0.5f, outward + Vector3.up * 0.35f, colour * 0.9f, 0.75f);
                Point(at + across * size * 0.5f, outward + Vector3.up * 0.35f, colour * 0.9f, 0.75f);
                Point(at + along * size, outward + Vector3.up * 0.35f, colour * 1.15f, 0.75f);
                t.Add(first);
                t.Add(first + 1);
                t.Add(first + 2);
            }

            /// <summary>One whorl of boughs: a cone with a ragged hem, dark underneath.</summary>
            public void Whorl(float y0, float radius, float y1, int points, float turn, Color colour, bool fine)
            {
                if (fine)
                {
                    var random = new System.Random((int)(y0 * 100f));
                    int sprigs = (int)(radius * 22f);
                    for (int i = 0; i < sprigs; i++)
                    {
                        float a = (float)random.NextDouble() * Mathf.PI * 2f, down = (float)random.NextDouble() * 0.5f + 0.45f;
                        var out_ = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                        Vector3 at = out_ * (radius * down * 0.82f) + Vector3.up * Mathf.Lerp(y1, y0 + 0.15f, down);
                        Sprig(at, (out_ - Vector3.up * 0.25f).normalized, 0.3f + radius * 0.16f, colour, random);
                    }
                }
                int centre = v.Count;
                Point(new Vector3(0f, y1, 0f), Vector3.up, colour * 1.15f, 1f);
                for (int i = 0; i < points * 2; i++)
                {
                    float a = (i * 0.5f + turn) * Mathf.PI * 2f / points;
                    bool tip = i % 2 == 0;
                    float r = radius * (tip ? 1f : 0.55f);
                    var out_ = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Point(out_ * r + Vector3.up * (y0 + (tip ? 0f : 0.35f)), out_ + Vector3.up * 0.7f, colour * (tip ? 1f : 0.62f), 1f);
                }
                int under = v.Count;
                Point(new Vector3(0f, y0 + (y1 - y0) * 0.3f, 0f), Vector3.down, colour * 0.35f, 1f);
                for (int i = 0; i < points * 2; i++)
                {
                    int a = centre + 1 + i, b = centre + 1 + (i + 1) % (points * 2);
                    t.AddRange(new[] { centre, b, a });
                    if (i % 2 == 0) t.AddRange(new[] { under, a, centre + 1 + (i + 2) % (points * 2) });
                }
            }

            /// <summary>A mass of leaves: a lumpy ball, with its faces split once more if it will be seen close.</summary>
            public void Clump(Vector3 at, float radius, float squash, Color colour, int seed, bool fine)
            {
                float g = (1f + Mathf.Sqrt(5f)) / 2f;
                Vector3[] corners =
                {
                    new Vector3(-1, g, 0), new Vector3(1, g, 0), new Vector3(-1, -g, 0), new Vector3(1, -g, 0),
                    new Vector3(0, -1, g), new Vector3(0, 1, g), new Vector3(0, -1, -g), new Vector3(0, 1, -g),
                    new Vector3(g, 0, -1), new Vector3(g, 0, 1), new Vector3(-g, 0, -1), new Vector3(-g, 0, 1)
                };
                int[] faces =
                {
                    0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                    3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1
                };
                var points = new List<Vector3>();
                foreach (Vector3 corner in corners) points.Add(corner.normalized);
                var split = new List<int>(faces);
                if (fine)
                {
                    var middles = new Dictionary<long, int>();
                    Func<int, int, int> middle = (a, b) =>
                    {
                        long key = (long)Mathf.Min(a, b) * 4096 + Mathf.Max(a, b);
                        if (middles.TryGetValue(key, out int found)) return found;
                        points.Add((points[a] + points[b]).normalized);
                        return middles[key] = points.Count - 1;
                    };
                    split.Clear();
                    for (int f = 0; f < faces.Length; f += 3)
                    {
                        int a = faces[f], b = faces[f + 1], c2 = faces[f + 2];
                        int ab = middle(a, b), bc = middle(b, c2), ca = middle(c2, a);
                        split.AddRange(new[] { a, ab, ca, b, bc, ab, c2, ca, bc, ab, bc, ca });
                    }
                }
                var random = new System.Random(seed);
                int first = v.Count;
                for (int i = 0; i < points.Count; i++)
                {
                    Vector3 d = points[i];
                    float lump = fine ? 0.7f + (float)random.NextDouble() * 0.55f : 0.82f + (float)random.NextDouble() * 0.4f;
                    Vector3 spot = Vector3.Scale(d, new Vector3(1f, squash, 1f)) * (radius * lump);
                    // the hollows between the lumps are in their own shade
                    float depth = Mathf.Lerp(0.5f, 1.15f, d.y * 0.5f + 0.5f) * Mathf.Lerp(0.72f, 1.12f, Mathf.InverseLerp(0.7f, 1.25f, lump));
                    Point(at + spot, d + Vector3.up * 0.35f, colour * depth, 1f);
                }
                foreach (int f in split) t.Add(first + f);
                if (!fine) return;
                int sprigs = (int)(radius * radius * 24f);
                for (int i = 0; i < sprigs; i++)
                {
                    float y = (float)random.NextDouble() * 2f - 1f, a = (float)random.NextDouble() * Mathf.PI * 2f;
                    float round = Mathf.Sqrt(1f - y * y);
                    var d = new Vector3(Mathf.Cos(a) * round, y, Mathf.Sin(a) * round);
                    Vector3 spot = at + Vector3.Scale(d, new Vector3(1f, squash, 1f)) * (radius * (0.82f + (float)random.NextDouble() * 0.2f));
                    Sprig(spot, d, 0.26f + (float)random.NextDouble() * 0.22f, colour * Mathf.Lerp(0.55f, 1.15f, y * 0.5f + 0.5f), random);
                }
            }

            public Mesh Make(string name)
            {
                var mesh = new Mesh { name = name };
                mesh.SetVertices(v);
                mesh.SetNormals(n);
                mesh.SetColors(c);
                mesh.SetTriangles(t, 0);
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        static Mesh Spruce(bool fine)
        {
            var b = new Builder();
            var green = new Color(0.13f, 0.27f, 0.14f);
            b.Trunk(2.4f, 0.3f, 0.2f);
            b.Whorl(1.6f, 2.2f, 4.2f, 7, 0f, green * 0.85f, fine);
            b.Whorl(2.9f, 1.85f, 5.4f, 7, 0.5f, green * 0.92f, fine);
            b.Whorl(4.3f, 1.5f, 6.7f, 6, 0.2f, green, fine);
            b.Whorl(5.7f, 1.1f, 7.9f, 6, 0.7f, green * 1.08f, fine);
            b.Whorl(7.0f, 0.7f, 9.0f, 5, 0.4f, green * 1.16f, fine);
            return b.Make("spruce");
        }

        static Mesh Pine(bool fine)
        {
            var b = new Builder();
            var green = new Color(0.17f, 0.28f, 0.14f);
            b.Trunk(6.6f, 0.34f, 0.14f);
            b.Clump(new Vector3(0.7f, 4.9f, 0.3f), 1.5f, 0.45f, green * 0.9f, 3, fine);
            b.Clump(new Vector3(-0.85f, 5.9f, -0.35f), 1.45f, 0.45f, green, 11, fine);
            b.Clump(new Vector3(0.45f, 7.0f, -0.25f), 1.4f, 0.48f, green * 1.08f, 7, fine);
            b.Clump(new Vector3(-0.15f, 8.1f, 0.1f), 0.95f, 0.65f, green * 1.15f, 23, fine);
            if (fine) b.Clump(new Vector3(-0.5f, 7.1f, 0.8f), 0.8f, 0.5f, green, 41, true);
            return b.Make("pine");
        }

        static Mesh Broadleaf(bool fine)
        {
            var b = new Builder();
            var green = new Color(0.20f, 0.30f, 0.11f);
            b.Trunk(4.2f, 0.4f, 0.22f);
            if (!fine)
            {
                b.Clump(new Vector3(0f, 4.7f, 0f), 2.35f, 0.9f, green * 0.82f, 5, false);
                b.Clump(new Vector3(1.2f, 5.5f, 0.5f), 1.6f, 0.9f, green, 13, false);
                b.Clump(new Vector3(-1.1f, 5.8f, -0.6f), 1.65f, 0.9f, green * 1.05f, 29, false);
                b.Clump(new Vector3(0.1f, 6.9f, 0.2f), 1.7f, 0.85f, green * 1.14f, 31, false);
                return b.Make("broadleaf far");
            }
            b.Clump(new Vector3(0f, 4.7f, 0f), 1.9f, 0.85f, green * 0.72f, 5, true);
            b.Clump(new Vector3(1.55f, 4.6f, 0.4f), 1.15f, 0.8f, green * 0.9f, 13, true);
            b.Clump(new Vector3(-1.5f, 5.0f, -0.5f), 1.2f, 0.8f, green * 0.95f, 29, true);
            b.Clump(new Vector3(0.3f, 4.9f, -1.5f), 1.15f, 0.8f, green * 0.88f, 43, true);
            b.Clump(new Vector3(-0.4f, 5.4f, 1.5f), 1.2f, 0.8f, green, 47, true);
            b.Clump(new Vector3(1.0f, 6.3f, 0.2f), 1.35f, 0.82f, green * 1.04f, 53, true);
            b.Clump(new Vector3(-0.9f, 6.6f, -0.1f), 1.25f, 0.82f, green * 1.1f, 59, true);
            b.Clump(new Vector3(0.1f, 7.4f, 0.3f), 1.2f, 0.8f, green * 1.18f, 31, true);
            return b.Make("broadleaf");
        }

        // ------------------------------------------------------------ standing and falling
        static int KindOf(Trunk t)
        {
            // stands of one kind, with the odd stranger among them
            float stand = noise.snoise(new float2(t.x, t.z) / 150f + 11f) + (math.frac(t.spin * 0.137f) - 0.5f) * 0.7f;
            return stand > 0.25f ? 2 : stand < -0.35f ? 1 : 0;
        }

        static Matrix4x4 Standing(Trunk t) => Matrix4x4.TRS(new Vector3(t.x, t.y, t.z), Quaternion.Euler(0, t.spin, 0), Vector3.one * t.size);

        static Matrix4x4 Tipped(Trunk t, Vector3 way, float angle)
        {
            var over = Quaternion.AngleAxis(angle, Vector3.Cross(Vector3.up, way));
            return Matrix4x4.TRS(new Vector3(t.x, t.y + 0.3f * angle / 85f, t.z), over * Quaternion.Euler(0, t.spin, 0), Vector3.one * t.size);
        }

        Drawn Draught(Forest.Wood wood)
        {
            int count = wood.trees.Length;
            var d = new Drawn { kind = new int[count], slot = new int[count] };
            var filled = new int[Kinds];
            for (int i = 0; i < count; i++)
            {
                d.kind[i] = KindOf(wood.trees[i]);
                d.slot[i] = filled[d.kind[i]]++;
            }
            for (int k = 0; k < Kinds; k++) d.trees[k] = new Matrix4x4[filled[k]];
            for (int i = 0; i < count; i++)
                d.trees[d.kind[i]][d.slot[i]] = wood.down[i] ? Tipped(wood.trees[i], Vector3.right, 84f) : Standing(wood.trees[i]);
            return drawn[wood.key] = d;
        }

        /// <summary>Tips over whatever has just been broken off, faster as it goes.</summary>
        void Fall()
        {
            if (generation != forest.generation)
            {
                Clear();
                generation = forest.generation;
            }
            for (; fallsSeen < forest.falls.Count; fallsSeen++)
            {
                Forest.Fall fall = forest.falls[fallsSeen];
                if (!forest.TryGet(fall.wood, out Forest.Wood wood)) continue;
                if (!drawn.TryGetValue(fall.wood, out Drawn d)) d = Draught(wood);
                falling.Add(new Falling { wood = d, tree = fall.tree, trunk = wood.trees[fall.tree], way = (Vector3)fall.way, speed = 70f });
            }
            float dt = Time.deltaTime;
            for (int i = falling.Count - 1; i >= 0; i--)
            {
                Falling f = falling[i];
                f.speed += 140f * dt;
                f.angle = Mathf.Min(f.angle + f.speed * dt, 84f);
                f.wood.trees[f.wood.kind[f.tree]][f.wood.slot[f.tree]] = Tipped(f.trunk, f.way, f.angle);
                if (f.angle >= 84f) falling.RemoveAt(i);
            }
        }

        public void Draw(Vector3 eye)
        {
            using var timed = drawing.Auto();
            Fall();
            int cx = Mathf.FloorToInt(eye.x / Forest.Cell), cz = Mathf.FloorToInt(eye.z / Forest.Cell);
            int r = Mathf.CeilToInt(Reach / Forest.Cell);
            var rp = new RenderParams(foliage) { receiveShadows = true };
            int grown = 0;
            for (int x = cx - r; x <= cx + r; x++)
                for (int z = cz - r; z <= cz + r; z++)
                {
                    float dx = (x + 0.5f) * Forest.Cell - eye.x, dz = (z + 0.5f) * Forest.Cell - eye.z;
                    if (dx * dx + dz * dz > Reach * Reach) continue;
                    if (!drawn.TryGetValue(Forest.Key(x, z), out Drawn wood))
                    {
                        if (grown >= 24) continue;
                        grown++;
                        wood = Draught(forest.At(x, z));
                    }
                    rp.worldBounds = new Bounds(new Vector3((x + 0.5f) * Forest.Cell, eye.y, (z + 0.5f) * Forest.Cell), new Vector3(Forest.Cell, 2000f, Forest.Cell));
                    // only nearby trees are worth the cost of a shadow
                    rp.shadowCastingMode = dx * dx + dz * dz < 600f * 600f ? ShadowCastingMode.On : ShadowCastingMode.Off;
                    Mesh[] meshes = dx * dx + dz * dz < Detail * Detail ? shapes : plain;
                    for (int k = 0; k < Kinds; k++)
                        if (wood.trees[k].Length > 0) Graphics.RenderMeshInstanced(rp, meshes[k], 0, wood.trees[k]);
                }
        }

        void Clear()
        {
            drawn.Clear();
            falling.Clear();
            fallsSeen = 0;
        }

        public void Dispose()
        {
            foreach (Mesh shape in shapes) UnityEngine.Object.Destroy(shape);
            foreach (Mesh shape in plain) UnityEngine.Object.Destroy(shape);
            UnityEngine.Object.Destroy(foliage);
        }
    }
}
