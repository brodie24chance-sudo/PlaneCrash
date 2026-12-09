using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace PlaneCrash
{
    /// <summary>Boulders scattered over slopes, hilltops and shores. Drawn only: nothing collides with them.</summary>
    public class Rocks : IDisposable
    {
        const float Cell = 64f, Reach = 900f;
        const int Kinds = 4;

        readonly Mesh[] meshes = new Mesh[Kinds];
        readonly Material material;
        readonly Dictionary<long, Matrix4x4[][]> cells = new Dictionary<long, Matrix4x4[][]>();

        public Rocks()
        {
            for (int k = 0; k < Kinds; k++) meshes[k] = Boulder(k);
            material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { enableInstancing = true };
            material.SetColor("_BaseColor", new Color(0.30f, 0.285f, 0.265f));
            material.SetFloat("_Smoothness", 0.18f);
        }

        static Mesh Boulder(int seed)
        {
            // an icosahedron split twice, pushed in and out by noise, squashed, left flat-shaded
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var v = new List<Vector3>
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1)
            };
            for (int i = 0; i < v.Count; i++) v[i] = v[i].normalized;
            var tri = new List<int[]>
            {
                new[]{0,11,5}, new[]{0,5,1}, new[]{0,1,7}, new[]{0,7,10}, new[]{0,10,11}, new[]{1,5,9}, new[]{5,11,4}, new[]{11,10,2}, new[]{10,7,6}, new[]{7,1,8},
                new[]{3,9,4}, new[]{3,4,2}, new[]{3,2,6}, new[]{3,6,8}, new[]{3,8,9}, new[]{4,9,5}, new[]{2,4,11}, new[]{6,2,10}, new[]{8,6,7}, new[]{9,8,1}
            };
            for (int round = 0; round < 2; round++)
            {
                var next = new List<int[]>();
                var mid = new Dictionary<long, int>();
                int Mid(int a, int b)
                {
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (mid.TryGetValue(key, out int found)) return found;
                    v.Add(((v[a] + v[b]) * 0.5f).normalized);
                    return mid[key] = v.Count - 1;
                }
                foreach (var f in tri)
                {
                    int ab = Mid(f[0], f[1]), bc = Mid(f[1], f[2]), ca = Mid(f[2], f[0]);
                    next.Add(new[] { f[0], ab, ca }); next.Add(new[] { f[1], bc, ab }); next.Add(new[] { f[2], ca, bc }); next.Add(new[] { ab, bc, ca });
                }
                tri = next;
            }
            var rng = new System.Random(seed * 31 + 7);
            Vector3 stretch = new Vector3(0.85f + (float)rng.NextDouble() * 0.5f, 0.55f + (float)rng.NextDouble() * 0.25f, 0.8f + (float)rng.NextDouble() * 0.5f);
            float phase = seed * 17.3f;
            var shaped = new Vector3[v.Count];
            for (int i = 0; i < v.Count; i++)
            {
                Vector3 d = v[i];
                float n = Mathf.PerlinNoise(d.x * 1.7f + phase, d.y * 1.7f + d.z * 1.3f) * 0.55f + Mathf.PerlinNoise(d.z * 4.1f + phase, d.x * 4.1f) * 0.22f - 0.4f;
                shaped[i] = Vector3.Scale(d * (1f + n), stretch);
            }
            var pos = new List<Vector3>();
            var idx = new List<int>();
            foreach (var f in tri)
                for (int k = 0; k < 3; k++) { idx.Add(pos.Count); pos.Add(shaped[f[k]] + Vector3.up * 0.3f); }
            var mesh = new Mesh { name = "boulder" + seed };
            mesh.SetVertices(pos);
            mesh.SetTriangles(idx, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        static Matrix4x4[][] Scatter(int cx, int cz)
        {
            var lists = new List<Matrix4x4>[Kinds];
            for (int k = 0; k < Kinds; k++) lists[k] = new List<Matrix4x4>();
            var random = new Unity.Mathematics.Random(math.hash(new int2(cx * 7 + 3, cz * 13 + 5)) | 1u);
            for (int i = 0; i < 30; i++)
            {
                float x = (cx + random.NextFloat()) * Cell, z = (cz + random.NextFloat()) * Cell;
                float chance = random.NextFloat(), size = random.NextFloat(), spin = random.NextFloat(0f, 360f), pick = random.NextFloat();
                if (math.abs(x) < 260f && math.abs(z) < 1950f) continue;
                float h = GroundField.BaseHeight(x, z);
                if (h < GroundField.WaterLevel + 0.2f) continue;
                float slope = math.abs(GroundField.BaseHeight(x + 3f, z) - h) + math.abs(GroundField.BaseHeight(x, z + 3f) - h);
                float shore = 1f - math.saturate(math.abs(h - (GroundField.WaterLevel + 2f)) / 5f);
                float want = 0.07f + math.saturate(slope / 4f) * 0.55f + shore * 0.35f + math.saturate((h - 120f) / 300f) * 0.4f;
                if (chance > want) continue;
                float scale = math.lerp(0.8f, 3.4f, size * size) * (1f + math.saturate((h - 200f) / 300f) * 2.5f);
                int kind = (int)(pick * Kinds) % Kinds;
                int count = 1 + (int)(random.NextFloat() * 3f);
                for (int c = 0; c < count; c++)
                {
                    float ox = c == 0 ? 0f : random.NextFloat(-1f, 1f) * scale * 2.2f, oz = c == 0 ? 0f : random.NextFloat(-1f, 1f) * scale * 2.2f;
                    float s = scale * (c == 0 ? 1f : random.NextFloat(0.3f, 0.7f));
                    float px = x + ox, pz = z + oz;
                    float py = GroundField.BaseHeight(px, pz) - s * 0.18f;
                    if (py < GroundField.WaterLevel - 0.3f) continue;
                    lists[(kind + c) % Kinds].Add(Matrix4x4.TRS(new Vector3(px, py, pz), Quaternion.Euler(random.NextFloat(-8f, 8f), spin + c * 70f, random.NextFloat(-8f, 8f)), new Vector3(s, s, s) * (c == 0 ? 1f : 1f)));
                }
            }
            var result = new Matrix4x4[Kinds][];
            for (int k = 0; k < Kinds; k++) result[k] = lists[k].ToArray();
            return result;
        }

        public void Draw(Vector3 eye)
        {
            int cx = Mathf.FloorToInt(eye.x / Cell), cz = Mathf.FloorToInt(eye.z / Cell);
            int r = Mathf.CeilToInt(Reach / Cell);
            var rp = new RenderParams(material) { receiveShadows = true };
            int made = 0;
            for (int x = cx - r; x <= cx + r; x++)
                for (int z = cz - r; z <= cz + r; z++)
                {
                    float dx = (x + 0.5f) * Cell - eye.x, dz = (z + 0.5f) * Cell - eye.z;
                    float d2 = dx * dx + dz * dz;
                    if (d2 > Reach * Reach) continue;
                    if (!cells.TryGetValue(Key(x, z), out var set))
                    {
                        if (made >= 20) continue;
                        made++;
                        cells[Key(x, z)] = set = Scatter(x, z);
                    }
                    rp.worldBounds = new Bounds(new Vector3((x + 0.5f) * Cell, eye.y, (z + 0.5f) * Cell), new Vector3(Cell, 2000f, Cell));
                    rp.shadowCastingMode = d2 < 250f * 250f ? ShadowCastingMode.On : ShadowCastingMode.Off;
                    for (int k = 0; k < Kinds; k++)
                        if (set[k].Length > 0) Graphics.RenderMeshInstanced(rp, meshes[k], 0, set[k]);
                }
        }

        public void Dispose()
        {
            foreach (var m in meshes) UnityEngine.Object.Destroy(m);
            UnityEngine.Object.Destroy(material);
        }
    }
}
