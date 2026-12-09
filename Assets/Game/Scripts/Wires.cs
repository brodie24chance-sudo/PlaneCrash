using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace PlaneCrash
{
    /// <summary>Cable bundles that spill out where the airframe tears, hanging and flapping in the airflow.</summary>
    public class Wires : IDisposable
    {
        const int Points = 12, Most = 120, Sides = 5;

        class Wire
        {
            public int a, b;                 // anchored between two nodes
            public float t, segment, phase, floor, still;
            public Vector3[] p = new Vector3[Points], old = new Vector3[Points];
            public Mesh mesh;
            public float radius;
            public Vector3[] ring = new Vector3[Sides];
        }

        readonly Aircraft aircraft;
        readonly Transform parent;
        readonly List<Wire> wires = new List<Wire>();
        readonly bool[] spawned;
        readonly Material[] materials;
        System.Random random = new System.Random(7);
        float clock;

        public Wires(Aircraft aircraft, Transform parent)
        {
            this.aircraft = aircraft;
            this.parent = parent;
            spawned = new bool[aircraft.frame.joints.Count];
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var colours = new[]
            {
                new Color(0.06f, 0.06f, 0.07f), new Color(0.55f, 0.09f, 0.07f), new Color(0.75f, 0.6f, 0.08f),
                new Color(0.08f, 0.22f, 0.55f), new Color(0.7f, 0.7f, 0.68f)
            };
            materials = new Material[colours.Length];
            for (int i = 0; i < colours.Length; i++)
            {
                materials[i] = new Material(shader);
                materials[i].SetColor("_BaseColor", colours[i]);
                materials[i].SetFloat("_Smoothness", 0.55f);
            }
        }

        float Range(float lo, float hi) => lo + (float)random.NextDouble() * (hi - lo);

        void Spawn(Joint joint)
        {
            // pick broken members: one end of each wire stays with the node it was fixed to
            int wanted = joint.name.StartsWith("fuselage") ? 22 : joint.name.Contains("root") || joint.name.Contains("outer") ? 10 : 6;
            if (joint.name.StartsWith("Gear")) wanted = 3;
            for (int i = 0; i < wanted && wires.Count < Most; i++)
            {
                Beam beam = aircraft.beams[joint.beams[random.Next(joint.beams.Count)]];
                bool first = (i & 1) == 0;
                var w = new Wire
                {
                    a = first ? beam.a : beam.b,
                    b = first ? beam.b : beam.a,
                    t = Range(0.02f, 0.3f),
                    segment = Range(0.1f, 0.32f),
                    phase = Range(0f, 60f)
                };
                // the far end of the fixing is pulled towards the node's own side so the anchor stays on one piece
                w.b = Neighbour(w.a, w.b);
                Vector3 at = Anchor(w);
                for (int k = 0; k < Points; k++)
                {
                    w.p[k] = at + new Vector3(Range(-0.05f, 0.05f), -k * 0.03f, Range(-0.05f, 0.05f));
                    w.old[k] = w.p[k] - (Vector3)aircraft.vel[w.a] * 0.016f;
                }
                var go = new GameObject("Wire");
                go.transform.SetParent(parent, false);
                w.mesh = new Mesh { name = "wire" };
                w.mesh.MarkDynamic();
                var indices = new int[(Points - 1) * Sides * 6];
                int at6 = 0;
                for (int k = 0; k < Points - 1; k++)
                    for (int s = 0; s < Sides; s++)
                    {
                        int a0 = k * Sides + s, a1 = k * Sides + (s + 1) % Sides, b0 = a0 + Sides, b1 = a1 + Sides;
                        indices[at6++] = a0; indices[at6++] = b0; indices[at6++] = a1;
                        indices[at6++] = a1; indices[at6++] = b0; indices[at6++] = b1;
                    }
                w.mesh.vertices = new Vector3[Points * Sides];
                w.mesh.triangles = indices;
                go.AddComponent<MeshFilter>().sharedMesh = w.mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = materials[random.Next(materials.Length)];
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                w.floor = GroundField.BaseHeight(at.x, at.z);
                w.radius = Range(0.014f, 0.034f);
                Build(w);
                wires.Add(w);
            }
        }

        /// <summary>A node on the same side of the break as <paramref name="node"/>, to hang the wire between.</summary>
        int Neighbour(int node, int fallback)
        {
            var beams = aircraft.beams;
            int offset = random.Next(beams.Length);
            for (int k = 0; k < beams.Length; k++)
            {
                Beam beam = beams[(k + offset) % beams.Length];
                if (beam.broken != 0 || beam.kind == (int)BeamKind.Strut) continue;
                if (beam.a == node) return beam.b;
                if (beam.b == node) return beam.a;
            }
            return node;
        }

        Vector3 Anchor(Wire w) => (float3)(math.distancesq(aircraft.pos[w.a], aircraft.pos[w.b]) > 9.0
            ? aircraft.pos[w.a] : math.lerp(aircraft.pos[w.a], aircraft.pos[w.b], w.t));

        /// <summary>Rebuilds the tube around the wire's points.</summary>
        static void Build(Wire w)
        {
            var verts = new Vector3[Points * Sides];
            Vector3 side = Vector3.up;
            for (int k = 0; k < Points; k++)
            {
                Vector3 along = k == 0 ? w.p[1] - w.p[0] : k == Points - 1 ? w.p[k] - w.p[k - 1] : w.p[k + 1] - w.p[k - 1];
                if (along.sqrMagnitude < 1e-8f) along = Vector3.forward;
                along.Normalize();
                if (Mathf.Abs(Vector3.Dot(along, side)) > 0.95f) side = Vector3.right;
                Vector3 u = Vector3.Cross(along, side).normalized, v = Vector3.Cross(along, u);
                side = v;
                float r = w.radius * (k == Points - 1 ? 0.8f : 1f);
                for (int s = 0; s < Sides; s++)
                {
                    float a = s * Mathf.PI * 2f / Sides;
                    verts[k * Sides + s] = w.p[k] + (u * Mathf.Cos(a) + v * Mathf.Sin(a)) * r;
                }
            }
            w.mesh.vertices = verts;
            w.mesh.RecalculateNormals();
            w.mesh.RecalculateBounds();
        }

        int frameNumber;

        public void Update(float dt)
        {
            var joints = aircraft.frame.joints;
            for (int j = 0; j < joints.Count; j++)
                if (joints[j].torn && !spawned[j])
                {
                    spawned[j] = true;
                    Spawn(joints[j]);
                }
            if (dt <= 0f) return;
            clock += dt;
            dt = Mathf.Min(dt, 1f / 40f);

            frameNumber++;
            for (int n = 0; n < wires.Count; n++)
            {
                Wire w = wires[n];
                Vector3 anchor = Anchor(w);
                float speed = (float)math.length(aircraft.vel[w.a]);
                // one lying still in the wreck needs nothing more doing to it
                w.still = speed < 0.6f && (anchor - w.p[0]).sqrMagnitude < 0.0004f ? w.still + dt : 0f;
                if (w.still > 2.5f) continue;
                if (((frameNumber + n) & 7) == 0) w.floor = GroundField.BaseHeight(anchor.x, anchor.z);
                for (int k = 1; k < Points; k++)
                {
                    Vector3 velocity = (w.p[k] - w.old[k]) / dt;
                    // air drag drags the loose end back, turbulence makes it whip about
                    velocity -= velocity * Mathf.Clamp01(velocity.magnitude * 0.012f * dt * 10f);
                    float beat = w.phase + k * 1.9f;
                    var flutter = new Vector3(Mathf.Sin(clock * 29f + beat), Mathf.Sin(clock * 37f + beat * 1.7f), Mathf.Sin(clock * 23f + beat * 2.3f)) * 0.3f;
                    velocity += (flutter * Mathf.Min(speed, 110f) * 2.2f + new Vector3(0, -9.81f, 0)) * dt;
                    w.old[k] = w.p[k];
                    w.p[k] += velocity * dt;
                }
                w.old[0] = w.p[0];
                w.p[0] = anchor;

                // a few passes keep the length, a little stiffness keeps it from folding into a hairpin
                for (int pass = 0; pass < 3; pass++)
                {
                    for (int k = 1; k < Points; k++)
                    {
                        Vector3 d = w.p[k] - w.p[k - 1];
                        float length = d.magnitude;
                        if (length > w.segment) w.p[k] = w.p[k - 1] + d * (w.segment / length);
                        if (k >= 2 && pass == 0)
                        {
                            Vector3 straight = w.p[k - 1] + (w.p[k - 1] - w.p[k - 2]);
                            w.p[k] = Vector3.Lerp(w.p[k], straight, 0.06f);
                        }
                        float ground = w.floor + w.radius;
                        if (w.p[k].y < ground)
                        {
                            w.p[k].y = ground;
                            w.old[k] = Vector3.Lerp(w.old[k], w.p[k], 0.8f);
                        }
                    }
                }
                Build(w);
            }
        }

        public void Dispose()
        {
            foreach (var m in materials) UnityEngine.Object.Destroy(m);
            foreach (var w in wires) if (w.mesh != null) UnityEngine.Object.Destroy(w.mesh);
            wires.Clear();
        }
    }
}
