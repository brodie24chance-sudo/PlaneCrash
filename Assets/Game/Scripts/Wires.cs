using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace PlaneCrash
{
    /// <summary>Cable bundles that spill out where the airframe tears, hanging and flapping in the airflow.</summary>
    public class Wires : IDisposable
    {
        const int Points = 9, Most = 120;

        class Wire
        {
            public int a, b;                 // anchored between two nodes
            public float t, segment, phase, floor, still;
            public Vector3[] p = new Vector3[Points], old = new Vector3[Points];
            public LineRenderer line;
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
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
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
                w.line = go.AddComponent<LineRenderer>();
                w.line.positionCount = Points;
                w.line.useWorldSpace = true;
                w.line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                w.floor = GroundField.BaseHeight(at.x, at.z);
                w.line.widthMultiplier = Range(0.025f, 0.06f);
                w.line.sharedMaterial = materials[random.Next(materials.Length)];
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

                // working out from the fixed end, one pass is enough to keep the length
                for (int k = 1; k < Points; k++)
                {
                    Vector3 d = w.p[k] - w.p[k - 1];
                    float length = d.magnitude;
                    if (length > w.segment) w.p[k] = w.p[k - 1] + d * (w.segment / length);
                    float ground = w.floor + 0.03f;
                    if (w.p[k].y < ground)
                    {
                        w.p[k].y = ground;
                        w.old[k] = Vector3.Lerp(w.old[k], w.p[k], 0.7f);
                    }
                }
                w.line.SetPositions(w.p);
            }
        }

        public void Dispose()
        {
            foreach (var m in materials) UnityEngine.Object.Destroy(m);
            wires.Clear();
        }
    }
}
