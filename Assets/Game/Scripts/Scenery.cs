using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace PlaneCrash
{
    /// <summary>Instanced woodland. Trees in the way of the wreck are knocked flat.</summary>
    public class Scenery : IDisposable
    {
        const float Cell = 128f, Spacing = 11.5f, Reach = 1500f;

        class Wood
        {
            public Matrix4x4[] trees;
            public bool[] down;
        }

        readonly GroundField ground;
        readonly Mesh tree;
        readonly Material bark, needles;
        readonly Dictionary<long, Wood> woods = new Dictionary<long, Wood>();

        public Scenery(GroundField ground)
        {
            this.ground = ground;
            tree = TreeMesh();
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            bark = Paint(shader, new Color(0.23f, 0.16f, 0.10f));
            needles = Paint(shader, new Color(0.10f, 0.21f, 0.09f));
        }

        static Material Paint(Shader shader, Color colour)
        {
            var m = new Material(shader) { enableInstancing = true };
            m.SetColor("_BaseColor", colour);
            m.SetFloat("_Smoothness", 0.05f);
            return m;
        }

        static Mesh TreeMesh()
        {
            var v = new List<Vector3>();
            var trunk = new List<int>();
            var crown = new List<int>();
            void Cone(List<int> tris, float y0, float r0, float y1, float r1, int sides, float turn)
            {
                for (int i = 0; i < sides; i++)
                {
                    float a = (i + turn) * Mathf.PI * 2 / sides, b = (i + 1 + turn) * Mathf.PI * 2 / sides;
                    int at = v.Count;
                    v.Add(new Vector3(Mathf.Cos(a) * r0, y0, Mathf.Sin(a) * r0));
                    v.Add(new Vector3(Mathf.Cos(a) * r1, y1, Mathf.Sin(a) * r1));
                    v.Add(new Vector3(Mathf.Cos(b) * r1, y1, Mathf.Sin(b) * r1));
                    v.Add(new Vector3(Mathf.Cos(b) * r0, y0, Mathf.Sin(b) * r0));
                    tris.AddRange(new[] { at, at + 1, at + 2, at, at + 2, at + 3 });
                }
            }
            Cone(trunk, -0.5f, 0.22f, 2.2f, 0.17f, 5, 0f);
            Cone(crown, 1.7f, 2.3f, 4.8f, 0.5f, 7, 0f);
            Cone(crown, 3.7f, 1.75f, 6.6f, 0.35f, 7, 0.4f);
            Cone(crown, 5.5f, 1.2f, 8.6f, 0f, 7, 0.8f);
            var mesh = new Mesh { name = "tree", subMeshCount = 2 };
            mesh.SetVertices(v);
            mesh.SetTriangles(trunk, 0);
            mesh.SetTriangles(crown, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        Wood Grow(int x, int z)
        {
            var list = new List<Matrix4x4>();
            var random = new Unity.Mathematics.Random(math.hash(new int2(x, z)) | 1u);
            int n = (int)(Cell / Spacing);
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    float px = x * Cell + (i + random.NextFloat()) * Spacing;
                    float pz = z * Cell + (j + random.NextFloat()) * Spacing;
                    float size = random.NextFloat(0.7f, 1.45f), spin = random.NextFloat(0f, 360f), pick = random.NextFloat();
                    if (math.abs(px) < 240f && math.abs(pz) < 1900f) continue;
                    float forest = noise.snoise(new float2(px, pz) / 340f + 2.7f) + noise.snoise(new float2(px, pz) / 90f) * 0.35f;
                    if (forest < 0.22f && pick > 0.012f) continue;
                    float h = GroundField.BaseHeight(px, pz);
                    if (h > 260f || math.abs(GroundField.BaseHeight(px + 4f, pz) - h) > 2.6f || math.abs(GroundField.BaseHeight(px, pz + 4f) - h) > 2.6f) continue;
                    list.Add(Matrix4x4.TRS(new Vector3(px, h, pz), Quaternion.Euler(0, spin, 0), Vector3.one * size));
                }
            return new Wood { trees = list.ToArray(), down = new bool[list.Count] };
        }

        public void Draw(Vector3 eye)
        {
            int cx = Mathf.FloorToInt(eye.x / Cell), cz = Mathf.FloorToInt(eye.z / Cell);
            int r = Mathf.CeilToInt(Reach / Cell);
            var barkParams = new RenderParams(bark) { shadowCastingMode = ShadowCastingMode.On, receiveShadows = true };
            var needleParams = new RenderParams(needles) { shadowCastingMode = ShadowCastingMode.On, receiveShadows = true };
            int grown = 0;
            for (int x = cx - r; x <= cx + r; x++)
                for (int z = cz - r; z <= cz + r; z++)
                {
                    float dx = (x + 0.5f) * Cell - eye.x, dz = (z + 0.5f) * Cell - eye.z;
                    if (dx * dx + dz * dz > Reach * Reach) continue;
                    if (!woods.TryGetValue(Key(x, z), out Wood wood))
                    {
                        if (grown >= 24) continue;
                        grown++;
                        woods[Key(x, z)] = wood = Grow(x, z);
                    }
                    if (wood.trees.Length == 0) continue;
                    var bounds = new Bounds(new Vector3((x + 0.5f) * Cell, eye.y, (z + 0.5f) * Cell), new Vector3(Cell, 2000f, Cell));
                    barkParams.worldBounds = bounds;
                    needleParams.worldBounds = bounds;
                    Graphics.RenderMeshInstanced(barkParams, tree, 0, wood.trees);
                    Graphics.RenderMeshInstanced(needleParams, tree, 1, wood.trees);
                }
        }

        /// <summary>Flattens any tree that a piece of the aircraft has run into.</summary>
        public void Hit(Aircraft aircraft)
        {
            if (aircraft.altitude > 40f) return;
            for (int i = 0; i < aircraft.pos.Length; i += 3)
            {
                float3 p = (float3)aircraft.pos[i];
                float3 v = aircraft.vel[i];
                if (math.lengthsq(v) < 4f) continue;
                if (!woods.TryGetValue(Key((int)math.floor(p.x / Cell), (int)math.floor(p.z / Cell)), out Wood wood)) continue;
                for (int t = 0; t < wood.trees.Length; t++)
                {
                    if (wood.down[t]) continue;
                    Vector4 c = wood.trees[t].GetColumn(3);
                    float dx = c.x - p.x, dz = c.z - p.z;
                    if (dx * dx + dz * dz > 7f || p.y > c.y + 9f) continue;
                    wood.down[t] = true;
                    var along = new Vector3(v.x, 0, v.z).normalized;
                    var fall = Quaternion.AngleAxis(82f, Vector3.Cross(Vector3.up, along));
                    wood.trees[t] = Matrix4x4.TRS(new Vector3(c.x, c.y + 0.3f, c.z), fall * wood.trees[t].rotation, wood.trees[t].lossyScale);
                }
            }
        }

        public void Clear() => woods.Clear();

        public void Dispose()
        {
            UnityEngine.Object.Destroy(tree);
            UnityEngine.Object.Destroy(bark);
            UnityEngine.Object.Destroy(needles);
        }
    }
}
