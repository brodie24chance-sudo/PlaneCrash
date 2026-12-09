using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace PlaneCrash
{
    /// <summary>
    /// The parts of the helicopter that are not skin: both rotors (blades when slow, a smeared disc at
    /// flying revs), blades that have broken off, and the skid tubes, which bend with their nodes.
    /// </summary>
    public class HeliView : IDisposable
    {
        class Loose
        {
            public Transform transform;
            public Vector3 velocity, spin;
            public bool still;
        }

        readonly Aircraft aircraft;
        readonly Transform root, main, tail;
        readonly List<Mesh> meshes = new List<Mesh>();
        readonly List<GameObject> objects = new List<GameObject>();
        readonly GameObject[] blades = new GameObject[4];
        readonly GameObject tailBlades, disc, tailDisc;
        readonly Material blur, tailBlur;
        readonly List<Loose> loose = new List<Loose>();
        readonly List<(Mesh mesh, Material material)> broken = new List<(Mesh, Material)>();
        readonly List<(Mesh mesh, Material material)> brokenTail = new List<(Mesh, Material)>();
        readonly Material metal;
        readonly List<(GameObject go, Mesh mesh)> pipes = new List<(GameObject, Mesh)>();
        readonly List<float3> path = new List<float3>(), smooth = new List<float3>();
        readonly List<Vector3> points = new List<Vector3>(), normals = new List<Vector3>();
        readonly List<int> triangles = new List<int>();
        readonly int[][] belly = new int[2][];
        int used;
        float angle, tailAngle, smear;

        const float BladeMiddle = 3.1f;
        const float Coning = 0.24f;             // how far the tips of a loaded rotor ride above the hub
        static readonly float[] CrossAt = { 0.95f, -0.35f };

        public HeliView(Aircraft aircraft, PlaneModel model, List<Material> materials, Transform parent)
        {
            this.aircraft = aircraft;
            root = parent;
            var frame = aircraft.frame;
            Vector3 hub = (float3)frame.pos[frame.hubNode];
            Vector3 tailHub = (float3)frame.pos[frame.tailHubNode];

            main = Empty("Rotor", root);
            tail = Empty("TailRotor", root);
            for (int i = 0; i < 4; i++)
            {
                blades[i] = Empty("Blade" + i, main).gameObject;
                blades[i].transform.localRotation = Quaternion.Euler(0, 90f * i, 0);
            }
            tailBlades = Empty("TailBlades", tail).gameObject;
            var other = Empty("TailBlade", tailBlades.transform);
            other.localRotation = Quaternion.Euler(180f, 0, 0);

            foreach (var part in model.parts)
            {
                if (!part.name.StartsWith("Rotor_")) continue;
                Material material = materials[part.material];
                if (part.name.StartsWith("Rotor_Blade"))
                {
                    Mesh mesh = Make(part, hub);
                    for (int i = 0; i < 4; i++) Show(blades[i].transform, mesh, material);
                    broken.Add((Make(part, hub + new Vector3(0, 0, BladeMiddle)), material));
                }
                else if (part.name.StartsWith("Rotor_TailBlade"))
                {
                    Mesh mesh = Make(part, tailHub);
                    Show(tailBlades.transform, mesh, material);
                    Show(other, mesh, material);
                    brokenTail.Add((Make(part, tailHub + new Vector3(0, 0.45f, 0)), material));
                }
                else if (part.name.StartsWith("Rotor_Tail")) Show(tail, Make(part, tailHub), material);
                else Show(main, Make(part, hub), material);
            }

            blur = new Material(Shader.Find("PlaneCrash/Blur"));
            tailBlur = new Material(blur);
            disc = Show(main.parent, Disc(0.62f, Airframe.RotorRadius, 4, Vector3.up, Vector3.forward, Coning), blur);
            tailDisc = Show(main.parent, Disc(0.14f, Airframe.TailRotorRadius, 2, Vector3.right, Vector3.up, 0f), tailBlur);

            int skid = model.materials.FindIndex(m => m.name == "skid_metal");
            metal = materials[Mathf.Max(skid, 0)];
            for (int s = 0; s < 2; s++)
            {
                belly[s] = new int[CrossAt.Length];
                for (int c = 0; c < CrossAt.Length; c++)
                {
                    float3 at = Belly(s, c);
                    int best = 0;
                    for (int i = 0; i < frame.pos.Count; i++)
                        if (frame.part[i] <= Part.Tail && math.distance(frame.pos[i], at) < math.distance(frame.pos[best], at)) best = i;
                    belly[s][c] = best;
                }
            }
        }

        static float3 Belly(int side, int cross) => new float3(side == 0 ? -0.52f : 0.52f, 0.7f, CrossAt[cross]);

        Transform Empty(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.layer = Atmosphere.HiddenFromReflections;
            objects.Add(go);
            return go.transform;
        }

        GameObject Show(Transform parent, Mesh mesh, Material material)
        {
            var t = Empty(mesh.name, parent);
            t.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = t.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            if (material.shader.name == "PlaneCrash/Blur")
            {
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
            return t.gameObject;
        }

        Mesh Make(ModelPart part, Vector3 origin)
        {
            var mesh = new Mesh { name = part.name };
            var points = part.pos.ConvertAll(p => p - origin);
            mesh.SetVertices(points);
            mesh.SetNormals(part.normal);
            mesh.SetUVs(0, part.uv);
            mesh.SetUVs(1, part.pos);
            mesh.SetColors(new Color32[part.pos.Count]);
            mesh.SetTriangles(part.tris, 0);
            meshes.Add(mesh);
            return mesh;
        }

        /// <summary>A rotor at speed: a faint wheel, with a soft smear trailing each blade.</summary>
        Mesh Disc(float inner, float outer, int count, Vector3 axis, Vector3 start, float coning)
        {
            const int Round = 144, Out = 8;
            var side = Vector3.Cross(axis, start);
            var points = new List<Vector3>();
            var colours = new List<Color>();
            var triangles = new List<int>();
            for (int r = 0; r <= Out; r++)
            {
                float share = r / (float)Out;
                float radius = Mathf.Lerp(inner, outer, share);
                for (int k = 0; k <= Round; k++)
                {
                    float a = k * Mathf.PI * 2f / Round;
                    points.Add((start * Mathf.Cos(a) + side * Mathf.Sin(a)) * radius + axis * (coning * radius / outer));
                    float trail = Mathf.Exp(-((k * count / (float)Round) % 1f) * 5f);
                    float alpha = (0.13f + 0.42f * trail) * (r == 0 ? 0.5f : r == Out ? 0.75f : 1f);
                    bool tip = r >= Out - 1;
                    colours.Add(tip ? new Color(0.2f, 0.085f, 0.085f, alpha) : new Color(0.055f, 0.06f, 0.07f, alpha));
                }
            }
            for (int r = 0; r < Out; r++)
                for (int k = 0; k < Round; k++)
                {
                    int a = r * (Round + 1) + k, b = a + Round + 1;
                    triangles.Add(a); triangles.Add(b); triangles.Add(a + 1);
                    triangles.Add(a + 1); triangles.Add(b); triangles.Add(b + 1);
                }
            var mesh = new Mesh { name = "RotorDisc" };
            mesh.SetVertices(points);
            mesh.SetColors(colours);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            meshes.Add(mesh);
            return mesh;
        }

        /// <summary>A bent tube along the points collected in `path`, with the corners rounded off.</summary>
        void Pipe(float radius)
        {
            if (path.Count < 2) return;
            for (int pass = 0; pass < 3; pass++)
            {
                smooth.Clear();
                smooth.Add(path[0]);
                for (int i = 0; i + 1 < path.Count; i++)
                {
                    smooth.Add(math.lerp(path[i], path[i + 1], 0.25f));
                    smooth.Add(math.lerp(path[i], path[i + 1], 0.75f));
                }
                smooth.Add(path[path.Count - 1]);
                path.Clear();
                path.AddRange(smooth);
            }

            if (used == pipes.Count)
            {
                var made = new Mesh { name = "Skid" };
                made.MarkDynamic();
                meshes.Add(made);
                pipes.Add((Show(root, made, metal), made));
            }
            var (go, mesh) = pipes[used++];
            go.SetActive(true);
            float3 origin = path[0];
            go.transform.SetPositionAndRotation(origin, Quaternion.identity);

            const int Sides = 14;
            points.Clear();
            normals.Clear();
            triangles.Clear();
            float3 side = float3.zero;
            int rings = path.Count;
            for (int i = 0; i < rings; i++)
            {
                float3 way = math.normalizesafe(path[math.min(i + 1, rings - 1)] - path[math.max(i - 1, 0)], new float3(0, 0, 1));
                if (i == 0) side = math.normalizesafe(math.cross(way, new float3(0, 1, 0)), new float3(1, 0, 0));
                else side = math.normalizesafe(side - way * math.dot(side, way), side);
                float3 up = math.cross(way, side);
                for (int k = 0; k < Sides; k++)
                {
                    math.sincos(k * math.PI * 2f / Sides, out float sin, out float cos);
                    float3 outward = side * cos + up * sin;
                    points.Add(path[i] - origin + outward * radius);
                    normals.Add(outward);
                }
            }
            for (int i = 0; i + 1 < rings; i++)
                for (int k = 0; k < Sides; k++)
                {
                    int a = i * Sides + k, b = i * Sides + (k + 1) % Sides;
                    triangles.Add(a); triangles.Add(b); triangles.Add(b + Sides);
                    triangles.Add(a); triangles.Add(b + Sides); triangles.Add(a + Sides);
                }
            for (int end = 0; end < 2; end++)
            {
                int ring = end == 0 ? 0 : (rings - 1) * Sides, first = points.Count;
                float3 outward = math.normalizesafe(end == 0 ? path[0] - path[1] : path[rings - 1] - path[rings - 2]);
                for (int k = 0; k < Sides; k++)
                {
                    points.Add(points[ring + k]);
                    normals.Add(outward);
                }
                for (int k = 1; k + 1 < Sides; k++)
                {
                    triangles.Add(first);
                    triangles.Add(first + (end == 0 ? k + 1 : k));
                    triangles.Add(first + (end == 0 ? k : k + 1));
                }
            }

            mesh.Clear();
            mesh.SetVertices(points);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, points);
            mesh.SetUVs(1, points);
            mesh.SetColors(new Color32[points.Count]);
            mesh.SetTriangles(triangles, 0);
        }

        void Skids(NativeArray<quaternion> rotation, NativeArray<float3> restNode)
        {
            used = 0;
            var frame = aircraft.frame;
            for (int s = 0; s < frame.gear.Count; s++)
            {
                GearLeg leg = frame.gear[s];
                int last = leg.wheels.Length - 1;
                float3 P(int w) => (float3)aircraft.pos[leg.wheels[w]];
                float3 above = math.rotate(rotation[belly[s][0]], new float3(0, 1, 0));
                float3 toe = math.normalizesafe(P(0) - P(1));

                path.Clear();
                path.Add(P(0) + toe * 0.46f + above * 0.25f);
                path.Add(P(0) + toe * 0.27f + above * 0.03f);
                path.Add(P(0));
                for (int w = 1; w <= last; w++)
                {
                    // a snapped skid stops here and carries on as a second piece
                    if (math.distance(P(w - 1), P(w)) > math.distance(frame.pos[leg.wheels[w - 1]], frame.pos[leg.wheels[w]]) * 1.5f)
                    {
                        Pipe(0.055f);
                        path.Clear();
                    }
                    path.Add(P(w));
                }
                path.Add(P(last) - math.normalizesafe(P(last - 1) - P(last)) * 0.18f);
                Pipe(0.055f);
            }

            // the two curved cross tubes, each from one skid up under the belly and down to the other
            for (int c = 0; c < CrossAt.Length; c++)
            {
                bool left = Reach(0, c, rotation, restNode, out float3 leftFoot, out float3 leftBend, out float3 leftUnder);
                bool right = Reach(1, c, rotation, restNode, out float3 rightFoot, out float3 rightBend, out float3 rightUnder);
                bool joined = left && right && math.distance(leftUnder, rightUnder) < 1.5f;
                path.Clear();
                if (left)
                {
                    path.Add(leftFoot);
                    path.Add(leftBend);
                    path.Add(leftUnder);
                    if (!joined)
                    {
                        Pipe(0.045f);
                        path.Clear();
                    }
                }
                if (right)
                {
                    path.Add(rightUnder);
                    path.Add(rightBend);
                    path.Add(rightFoot);
                    Pipe(0.045f);
                }
                else if (left && joined) Pipe(0.045f);
            }
            for (int i = used; i < pipes.Count; i++) pipes[i].go.SetActive(false);
        }

        bool Reach(int s, int c, NativeArray<quaternion> rotation, NativeArray<float3> restNode, out float3 foot, out float3 bend, out float3 under)
        {
            var frame = aircraft.frame;
            GearLeg leg = frame.gear[s];
            int node = belly[s][c];
            under = (float3)aircraft.pos[node] + math.rotate(rotation[node], Belly(s, c) - restNode[node]);
            foot = (float3)aircraft.pos[leg.wheels[c + 1]];
            bend = math.lerp(foot, under, 0.4f) + math.rotate(rotation[belly[s][0]], new float3(0, 1, 0)) * 0.17f;
            return aircraft.legAttached[s] && math.distance(under, foot) <= math.distance(Belly(s, c), frame.pos[leg.wheels[c + 1]]) * 1.45f;
        }

        public void Update(float dt, NativeArray<quaternion> rotation, NativeArray<float3> restNode)
        {
            var frame = aircraft.frame;
            float speed = aircraft.rotorSpeed;
            angle = (angle - speed * 2300f * dt) % 360f;
            tailAngle = (tailAngle + speed * 2900f * dt) % 360f;
            smear = (smear - speed * 340f * dt) % 360f;

            Quaternion mast = rotation[frame.hubNode];
            Vector3 hub = (float3)aircraft.pos[frame.hubNode];
            bool blurred = speed > 0.45f;
            main.SetPositionAndRotation(hub, mast * Quaternion.Euler(0, blurred && aircraft.bladesLeft == 4 ? smear : angle, 0));
            for (int i = 0; i < 4; i++) blades[i].SetActive(i < aircraft.bladesLeft && !(blurred && aircraft.bladesLeft == 4));
            disc.SetActive(blurred && aircraft.bladesLeft == 4);
            disc.transform.SetPositionAndRotation(hub, mast * Quaternion.Euler(0, smear, 0));
            blur.SetFloat("_Fade", Mathf.InverseLerp(0.45f, 0.75f, speed));

            Quaternion fin = rotation[frame.tailHubNode];
            Vector3 tailHub = (float3)aircraft.pos[frame.tailHubNode];
            tail.SetPositionAndRotation(tailHub, fin * Quaternion.Euler(blurred ? smear * 1.7f : tailAngle, 0, 0));
            bool whirling = blurred && !aircraft.tailRotorLost && aircraft.bladesLeft == 4;
            tailBlades.SetActive(!aircraft.tailRotorLost && !whirling);
            tailDisc.SetActive(whirling);
            tailDisc.transform.SetPositionAndRotation(tailHub, fin * Quaternion.Euler(smear * 1.7f, 0, 0));
            tailBlur.SetFloat("_Fade", 1f);

            foreach (var gone in aircraft.bladeBreaks) Throw(gone);
            Fall(dt);
            Skids(rotation, restNode);
        }

        void Throw(Aircraft.BladeBreak gone)
        {
            var t = Empty("BrokenBlade", root);
            Vector3 along = (float3)gone.along;
            t.SetPositionAndRotation((float3)gone.at, Quaternion.LookRotation(along));
            foreach (var (mesh, material) in gone.blade < 0 ? brokenTail : broken) Show(t, mesh, material);
            loose.Add(new Loose { transform = t, velocity = (float3)gone.velocity, spin = UnityEngine.Random.insideUnitSphere * 320f + Vector3.up * 500f });
        }

        void Fall(float dt)
        {
            foreach (var piece in loose)
            {
                if (piece.still || dt <= 0f) continue;
                piece.velocity.y -= 9.81f * dt;
                piece.velocity *= Mathf.Max(0f, 1f - 0.35f * dt);
                Vector3 p = piece.transform.position + piece.velocity * dt;
                piece.transform.Rotate(piece.spin * dt, Space.World);
                float floor = GroundField.BaseHeight(p.x, p.z) + 0.08f;
                if (p.y < floor)
                {
                    p.y = floor;
                    piece.velocity = new Vector3(piece.velocity.x * 0.55f, -piece.velocity.y * 0.25f, piece.velocity.z * 0.55f);
                    piece.spin *= 0.4f;
                    // lies down flat as it comes to rest
                    Vector3 flat = Vector3.ProjectOnPlane(piece.transform.forward, Vector3.up);
                    if (flat.sqrMagnitude > 0.01f)
                        piece.transform.rotation = Quaternion.Slerp(piece.transform.rotation, Quaternion.LookRotation(flat), 0.6f);
                    if (piece.velocity.magnitude < 1.2f)
                    {
                        piece.still = true;
                        if (flat.sqrMagnitude > 0.01f) piece.transform.rotation = Quaternion.LookRotation(flat);
                    }
                }
                piece.transform.position = p;
            }
        }

        public void Dispose()
        {
            foreach (var go in objects)
                if (go != null) UnityEngine.Object.Destroy(go);
            foreach (var m in meshes) UnityEngine.Object.Destroy(m);
            UnityEngine.Object.Destroy(blur);
            UnityEngine.Object.Destroy(tailBlur);
        }
    }
}
