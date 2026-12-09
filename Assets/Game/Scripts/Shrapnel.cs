using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Random = UnityEngine.Random;

namespace PlaneCrash
{
    /// <summary>
    /// Loose wreckage: torn panels, tubing, insulation, seats, luggage, paper and clods of earth that
    /// tumble, bounce and stay lying where they land. Some of it flies off alight.
    /// </summary>
    public class Shrapnel : IDisposable
    {
        public enum Kind { Paint, Metal, Primer, Charred, Earth, RedBag, BlueBag, Navy, Insulation, Tube, Seat, Paper, Wood, Leaf, Count }

        // shapes 0..2 are bent sheets, then a lump, a box, a tube and a seat
        const int Max = 5000, Lumpy = 3, Boxy = 4, Rod = 5, Chair = 6, Shapes = 7, Batch = 1000;

        struct Piece
        {
            public float3 position, velocity, axis;
            public quaternion rotation;
            public float size, spin, burn, puff, floor;
            public int group, floorAge;
            public byte asleep, light;
        }

        NativeArray<Piece> pieces = new NativeArray<Piece>(Max, Allocator.Persistent);
        NativeArray<float4x4> matrices = new NativeArray<float4x4>(Max, Allocator.Persistent);
        NativeList<int> alight = new NativeList<int>(256, Allocator.Persistent);
        readonly Mesh[] meshes = new Mesh[Shapes];
        readonly Material[] materials = new Material[(int)Kind.Count];
        readonly Matrix4x4[][] batch = new Matrix4x4[(int)Kind.Count * Shapes][];
        readonly int[] filled = new int[(int)Kind.Count * Shapes];
        int next, count;
        uint seed = 1;
        public Shrapnel()
        {
            var random = new System.Random(11);
            for (int s = 0; s < 3; s++) meshes[s] = Sheet(random);
            meshes[Lumpy] = Lump(random);
            meshes[Boxy] = Boxes((Vector3.zero, new Vector3(1f, 0.38f, 0.7f)));
            meshes[Rod] = Boxes((Vector3.zero, new Vector3(1.9f, 0.07f, 0.07f)), (new Vector3(0.95f, 0.12f, 0f), new Vector3(0.07f, 0.3f, 0.07f)));
            meshes[Chair] = Boxes((Vector3.zero, new Vector3(0.55f, 0.14f, 0.55f)), (new Vector3(0, 0.4f, -0.26f), new Vector3(0.55f, 0.72f, 0.12f)),
                (new Vector3(0.22f, -0.22f, 0), new Vector3(0.06f, 0.34f, 0.45f)), (new Vector3(-0.22f, -0.22f, 0), new Vector3(0.06f, 0.34f, 0.45f)));

            var shader = Shader.Find("Universal Render Pipeline/Lit");
            Make(Kind.Paint, new Color(0.64f, 0.65f, 0.67f), 0.1f, 0.4f);
            Make(Kind.Metal, new Color(0.44f, 0.45f, 0.48f), 0.85f, 0.35f);
            Make(Kind.Primer, new Color(0.42f, 0.47f, 0.22f), 0.2f, 0.3f);
            Make(Kind.Charred, new Color(0.045f, 0.04f, 0.037f), 0.3f, 0.25f);
            Make(Kind.Earth, new Color(0.30f, 0.24f, 0.13f), 0f, 0.05f);
            Make(Kind.RedBag, new Color(0.45f, 0.06f, 0.05f), 0f, 0.3f);
            Make(Kind.BlueBag, new Color(0.05f, 0.11f, 0.30f), 0f, 0.3f);
            Make(Kind.Navy, new Color(0.07f, 0.20f, 0.45f), 0.1f, 0.65f);
            Make(Kind.Insulation, new Color(0.78f, 0.60f, 0.20f), 0f, 0.1f);
            Make(Kind.Tube, new Color(0.30f, 0.31f, 0.34f), 0.8f, 0.4f);
            Make(Kind.Seat, new Color(0.07f, 0.11f, 0.24f), 0f, 0.15f);
            Make(Kind.Paper, new Color(0.70f, 0.69f, 0.64f), 0f, 0.1f);
            Make(Kind.Wood, new Color(0.40f, 0.27f, 0.14f), 0f, 0.08f);
            Make(Kind.Leaf, new Color(0.09f, 0.19f, 0.07f), 0f, 0.08f);

            void Make(Kind kind, Color colour, float metallic, float smoothness)
            {
                var m = new Material(shader) { enableInstancing = true };
                m.SetColor("_BaseColor", colour);
                m.SetFloat("_Metallic", metallic);
                m.SetFloat("_Smoothness", smoothness);
                materials[(int)kind] = m;
            }
        }

        static Mesh Build(List<Vector3> corners)
        {
            var triangles = new int[corners.Count];
            for (int i = 0; i < triangles.Length; i++) triangles[i] = i;
            var mesh = new Mesh();
            mesh.SetVertices(corners);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>A ragged, bent piece of skin about one unit across, seen from both sides.</summary>
        static Mesh Sheet(System.Random random)
        {
            float R(float a, float b) => a + (float)random.NextDouble() * (b - a);
            int sides = random.Next(7, 11);
            const float thick = 0.03f;
            // two rings (inner and rim) plus the middle, crumpled and curled so it is never a flat plate
            float curl = R(-0.5f, 0.5f), twist = R(-0.4f, 0.4f), phase = R(0f, 6f);
            Vector3 Lift(Vector3 p, float edge)
            {
                p.y += (p.x * p.x * curl + p.x * p.z * twist) * 0.6f + Mathf.Sin(p.x * 5f + phase) * Mathf.Cos(p.z * 6f + phase) * 0.05f * edge;
                return p;
            }
            var rim = new Vector3[sides];
            var inner = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float angle = (i + R(-0.3f, 0.3f)) * Mathf.PI * 2f / sides;
                float radius = R(0.22f, 0.66f);
                var outer = new Vector3(Mathf.Cos(angle) * radius * 1.35f, 0f, Mathf.Sin(angle) * radius);
                rim[i] = Lift(outer, 1f);
                inner[i] = Lift(outer * 0.5f + new Vector3(R(-0.05f, 0.05f), 0f, R(-0.05f, 0.05f)), 0.5f);
            }
            Vector3 middle = Lift(Vector3.zero, 0f);
            Vector3 d = Vector3.down * thick;
            var v = new List<Vector3>();
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 e) { v.Add(a); v.Add(b); v.Add(c); v.Add(a); v.Add(c); v.Add(e); }
            for (int i = 0; i < sides; i++)
            {
                int j = (i + 1) % sides;
                // top: middle fan, then the ring of quads out to the rim
                v.Add(middle); v.Add(inner[j]); v.Add(inner[i]);
                Quad(inner[i], inner[j], rim[j], rim[i]);
                // underside, reversed
                v.Add(middle + d); v.Add(inner[i] + d); v.Add(inner[j] + d);
                Quad(inner[i] + d, rim[i] + d, rim[j] + d, inner[j] + d);
                // the cut edge, so it has thickness
                Quad(rim[i], rim[j], rim[j] + d, rim[i] + d);
            }
            return Build(v);
        }

        static Mesh Lump(System.Random random)
        {
            float R() => 0.3f + (float)random.NextDouble() * 0.3f;
            Vector3 up = Vector3.up * R(), down = Vector3.down * R() * 0.6f;
            var ring = new[] { Vector3.right * R(), Vector3.forward * R(), Vector3.left * R(), Vector3.back * R() };
            var v = new List<Vector3>();
            for (int i = 0; i < 4; i++)
            {
                Vector3 a = ring[i], b = ring[(i + 1) % 4];
                v.Add(up); v.Add(b); v.Add(a);
                v.Add(down); v.Add(a); v.Add(b);
            }
            return Build(v);
        }

        static Mesh Boxes(params (Vector3 at, Vector3 size)[] boxes)
        {
            var cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            var v = new List<Vector3>();
            var corners = cube.vertices;
            var triangles = cube.triangles;
            foreach (var box in boxes)
                foreach (int i in triangles) v.Add(Vector3.Scale(corners[i], box.size) + box.at);
            return Build(v);
        }

        public void Add(Vector3 position, Vector3 velocity, float size, Kind kind, float burn = 0f)
        {
            int shape = kind == Kind.RedBag || kind == Kind.BlueBag ? Boxy : kind == Kind.Earth ? Lumpy
                : kind == Kind.Tube || kind == Kind.Wood ? Rod : kind == Kind.Seat ? Chair : Random.Range(0, 3);
            quaternion rotation = Random.rotationUniform;
            pieces[next] = new Piece
            {
                position = position, velocity = velocity,
                rotation = rotation, axis = Random.onUnitSphere, spin = math.radians(Random.Range(120f, 900f)),
                size = size, burn = burn,
                light = (byte)(kind == Kind.Paper || kind == Kind.Insulation || kind == Kind.Leaf ? 1 : 0),
                group = (int)kind * Shapes + shape
            };
            matrices[next] = float4x4.TRS(position, rotation, size);
            next = (next + 1) % Max;
            count = Mathf.Min(count + 1, Max);
        }

        /// <summary>Moves the pieces. Burning ones report where they are so flames can be left behind.</summary>
        public void Update(float dt, GroundField ground, Action<Vector3, Vector3, float> trail)
        {
            if (dt <= 0f || count == 0) return;
            alight.Clear();
            new Fly
            {
                pieces = pieces, matrices = matrices, alight = alight, ground = ground,
                count = count, dt = dt, time = Time.time, seed = seed++
            }.Run();
            for (int k = 0; k < alight.Length; k++)
            {
                Piece p = pieces[alight[k]];
                trail(p.position, p.velocity, p.size * Mathf.Clamp01(p.burn));
            }
        }

        [BurstCompile]
        struct Fly : IJob
        {
            public NativeArray<Piece> pieces;
            public NativeArray<float4x4> matrices;
            public NativeList<int> alight;
            public GroundField ground;
            public int count;
            public float dt, time;
            public uint seed;

            public void Execute()
            {
                var chance = new Unity.Mathematics.Random(seed * 2654435761u | 1u);
                for (int i = 0; i < count; i++)
                {
                    Piece p = pieces[i];
                    if (p.burn > 0f)
                    {
                        p.burn -= dt;
                        p.puff -= dt;
                        if (p.puff <= 0f)
                        {
                            p.puff = p.asleep != 0 ? 0.14f : 0.04f;
                            alight.Add(i);
                        }
                    }
                    if (p.asleep != 0)
                    {
                        pieces[i] = p;
                        continue;
                    }

                    if (p.light != 0)
                    {
                        p.velocity.y -= 3.2f * dt;
                        p.velocity /= 1f + 1.7f * dt;
                        p.velocity += p.axis * (math.sin(time * 5f + i) * 3f * dt);
                    }
                    else
                    {
                        bool sheet = p.group % Shapes < 3;
                        p.velocity.y -= 9.81f * dt;
                        p.velocity /= 1f + (sheet ? 0.35f : 0.05f) * dt * (1f + math.length(p.velocity) * 0.03f);
                    }
                    p.position += p.velocity * dt;
                    p.rotation = math.normalize(math.mul(quaternion.AxisAngle(p.axis, p.spin * dt), p.rotation));

                    // the ground is asked for every few frames, which is plenty and much cheaper
                    if (--p.floorAge <= 0)
                    {
                        p.floorAge = 3;
                        p.floor = ground.Height(p.position.x, p.position.z) + p.size * 0.1f;
                    }
                    float waterLevel = GroundField.WaterLevel;
                    if (p.floor < waterLevel - 0.2f && p.position.y < waterLevel + 0.05f)
                    {
                        // in the water: slowed hard, and the light stuff floats where the heavy sinks
                        p.velocity /= 1f + 4f * dt;
                        if (p.light != 0 || p.group % Shapes < 3) { p.velocity.y += (waterLevel - p.position.y) * 9f * dt; p.velocity.y *= 1f - 2f * dt; }
                        p.spin *= 1f - 1.5f * dt;
                        if (p.light != 0 && math.lengthsq(p.velocity) < 0.3f) p.asleep = 1;
                    }
                    if (p.position.y <= p.floor)
                    {
                        p.position.y = p.floor;
                        if (p.velocity.y < -4f)
                        {
                            p.velocity = new float3(p.velocity.x * 0.62f, -p.velocity.y * 0.28f, p.velocity.z * 0.62f);
                            p.spin *= 0.65f;
                            p.axis = chance.NextFloat3Direction();
                        }
                        else
                        {
                            p.velocity.y = 0f;
                            float friction = math.exp(-dt * 4f);
                            p.velocity.xz *= friction;
                            p.spin *= friction;
                            if (math.lengthsq(p.velocity) < 1f)
                            {
                                // comes to rest lying on the slope it landed on, a little sunk into soft ground
                                p.asleep = 1;
                                float hx = ground.Height(p.position.x + 1f, p.position.z) - ground.Height(p.position.x - 1f, p.position.z);
                                float hz = ground.Height(p.position.x, p.position.z + 1f) - ground.Height(p.position.x, p.position.z - 1f);
                                float3 normal = math.normalize(new float3(-hx * 0.5f, 1f, -hz * 0.5f));
                                float3 up = math.mul(p.rotation, new float3(0, 1, 0));
                                if (up.y < 0f && p.group % Shapes >= 3) up = -up;
                                float3 turn = math.cross(up, normal);
                                float sine = math.length(turn);
                                if (sine > 1e-4f)
                                    p.rotation = math.normalize(math.mul(quaternion.AxisAngle(turn / sine, math.atan2(sine, math.dot(up, normal))), p.rotation));
                                if (p.light == 0) p.position.y -= p.size * 0.06f;
                            }
                        }
                    }
                    pieces[i] = p;
                    matrices[i] = float4x4.TRS(p.position, p.rotation, p.size);
                }
            }
        }

        public void Draw()
        {
            Array.Clear(filled, 0, filled.Length);
            for (int i = 0; i < count; i++)
            {
                int g = pieces[i].group;
                if (batch[g] == null) batch[g] = new Matrix4x4[Max];
                batch[g][filled[g]++] = matrices[i];
            }
            var everywhere = new Bounds(Vector3.zero, Vector3.one * 100000f);
            for (int g = 0; g < batch.Length; g++)
            {
                if (filled[g] == 0) continue;
                var kind = (Kind)(g / Shapes);
                bool small = kind == Kind.Paper || kind == Kind.Insulation || kind == Kind.Earth;
                var rp = new RenderParams(materials[(int)kind])
                {
                    worldBounds = everywhere, shadowCastingMode = small ? ShadowCastingMode.Off : ShadowCastingMode.On, receiveShadows = true,
                    layer = Atmosphere.HiddenFromReflections
                };
                for (int first = 0; first < filled[g]; first += Batch)
                    Graphics.RenderMeshInstanced(rp, meshes[g % Shapes], 0, batch[g], Mathf.Min(Batch, filled[g] - first), first);
            }
        }

        public void Dispose()
        {
            if (pieces.IsCreated)
            {
                pieces.Dispose();
                matrices.Dispose();
                alight.Dispose();
            }
            foreach (var m in meshes) UnityEngine.Object.Destroy(m);
            foreach (var m in materials) UnityEngine.Object.Destroy(m);
        }
    }
}
