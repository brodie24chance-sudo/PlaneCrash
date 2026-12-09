using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace PlaneCrash
{
    /// <summary>Grows the tufts of one patch of grass.</summary>
    [BurstCompile]
    struct GrassJob : IJob
    {
        public const float Tile = 16f, Step = 0.46f;
        public const int Across = 35;              // tufts along a side of a patch: Tile / Step, rounded up
        public const int Blades = 5;
        public const int Most = Across * Across * Blades * 3;
        const int Grid = 8;                        // heights and colours are taken every 2 m, as the ground mesh does

        [ReadOnly] public GroundField ground;
        [ReadOnly] public NativeArray<float4> burnt;
        public int2 tile;
        public NativeList<float3> vertex, normal;
        public NativeList<Color32> colour;
        public NativeList<float2> uv;
        public NativeArray<float2> span;           // lowest and highest point

        public void Execute()
        {
            float2 corner = (float2)tile * Tile;
            float step = Tile / Grid;
            var height = new NativeArray<float>((Grid + 1) * (Grid + 1), Allocator.Temp);
            var under = new NativeArray<Color32>((Grid + 1) * (Grid + 1), Allocator.Temp);
            var lawn = new NativeArray<float>((Grid + 1) * (Grid + 1), Allocator.Temp);
            for (int j = 0; j <= Grid; j++)
                for (int i = 0; i <= Grid; i++)
                {
                    float2 p = corner + new float2(i, j) * step;
                    int k = j * (Grid + 1) + i;
                    float h = ground.Height(p.x, p.y);
                    float3 n = math.normalize(new float3(ground.Height(p.x - step, p.y) - ground.Height(p.x + step, p.y), 2f * step,
                                                         ground.Height(p.x, p.y - step) - ground.Height(p.x, p.y + step)));
                    height[k] = h;
                    under[k] = ChunkJob.Paint(p, h, n.y, 0f);
                    float2 use = ChunkJob.Use(p, h, n.y, 0f);          // wooded, farmed
                    lawn[k] = math.saturate(1f - (use.x + use.y) * 2.2f) * math.saturate((n.y - 0.86f) * 20f) * math.saturate((300f - h) / 30f) * math.saturate((h - GroundField.WaterLevel - 1.2f) / 1.5f);
                }

            var random = new Unity.Mathematics.Random(math.hash(tile) | 1u);
            float low = float.MaxValue, high = float.MinValue;

            for (int j = 0; j < Across; j++)
                for (int i = 0; i < Across; i++)
                {
                    // every draw is made whether or not the tuft grows, so rebuilding does not move the rest
                    var local = new float2((i + random.NextFloat()) * Step, (j + random.NextFloat()) * Step);
                    float thick = random.NextFloat(), tall = random.NextFloat(), shade = random.NextFloat();
                    uint own = random.NextUInt() | 1u;
                    if (math.any(local >= Tile)) continue;
                    float2 p = corner + local;
                    if (Bare(p)) continue;

                    float2 cell = local / step;
                    int2 c = math.min((int2)cell, Grid - 1);
                    float2 f = cell - c;
                    int k = c.y * (Grid + 1) + c.x;
                    if (Blend(lawn, k, f) < thick * 0.9f + 0.05f) continue;
                    if (math.abs(ground.Delta(p.x, p.y)) > 0.05f || Scorched(p)) continue;

                    float y = Blend(height, k, f);
                    var base_ = new float3(local.x, y, local.y);
                    bool mown = math.abs(p.x) < 150f && math.abs(p.y) < 1700f;
                    float clump = noise.snoise(p / 7f) * 0.5f + 0.5f;
                    float size = mown ? math.lerp(0.07f, 0.15f, tall * clump) : math.lerp(0.12f, 0.62f, tall * tall * 0.5f + clump * clump * 0.5f);

                    Color32 tint = under[k + (f.x > 0.5f ? 1 : 0) + (f.y > 0.5f ? Grid + 1 : 0)];
                    float3 up = math.normalize(new float3(height[k] - height[k + 1], step, height[k] - height[k + Grid + 1]));
                    var blade = new Unity.Mathematics.Random(own);
                    for (int b = 0; b < Blades; b++)
                    {
                        float angle = blade.NextFloat(0f, math.PI * 2f), spread = blade.NextFloat(0.02f, 0.13f);
                        float long_ = size * blade.NextFloat(0.65f, 1.2f), lean = blade.NextFloat(0.2f, 0.75f);
                        var out_ = new float3(math.cos(angle), 0f, math.sin(angle));
                        float3 side = new float3(-out_.z, 0f, out_.x) * (mown ? 0.016f : 0.022f);
                        float3 root = base_ + out_ * spread;
                        vertex.Add(root - side);
                        vertex.Add(root + side);
                        vertex.Add(root + out_ * (long_ * lean) + new float3(0f, long_, 0f));
                        var foot = new Color32(tint.r, tint.g, tint.b, 0);
                        colour.Add(foot);
                        colour.Add(foot);
                        colour.Add(new Color32(tint.r, tint.g, tint.b, 255));
                        for (int v = 0; v < 3; v++)
                        {
                            normal.Add(up);
                            uv.Add(new float2(shade, long_));
                        }
                    }
                    low = math.min(low, y);
                    high = math.max(high, y + 0.55f);
                }

            span[0] = new float2(low, high);
        }

        static float Blend(NativeArray<float> map, int k, float2 f)
            => math.lerp(math.lerp(map[k], map[k + 1], f.x), math.lerp(map[k + Grid + 1], map[k + Grid + 2], f.x), f.y);

        /// <summary>Where the ground shader draws something hard.</summary>
        static bool Bare(float2 p)
        {
            if (math.abs(p.x) < 31.5f && math.abs(p.y) < 1531f) return true;
            if (p.x > 54f && p.x < 151f && math.abs(p.y) < 381f) return true;
            return p.x > 22f && p.x < 56f && (math.abs(p.y) < 12f || (math.abs(p.y) > 329f && math.abs(p.y) < 353f));
        }

        bool Scorched(float2 p)
        {
            for (int i = 0; i < burnt.Length; i++)
                if (math.distancesq(burnt[i].xy, p) < burnt[i].z * burnt[i].z) return true;
            return false;
        }
    }

    /// <summary>
    /// Real tufts of grass round the camera when it is down near the ground. Built a patch at a time, and
    /// built again where the ground has since been dug up or burnt.
    /// </summary>
    public class GrassView : IDisposable
    {
        const float Tile = GrassJob.Tile, Reach = 64f;
        static readonly ProfilerMarker working = new ProfilerMarker("PC.Grass");

        class Patch
        {
            public Mesh mesh;
            public int stamp;
        }

        readonly GroundField ground;
        readonly Scorch scorch;
        readonly Material material;
        readonly Dictionary<int2, Patch> patches = new Dictionary<int2, Patch>();
        readonly List<int2> stale = new List<int2>(), wanted = new List<int2>(), near = new List<int2>();
        NativeArray<ushort> inOrder;               // every triangle has its own three corners

        public GrassView(GroundField ground, Scorch scorch)
        {
            this.ground = ground;
            this.scorch = scorch;
            material = new Material(Shader.Find("PlaneCrash/Grass"));
            inOrder = new NativeArray<ushort>(GrassJob.Most, Allocator.Persistent);
            for (int i = 0; i < inOrder.Length; i++) inOrder[i] = (ushort)i;
        }

        public void Draw(Vector3 eye)
        {
            if (eye.y - ground.Height(eye.x, eye.z) > 55f) return;
            using var timed = working.Auto();
            Shader.SetGlobalFloat("_GrassReach", Reach);

            int cx = Mathf.FloorToInt(eye.x / Tile), cz = Mathf.FloorToInt(eye.z / Tile);
            int r = Mathf.CeilToInt(Reach / Tile);
            const int budget = 8;                  // patches grown in a frame, spread over the worker threads

            // from the camera outwards, so what is closest is built first
            wanted.Clear();
            near.Clear();
            for (int ring = 0; ring <= r; ring++)
                for (int x = cx - ring; x <= cx + ring; x++)
                    for (int z = cz - ring; z <= cz + ring; z++)
                    {
                        if (Mathf.Max(Mathf.Abs(x - cx), Mathf.Abs(z - cz)) != ring) continue;
                        float dx = Mathf.Max(x * Tile - eye.x, 0f, eye.x - (x + 1) * Tile);
                        float dz = Mathf.Max(z * Tile - eye.z, 0f, eye.z - (z + 1) * Tile);
                        if (dx * dx + dz * dz > Reach * Reach) continue;

                        var key = new int2(x, z);
                        near.Add(key);
                        if (wanted.Count < budget && (!patches.TryGetValue(key, out Patch patch) || patch.stamp != Stamp(x, z)))
                            wanted.Add(key);
                    }
            Grow();

            var rp = new RenderParams(material) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true };
            foreach (int2 key in near)
            {
                if (!patches.TryGetValue(key, out Patch patch) || patch.mesh.vertexCount == 0) continue;
                var corner = new Vector3(key.x * Tile, 0f, key.y * Tile);
                rp.worldBounds = new Bounds(patch.mesh.bounds.center + corner, patch.mesh.bounds.size);
                Graphics.RenderMesh(rp, patch.mesh, 0, Matrix4x4.Translate(corner));
            }

            stale.Clear();
            foreach (var pair in patches)
                if (math.cmax(math.abs(pair.Key - new int2(cx, cz))) > r + 2) stale.Add(pair.Key);
            foreach (int2 key in stale)
            {
                UnityEngine.Object.Destroy(patches[key].mesh);
                patches.Remove(key);
            }
        }

        /// <summary>Changes when the ground under a patch has been dug or burnt.</summary>
        int Stamp(int x, int z)
        {
            int tx = Mathf.FloorToInt(x * Tile / GroundField.TileSize) + GroundField.Grid / 2;
            int tz = Mathf.FloorToInt(z * Tile / GroundField.TileSize) + GroundField.Grid / 2;
            int stamp = 0;
            if (tx >= 0 && tz >= 0 && tx < GroundField.Grid && tz < GroundField.Grid)
            {
                int slot = ground.index[tz * GroundField.Grid + tx];
                if (slot >= 0) stamp = ground.version[slot] + 1;
            }
            return stamp * 397 + scorch.Stamp(x * Tile, z * Tile, Tile);
        }

        void Grow()
        {
            if (wanted.Count == 0) return;
            NativeArray<float4> burnt = scorch.Burnt(Allocator.TempJob);
            var jobs = new GrassJob[wanted.Count];
            var handles = new NativeArray<JobHandle>(wanted.Count, Allocator.Temp);
            for (int i = 0; i < jobs.Length; i++)
            {
                jobs[i] = new GrassJob
                {
                    ground = ground, burnt = burnt, tile = wanted[i],
                    vertex = new NativeList<float3>(GrassJob.Most, Allocator.TempJob),
                    normal = new NativeList<float3>(GrassJob.Most, Allocator.TempJob),
                    colour = new NativeList<Color32>(GrassJob.Most, Allocator.TempJob),
                    uv = new NativeList<float2>(GrassJob.Most, Allocator.TempJob),
                    span = new NativeArray<float2>(1, Allocator.TempJob)
                };
                handles[i] = jobs[i].Schedule();
            }
            JobHandle.CompleteAll(handles);
            handles.Dispose();

            for (int i = 0; i < jobs.Length; i++)
            {
                GrassJob job = jobs[i];
                int2 key = wanted[i];
                if (!patches.TryGetValue(key, out Patch patch)) patches[key] = patch = new Patch { mesh = new Mesh { name = "grass" } };
                patch.stamp = Stamp(key.x, key.y);
                Mesh mesh = patch.mesh;
                mesh.Clear();
                int count = job.vertex.Length;
                if (count > 0)
                {
                    mesh.SetVertices(job.vertex.AsArray());
                    mesh.SetNormals(job.normal.AsArray());
                    mesh.SetColors(job.colour.AsArray());
                    mesh.SetUVs(0, job.uv.AsArray());
                    mesh.SetIndices(inOrder, 0, count, MeshTopology.Triangles, 0, false);
                    float2 span = job.span[0];
                    mesh.bounds = new Bounds(new Vector3(Tile * 0.5f, (span.x + span.y) * 0.5f, Tile * 0.5f), new Vector3(Tile + 0.5f, span.y - span.x, Tile + 0.5f));
                }
                job.vertex.Dispose();
                job.normal.Dispose();
                job.colour.Dispose();
                job.uv.Dispose();
                job.span.Dispose();
            }
            burnt.Dispose();
        }

        public void Clear()
        {
            foreach (Patch patch in patches.Values) UnityEngine.Object.Destroy(patch.mesh);
            patches.Clear();
        }

        public void Dispose()
        {
            Clear();
            UnityEngine.Object.Destroy(material);
            if (inOrder.IsCreated) inOrder.Dispose();
        }
    }
}
