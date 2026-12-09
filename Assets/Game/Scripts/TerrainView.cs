using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace PlaneCrash
{
    [BurstCompile]
    struct ChunkJob : IJob
    {
        [ReadOnly] public GroundField ground;
        public float2 corner;
        public float size;
        public int cells;
        public NativeArray<float3> vertex, normal;
        public NativeArray<Color32> colour;
        public NativeArray<float2> land;        // how wooded, how farmed
        public NativeArray<float> depth;        // how far under the water each point is, negative on dry land

        public void Execute()
        {
            int side = cells + 1, wide = cells + 3;
            float step = size / cells;
            var height = new NativeArray<float>(wide * wide, Allocator.Temp);
            for (int z = 0; z < wide; z++)
                for (int x = 0; x < wide; x++)
                {
                    float2 at = corner + new float2(x - 1, z - 1) * step;
                    height[z * wide + x] = ground.Height(at.x, at.y) + (step < 0.6f ? Clods(at, ground.Delta(at.x, at.y)) : 0f);
                }

            for (int z = 0; z < side; z++)
                for (int x = 0; x < side; x++)
                {
                    int h = (z + 1) * wide + x + 1;
                    float3 n = math.normalize(new float3(height[h - 1] - height[h + 1], 2f * step, height[h - wide] - height[h + wide]));
                    float2 world = corner + new float2(x, z) * step;
                    int i = z * side + x;
                    vertex[i] = new float3(x * step, height[h], z * step);
                    depth[i] = GroundField.WaterLevel - height[h];
                    normal[i] = n;
                    float dug = ground.Delta(world.x, world.y);
                    colour[i] = Paint(world, height[h], n.y, dug);
                    land[i] = Use(world, height[h], n.y, dug);
                }

            // a skirt round the edge hides the cracks between different levels of detail
            int s = side * side;
            float drop = 1.5f + size * 0.02f;
            for (int edge = 0; edge < 4; edge++)
                for (int k = 0; k < side; k++)
                {
                    int i = edge == 0 ? k : edge == 1 ? k * side + cells : edge == 2 ? cells * side + (cells - k) : (cells - k) * side;
                    vertex[s] = vertex[i] - new float3(0, drop, 0);
                    normal[s] = normal[i];
                    colour[s] = colour[i];
                    land[s] = land[i];
                    s++;
                }
            height.Dispose();
        }

        /// <summary>
        /// Turned earth stands up in clods. This is only drawn: the physics keeps the smoother ground,
        /// where lumps this size would act as kerbs to anything sliding over them.
        /// </summary>
        static float Clods(float2 p, float dug)
        {
            float churned = Churned(dug);
            if (churned <= 0f || GroundField.IsPaved(p.x, p.y)) return 0f;
            float lumps = noise.snoise(p / 1.1f + 8.3f) * 0.11f + noise.snoise(p / 0.55f + 27f) * 0.08f;
            if (dug > 0f) lumps += math.max(noise.snoise(p / 0.8f + 41f), 0f) * 0.28f;
            return lumps * churned;
        }

        /// <summary>How torn up the ground reads: spoil heaped even a little shows as much as a deeper hole.</summary>
        static float Churned(float dug) => math.saturate(dug > 0f ? dug * 40f : -dug * 11f);

        /// <summary>Woods follow the same noise the trees are planted by; fields fill the flat low ground between.</summary>
        internal static float2 Use(float2 p, float height, float up, float dug)
        {
            float churned = Churned(dug);
            bool airfield = math.abs(p.x) < 250f && math.abs(p.y) < 1900f;
            if (airfield) return 0f;
            float dry = math.saturate((height - GroundField.WaterLevel - 2f) / 2f);
            float trees = noise.snoise(p / 340f + 2.7f) + noise.snoise(p / 90f) * 0.35f;
            float wood = dry * math.smoothstep(0.12f, 0.3f, trees) * math.saturate((270f - height) / 30f) * math.saturate((up - 0.82f) * 9f);
            float farm = (1f - wood) * math.saturate((up - 0.965f) * 70f) * math.saturate((150f - height) / 40f)
                         * math.smoothstep(-0.25f, 0.05f, noise.snoise(p / 1700f + 31f)) * (1f - math.smoothstep(0.02f, 0.12f, trees));
            return new float2(wood, farm * dry) * (1f - churned);
        }

        internal static Color32 Paint(float2 p, float height, float up, float dug)
        {
            float broad = noise.snoise(p / 620f + 5.2f), fine = noise.snoise(p / 47f + 1.7f);
            float3 grass = math.lerp(new float3(0.20f, 0.30f, 0.10f), new float3(0.38f, 0.42f, 0.17f), math.saturate(broad * 0.9f + 0.5f));
            grass = math.lerp(grass, new float3(0.47f, 0.42f, 0.22f), math.saturate(noise.snoise(p / 210f + 9.4f) * 1.6f - 0.7f));
            grass *= 1f + fine * 0.09f;

            // the airfield is kept mown and even
            if (math.abs(p.x) < 150f && math.abs(p.y) < 1700f)
                grass = new float3(0.28f, 0.37f, 0.14f) * (1f + fine * 0.07f);

            float3 c = grass;
            float rock = math.max(math.saturate((0.83f - up) * 7f), math.saturate((height - 330f) / 160f + broad * 0.4f));
            c = math.lerp(c, new float3(0.37f, 0.34f, 0.31f) * (1f + fine * 0.12f), rock);
            float snow = math.saturate((height - 520f + broad * 90f) / 70f) * math.saturate((up - 0.6f) * 5f);
            c = math.lerp(c, new float3(0.90f, 0.92f, 0.96f), snow);

            // sand along the water's edge, silt on the bed
            float shore = math.saturate(1f - math.abs(height - (GroundField.WaterLevel + 0.7f)) / 3.4f) * math.saturate(up * 2.5f - 1.3f);
            c = math.lerp(c, new float3(0.62f, 0.56f, 0.42f) * (1f + fine * 0.1f), shore * 0.9f);
            c = math.lerp(c, new float3(0.27f, 0.25f, 0.19f), math.saturate((GroundField.WaterLevel + 0.4f - height) / 1.2f));

            // churned earth wherever something has dug in or heaped it up
            float churned = Churned(dug);
            if (churned > 0f)
            {
                float lumps = noise.snoise(p / 1.9f);
                float3 soil = math.lerp(new float3(0.33f, 0.24f, 0.15f), new float3(0.14f, 0.095f, 0.062f), math.saturate(-dug * 2.1f + lumps * 0.55f));
                c = math.lerp(c, soil * (1f + lumps * 0.12f), churned);
            }
            c = math.saturate(c);
            return new Color32((byte)(c.x * 255f), (byte)(c.y * 255f), (byte)(c.z * 255f), (byte)(churned * 255f));
        }
    }

    /// <summary>Draws the ground as a quadtree of chunks around the camera, rebuilding any that get dug up.</summary>
    public class TerrainView : IDisposable
    {
        const float Root = 4096f;
        const int Coarse = 32, Fine = 128;

        class Chunk
        {
            public GameObject go, waterGo;
            public Mesh mesh, waterMesh;
            public int cells, version;
            public bool wanted;
        }

        struct Build
        {
            public Chunk chunk;
            public ChunkJob job;
        }

        readonly GroundField ground;
        readonly GameObject root;
        readonly Material material, water;
        readonly Dictionary<long, Chunk> chunks = new Dictionary<long, Chunk>();
        readonly List<(int level, int x, int z)> wanted = new List<(int, int, int)>();
        readonly List<Build> building = new List<Build>();
        readonly Dictionary<int, int[]> indices = new Dictionary<int, int[]>();
        readonly List<long> stale = new List<long>();

        public TerrainView(GroundField ground)
        {
            this.ground = ground;
            root = new GameObject("Ground");
            material = new Material(Shader.Find("PlaneCrash/Ground"));
            water = new Material(Shader.Find("PlaneCrash/Water"));
            SurfaceTextures.Bind();
        }

        static long Key(int level, int x, int z) => ((long)level << 48) | ((long)(x + 100000) << 24) | (uint)(z + 100000);

        void Visit(int level, int x, int z, Vector3 eye)
        {
            float size = GroundField.TileSize * (1 << level);
            float dx = Mathf.Max(x * size - eye.x, 0f, eye.x - (x + 1) * size);
            float dz = Mathf.Max(z * size - eye.z, 0f, eye.z - (z + 1) * size);
            float distance = Mathf.Sqrt(dx * dx + dz * dz + Mathf.Max(eye.y - 150f, 0f) * Mathf.Max(eye.y - 150f, 0f));

            bool split = level > 0 && (distance < size * 1.5f || (distance < 2500f && DugUnder(level, x, z)));
            if (!split)
            {
                wanted.Add((level, x, z));
                return;
            }
            for (int i = 0; i < 4; i++) Visit(level - 1, x * 2 + (i & 1), z * 2 + (i >> 1), eye);
        }

        bool DugUnder(int level, int x, int z)
        {
            int span = 1 << level;
            var used = ground.used;
            for (int s = 0; s < used[0]; s++)
            {
                int2 c = ground.coords[s];
                if (c.x >= x * span && c.x < (x + 1) * span && c.y >= z * span && c.y < (z + 1) * span) return true;
            }
            return false;
        }

        public void Update(Vector3 eye)
        {
            const int levels = 6;                       // 64 m leaves up to 4096 m
            wanted.Clear();
            int rx = Mathf.FloorToInt(eye.x / Root), rz = Mathf.FloorToInt(eye.z / Root);
            for (int x = rx - 3; x <= rx + 3; x++)
                for (int z = rz - 3; z <= rz + 3; z++)
                    Visit(levels, x, z, eye);

            foreach (var c in chunks.Values) c.wanted = false;
            building.Clear();
            var handles = new NativeList<JobHandle>(64, Allocator.Temp);
            int refreshed = 0;

            foreach (var (level, x, z) in wanted)
            {
                float size = GroundField.TileSize * (1 << level);
                int cells = Coarse, version = 0;
                if (level == 0)
                {
                    int gx = x + GroundField.Grid / 2, gz = z + GroundField.Grid / 2;
                    int slot = gx >= 0 && gz >= 0 && gx < GroundField.Grid && gz < GroundField.Grid ? ground.index[gz * GroundField.Grid + gx] : -1;
                    if (slot >= 0)
                    {
                        cells = Fine;
                        version = ground.version[slot] + 1;
                    }
                }

                long key = Key(level, x, z);
                if (!chunks.TryGetValue(key, out Chunk chunk))
                {
                    chunk = new Chunk { go = new GameObject("chunk"), mesh = new Mesh { indexFormat = IndexFormat.UInt32 }, cells = 0, version = -1 };
                    chunk.go.transform.SetParent(root.transform, false);
                    chunk.go.transform.position = new Vector3(x * size, 0, z * size);
                    chunk.go.AddComponent<MeshFilter>().sharedMesh = chunk.mesh;
                    var renderer = chunk.go.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = material;
                    renderer.shadowCastingMode = level <= 3 ? ShadowCastingMode.On : ShadowCastingMode.Off;
                    chunks[key] = chunk;
                }
                chunk.wanted = true;
                if (!chunk.go.activeSelf) chunk.go.SetActive(true);

                if (chunk.cells == cells && chunk.version == version) continue;
                // only a few craters are re-meshed per frame; the rest catch up on the next
                if (chunk.cells == cells && ++refreshed > 6) continue;
                chunk.cells = cells;
                chunk.version = version;

                int count = (cells + 1) * (cells + 1) + 4 * (cells + 1);
                var job = new ChunkJob
                {
                    ground = ground, corner = new float2(x * size, z * size), size = size, cells = cells,
                    vertex = new NativeArray<float3>(count, Allocator.TempJob),
                    normal = new NativeArray<float3>(count, Allocator.TempJob),
                    colour = new NativeArray<Color32>(count, Allocator.TempJob),
                    land = new NativeArray<float2>(count, Allocator.TempJob),
                    depth = new NativeArray<float>(count, Allocator.TempJob)
                };
                building.Add(new Build { chunk = chunk, job = job });
                handles.Add(job.Schedule());
            }

            JobHandle.CompleteAll(handles.AsArray());
            handles.Dispose();

            foreach (var b in building)
            {
                Mesh mesh = b.chunk.mesh;
                mesh.Clear();
                mesh.SetVertices(b.job.vertex);
                mesh.SetNormals(b.job.normal);
                mesh.SetColors(b.job.colour);
                mesh.SetUVs(0, b.job.land);
                mesh.SetTriangles(Indices(b.job.cells), 0);
                Flood(b.chunk, b.job);
                b.job.depth.Dispose();
                b.job.vertex.Dispose();
                b.job.normal.Dispose();
                b.job.colour.Dispose();
                b.job.land.Dispose();
            }

            stale.Clear();
            foreach (var pair in chunks)
                if (!pair.Value.wanted) stale.Add(pair.Key);
            foreach (long key in stale)
            {
                UnityEngine.Object.Destroy(chunks[key].mesh);
                if (chunks[key].waterMesh != null) UnityEngine.Object.Destroy(chunks[key].waterMesh);
                UnityEngine.Object.Destroy(chunks[key].go);
                chunks.Remove(key);
            }
        }

        readonly List<Vector3> flatVertex = new List<Vector3>();
        readonly List<Vector2> flatDepth = new List<Vector2>();
        readonly List<int> flatIndex = new List<int>();

        /// <summary>The water over this chunk: a flat sheet just over the cells that reach below the surface.</summary>
        void Flood(Chunk chunk, ChunkJob job)
        {
            int side = job.cells + 1;
            flatIndex.Clear();
            for (int z = 0; z < job.cells; z++)
                for (int x = 0; x < job.cells; x++)
                {
                    int a = z * side + x;
                    if (job.depth[a] <= 0f && job.depth[a + 1] <= 0f && job.depth[a + side] <= 0f && job.depth[a + side + 1] <= 0f) continue;
                    flatIndex.Add(a); flatIndex.Add(a + side); flatIndex.Add(a + side + 1);
                    flatIndex.Add(a); flatIndex.Add(a + side + 1); flatIndex.Add(a + 1);
                }
            if (flatIndex.Count == 0)
            {
                if (chunk.waterGo != null) chunk.waterGo.SetActive(false);
                return;
            }
            if (chunk.waterGo == null)
            {
                chunk.waterGo = new GameObject("water");
                chunk.waterGo.transform.SetParent(chunk.go.transform, false);
                chunk.waterMesh = new Mesh { indexFormat = IndexFormat.UInt32 };
                chunk.waterGo.AddComponent<MeshFilter>().sharedMesh = chunk.waterMesh;
                var renderer = chunk.waterGo.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = water;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
            flatVertex.Clear();
            flatDepth.Clear();
            for (int i = 0; i < side * side; i++)
            {
                float3 v = job.vertex[i];
                flatVertex.Add(new Vector3(v.x, GroundField.WaterLevel, v.z));
                flatDepth.Add(new Vector2(job.depth[i], 0f));
            }
            var mesh = chunk.waterMesh;
            mesh.Clear();
            mesh.SetVertices(flatVertex);
            mesh.SetUVs(0, flatDepth);
            mesh.SetTriangles(flatIndex, 0);
            mesh.bounds = new Bounds(new Vector3(job.size * 0.5f, GroundField.WaterLevel, job.size * 0.5f), new Vector3(job.size, 2f, job.size));
            chunk.waterGo.SetActive(true);
        }

        int[] Indices(int cells)
        {
            if (indices.TryGetValue(cells, out int[] found)) return found;
            int side = cells + 1;
            var list = new List<int>(cells * cells * 6 + cells * 24);
            for (int z = 0; z < cells; z++)
                for (int x = 0; x < cells; x++)
                {
                    int a = z * side + x;
                    list.Add(a); list.Add(a + side); list.Add(a + side + 1);
                    list.Add(a); list.Add(a + side + 1); list.Add(a + 1);
                }
            for (int edge = 0; edge < 4; edge++)
                for (int k = 0; k < cells; k++)
                {
                    int Top(int j) => edge == 0 ? j : edge == 1 ? j * side + cells : edge == 2 ? cells * side + (cells - j) : (cells - j) * side;
                    int Low(int j) => side * side + edge * side + j;
                    list.Add(Top(k)); list.Add(Top(k + 1)); list.Add(Low(k + 1));
                    list.Add(Top(k)); list.Add(Low(k + 1)); list.Add(Low(k));
                }
            return indices[cells] = list.ToArray();
        }

        public void Dispose()
        {
            foreach (var c in chunks.Values)
            {
                UnityEngine.Object.Destroy(c.mesh);
                if (c.waterMesh != null) UnityEngine.Object.Destroy(c.waterMesh);
                UnityEngine.Object.Destroy(c.go);
            }
            chunks.Clear();
            UnityEngine.Object.Destroy(water);
            UnityEngine.Object.Destroy(material);
            UnityEngine.Object.Destroy(root);
        }
    }
}
