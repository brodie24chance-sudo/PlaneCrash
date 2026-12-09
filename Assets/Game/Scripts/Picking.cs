using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace PlaneCrash
{
    /// <summary>Pointing at pieces of the drawn aircraft, lighting them up, and tearing or jamming them.</summary>
    public partial class PlaneView
    {
        NativeArray<int> triKey;                              // which piece each triangle belongs to, -1 for the insides
        readonly Dictionary<int, float4x4> held = new Dictionary<int, float4x4>();
        readonly List<int> shed = new List<int>();
        readonly Dictionary<int, Mesh> glows = new Dictionary<int, Mesh>();
        readonly Dictionary<int, List<int>> trisOf = new Dictionary<int, List<int>>();      // a triangle never changes piece
        readonly List<Vector3> points = new List<Vector3>();
        readonly List<int> indices = new List<int>();
        readonly Dictionary<int, int> seen = new Dictionary<int, int>();
        readonly Dictionary<Mesh, (Vector3[] pos, int[] tri)> gearData = new Dictionary<Mesh, (Vector3[], int[])>();

        [BurstCompile]
        struct RayJob : IJob
        {
            public float3 origin, direction;
            [ReadOnly] public NativeArray<float3> vertex;
            [ReadOnly] public NativeArray<int3> tris;
            [ReadOnly] public NativeArray<int> key;
            [ReadOnly] public NativeArray<byte> hidden;
            public NativeArray<float4> best;                 // distance, two weights, triangle

            public void Execute()
            {
                float4 found = new float4(float.MaxValue, 0, 0, -1);
                for (int i = 0; i < tris.Length; i++)
                {
                    if (hidden[i] != 0 || key[i] < 0) continue;
                    int3 t = tris[i];
                    if (Hit(origin, direction, vertex[t.x], vertex[t.y], vertex[t.z], out float3 h) && h.x < found.x) found = new float4(h, i);
                }
                best[0] = found;
            }
        }

        static bool Hit(float3 origin, float3 direction, float3 a, float3 b, float3 c, out float3 result)
        {
            result = 0;
            float3 e1 = b - a, e2 = c - a, p = math.cross(direction, e2);
            float det = math.dot(e1, p);
            if (math.abs(det) < 1e-9f) return false;
            float3 s = origin - a;
            float u = math.dot(s, p) / det;
            if (u < 0f || u > 1f) return false;
            float3 q = math.cross(s, e1);
            float v = math.dot(direction, q) / det;
            if (v < 0f || u + v > 1f) return false;
            float distance = math.dot(e2, q) / det;
            result = new float3(distance, u, v);
            return distance > 0f;
        }

        /// <summary>The piece under a ray, and where on the undamaged model the ray met it.</summary>
        public bool Pick(Ray ray, out int key, out float3 rest)
        {
            key = -1;
            rest = 0;
            var best = new NativeArray<float4>(1, Allocator.TempJob);
            new RayJob
            {
                origin = (float3)ray.origin - (float3)root.transform.position, direction = ray.direction,
                vertex = vertex, tris = tris, key = triKey, hidden = hidden, best = best
            }.Run();
            float4 hit = best[0];
            best.Dispose();

            float nearest = float.MaxValue;
            if (hit.w >= 0f)
            {
                int3 t = tris[(int)hit.w];
                nearest = hit.x;
                key = triKey[(int)hit.w];
                rest = restVertex[t.x] * (1f - hit.y - hit.z) + restVertex[t.y] * hit.y + restVertex[t.z] * hit.z;
            }

            // the legs and wheels are drawn on their own
            foreach (var piece in gearPieces)
            {
                Mesh mesh = piece.transform.GetComponent<MeshFilter>().sharedMesh;
                Quaternion back = Quaternion.Inverse(piece.transform.rotation);
                var local = new Ray(back * (ray.origin - piece.transform.position), back * ray.direction);
                if (!mesh.bounds.IntersectRay(local)) continue;
                if (!gearData.TryGetValue(mesh, out var data)) gearData[mesh] = data = (mesh.vertices, mesh.triangles);
                for (int i = 0; i < data.tri.Length; i += 3)
                {
                    if (!Hit(local.origin, local.direction, data.pos[data.tri[i]], data.pos[data.tri[i + 1]], data.pos[data.tri[i + 2]], out float3 h)) continue;
                    if (h.x >= nearest) continue;
                    nearest = h.x;
                    key = Parts.Key(PartKind.Gear, 0, piece.leg);
                    rest = data.pos[data.tri[i]];
                }
            }
            return key >= 0;
        }

        /// <summary>Draws a coloured shell over one piece for this frame.</summary>
        public void Highlight(int key, Material material, Camera camera, int slot)
        {
            if (key < 0) return;
            if (!glows.TryGetValue(slot, out Mesh mesh))
            {
                mesh = new Mesh { name = "Highlight", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                mesh.MarkDynamic();
                glows[slot] = mesh;
                meshes.Add(mesh);
            }
            points.Clear();          // kept between frames, so pointing at the plane makes no garbage
            indices.Clear();
            seen.Clear();
            if (!trisOf.TryGetValue(key, out List<int> own))
            {
                trisOf[key] = own = new List<int>();
                for (int i = 0; i < tris.Length; i++)
                    if (triKey[i] == key) own.Add(i);
            }
            foreach (int i in own)
            {
                if (hidden[i] != 0) continue;
                for (int c = 0; c < 3; c++)
                {
                    int v = tris[i][c];
                    if (!seen.TryGetValue(v, out int at))
                    {
                        seen[v] = at = points.Count;
                        points.Add(vertex[v]);
                    }
                    indices.Add(at);
                }
            }
            mesh.Clear();
            if (indices.Count > 0)
            {
                mesh.SetVertices(points);
                mesh.SetTriangles(indices, 0);
                Graphics.DrawMesh(mesh, root.transform.position, Quaternion.identity, material, 0, camera);
            }
            if (Parts.KindOf(key) != PartKind.Gear) return;
            foreach (var piece in gearPieces)
                if (piece.leg == Parts.IndexOf(key))
                    Graphics.DrawMesh(piece.transform.GetComponent<MeshFilter>().sharedMesh, piece.transform.position, piece.transform.rotation, material, 0, camera);
        }

        /// <summary>The moving surface stays where it is from now on.</summary>
        public void Hold(int key)
        {
            for (int i = 0; i < tris.Length; i++)
            {
                if (triKey[i] != key) continue;
                for (int c = 0; c < 3; c++)
                {
                    int slot = anim[tris[i][c]];
                    if (slot > 0 && !held.ContainsKey(slot)) held[slot] = anims[slot];
                }
            }
        }

        /// <summary>The whole piece comes off at the next update, as scraps.</summary>
        public void Shed(int key) => shed.Add(key);

        void ShedNow()
        {
            foreach (int key in shed)
                for (int i = 0; i < tris.Length; i++)
                {
                    if (triKey[i] != key || hidden[i] != 0) continue;
                    hidden[i] = 1;
                    dirty[triMesh[i]] = 1;
                    if (fresh.Length < fresh.Capacity) fresh.AddNoResize(i);
                }
            shed.Clear();
        }
    }
}
