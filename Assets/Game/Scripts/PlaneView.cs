using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace PlaneCrash
{
    /// <summary>
    /// Draws one aircraft: the skinned soft airframe, moving control surfaces and fans,
    /// the landing gear and its doors, and the wiring that spills out of breaks.
    /// </summary>
    public partial class PlaneView : IDisposable
    {
        enum Surface { None, AileronL, AileronR, ElevatorL, ElevatorR, Rudder, FlapL, FlapR, FlapOuterL, FlapOuterR, Slat, SlatR, FanL, FanR, Count }

        class Chunk
        {
            public Mesh mesh;
            public int start, count, firstTri, triCount;
            public Shrapnel.Kind kind;     // what a scrap of it looks like
        }

        class GearPiece
        {
            public Transform transform;
            public int leg;
            public bool lower;                 // moves up with the strut's compression
            public int wheel = -1;             // wheel node for tyres and hubs
            public float3 rest;                // model position of the wheel centre
        }

        class Door
        {
            public Transform transform;
            public float3 hinge;
            public float sign;
            public int node;
        }

        public readonly GameObject root;
        /// <summary>Scraps of skin that came away in the last update.</summary>
        public readonly List<Flake> flakes = new List<Flake>();
        NativeArray<byte> fragile;
        NativeList<int> fresh;
        int gougesSeen;
        readonly Aircraft aircraft;
        readonly List<Chunk> chunks = new List<Chunk>();
        readonly List<GearPiece> gearPieces = new List<GearPiece>();
        readonly List<Door> doors = new List<Door>();
        readonly List<Material> materials = new List<Material>();
        readonly List<Mesh> meshes = new List<Mesh>();
        readonly Wires wires;

        NativeArray<float3> restNode, restVertex, restNormal, vertex, normal, restEdge;
        NativeArray<Color32> colour;
        NativeArray<int4> bones;
        NativeArray<float4> weights;
        NativeArray<int> anim, start, other, via, triMesh;
        NativeArray<int3> tris;
        NativeArray<byte> hidden, dirty;
        NativeArray<quaternion> rotation;
        NativeArray<float4x4> anims;

        // where each control surface or fan hinges, in model space
        readonly float3[] hinge = new float3[(int)Surface.Count], axis = new float3[(int)Surface.Count];

        readonly float[] fanAngle, fanSpeed, wheelAngle, wheelSpeed;
        readonly PlaneMotion motion;           // how the parts move, if the model says; else the airliner's rules below

        HeliView rotor;

        public PlaneView(Aircraft aircraft)
        {
            this.aircraft = aircraft;
            var frame = aircraft.frame;
            root = new GameObject(frame.title);
            var model = PlaneModel.Load(frame.model);
            motion = model.motion;
            fanAngle = new float[frame.engines.Count];
            fanSpeed = new float[frame.engines.Count];
            int wheels = 0;
            foreach (GearLeg leg in frame.gear) wheels += leg.wheels.Length;
            wheelAngle = new float[wheels];
            wheelSpeed = new float[wheels];

            restNode = new NativeArray<float3>(frame.pos.ToArray(), Allocator.Persistent);
            rotation = new NativeArray<quaternion>(frame.pos.Count, Allocator.Persistent);
            for (int i = 0; i < rotation.Length; i++) rotation[i] = quaternion.identity;
            anims = new NativeArray<float4x4>(motion == null ? (int)Surface.Count : motion.slots.Length + 1, Allocator.Persistent);
            BuildNeighbours();
            BuildMaterials(model);
            BuildSkin(model);
            wires = new Wires(aircraft, root.transform);
            if (frame.helicopter) rotor = new HeliView(aircraft, model, materials, root.transform);
            fragile = new NativeArray<byte>(frame.pos.Count, Allocator.Persistent);
            fresh = new NativeList<int>(900, Allocator.Persistent);
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Atmosphere.HiddenFromReflections;
        }

        // ------------------------------------------------------------ setup
        static int Family(Part p) => p <= Part.Tail ? 0 : (int)p;

        void BuildNeighbours()
        {
            var frame = aircraft.frame;
            var lists = new List<(int, int)>[frame.pos.Count];
            for (int i = 0; i < lists.Length; i++) lists[i] = new List<(int, int)>();
            for (int b = 0; b < frame.beams.Count; b++)
            {
                int x = frame.beams[b].a, y = frame.beams[b].b;
                if (Family(frame.part[x]) != Family(frame.part[y]) || frame.part[x] == Part.Gear) continue;
                lists[x].Add((y, b));
                lists[y].Add((x, b));
            }
            start = new NativeArray<int>(lists.Length + 1, Allocator.Persistent);
            var o = new List<int>();
            var v = new List<int>();
            for (int i = 0; i < lists.Length; i++)
            {
                start[i] = o.Count;
                foreach (var (node, beam) in lists[i])
                {
                    o.Add(node);
                    v.Add(beam);
                }
            }
            start[lists.Length] = o.Count;
            other = new NativeArray<int>(o.ToArray(), Allocator.Persistent);
            via = new NativeArray<int>(v.ToArray(), Allocator.Persistent);
        }

        void BuildMaterials(PlaneModel model)
        {
            var shader = Shader.Find("PlaneCrash/Skin");
            foreach (var m in model.materials)
            {
                var material = new Material(m.name == "glass" ? Shader.Find("PlaneCrash/Glass") : shader) { name = m.name };
                material.SetColor("_BaseColor", m.texture.Length > 0 ? Color.white : m.colour);
                material.SetFloat("_Metallic", m.metallic);
                material.SetFloat("_Smoothness", 1f - m.roughness);
                material.SetFloat("_Emission", m.emission > 0 ? 2f : 0f);
                if (m.texture.Length > 0) material.SetTexture("_BaseMap", Resources.Load<Texture2D>("Plane/" + m.texture));
                if (m.name == "fuselage_paint")
                {
                    material.SetTexture("_MaskMap", Resources.Load<Texture2D>("Plane/" + m.texture.Replace("_color", "_metal_rough")));
                    material.SetFloat("_UseMask", 1f);
                }
                // structural skin shows primer from behind, interiors are painted both sides, the rest is dark inside
                bool primer = m.name == "fuselage_paint" || m.name == "wing_grey" || m.name == "belly_grey" || m.name == "flap_grey" || m.name == "fin_paint";
                if (m.name.StartsWith("Interior")) material.SetColor("_BackColor", m.colour);
                else if (!primer) material.SetColor("_BackColor", new Color(0.13f, 0.13f, 0.14f));
                float panels = m.name == "fuselage_paint" ? 1f : m.name == "fin_paint" ? 3f
                    : m.name == "wing_grey" || m.name == "flap_grey" || m.name == "belly_grey" || m.name == "navy" ? 2f : 0f;
                material.SetFloat("_Panels", panels);
                material.SetFloat("_SeeLess", m.name.StartsWith("Interior_Seats") || m.name == "Interior_Floor" ? 1f : 0f);
                materials.Add(material);
            }
        }

        static Shrapnel.Kind KindOf(string material)
        {
            if (material == "fuselage_paint" || material.Contains("white") || material.Contains("red")) return Shrapnel.Kind.Paint;
            if (material == "fin_paint" || material == "navy") return Shrapnel.Kind.Navy;
            if (material.StartsWith("Interior")) return Shrapnel.Kind.Primer;
            if (material.Contains("grey")) return Shrapnel.Kind.Metal;
            return Shrapnel.Kind.Charred;
        }

        static bool Has(string name, string side) => name.EndsWith("_" + side) || name.Contains("_" + side + "_");

        static bool Allowed(string name, Part p)
        {
            bool left = Has(name, "L");
            // the lettering on the tail engine's sides is named both _C and _L or _R, and counts as _C
            Part engine = Airframe.EnginePartOf(name);
            if (name.StartsWith("Engine")) return p == engine;
            if (name.StartsWith("Mast")) return p == Part.Rotor;
            if (name == "Pylon_C") return p == Part.EngineC || p == Part.Fin || p == Part.Tail;      // the fairing over the tail engine
            if (name.StartsWith("Pylon_Aft")) return p == engine || p <= Part.Tail;                  // the stubs on the rear fuselage
            if (name.StartsWith("Pylon")) return p == engine || p == (left ? Part.WingL : Part.WingR);
            if (name.StartsWith("Wing") || name.StartsWith("Slat") || name.StartsWith("Flap") || name.StartsWith("Aileron") || name.StartsWith("Spoiler") || name.StartsWith("Nav"))
                return p == (left ? Part.WingL : Part.WingR);
            if (name.StartsWith("Stabilizer") || name.StartsWith("Elevator")) return p == (left ? Part.StabL : Part.StabR);
            if (name == "Fin" || name == "Fin_Bullet" || name.StartsWith("Rudder")) return p == Part.Fin;
            if (name == "Fin_Fillet") return p == Part.Fin || p <= Part.Tail;
            return p <= Part.Tail;
        }

        static Surface SurfaceOf(string name)
        {
            bool left = Has(name, "L");
            if (name.StartsWith("Aileron")) return left ? Surface.AileronL : Surface.AileronR;
            if (name.StartsWith("Elevator")) return left ? Surface.ElevatorL : Surface.ElevatorR;
            if (name == "Rudder") return Surface.Rudder;
            if (name.StartsWith("Flap_Inner")) return left ? Surface.FlapL : Surface.FlapR;
            if (name.StartsWith("Flap_Outer")) return left ? Surface.FlapOuterL : Surface.FlapOuterR;
            if (name.StartsWith("Slat")) return left ? Surface.Slat : Surface.SlatR;
            if (name.StartsWith("Engine_Fan_Blade") || name.StartsWith("Engine_Spinner") || name.StartsWith("Engine_Spiral"))
                return left ? Surface.FanL : Surface.FanR;
            return Surface.None;
        }

        /// <summary>The hinge runs along the leading edge of the moving surface.</summary>
        void FindHinge(Surface surface, ModelPart part, bool upright)
        {
            float Along(Vector3 v) => upright ? v.y : v.x;
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var v in part.pos)
            {
                lo = math.min(lo, Along(v));
                hi = math.max(hi, Along(v));
            }
            Vector3 a = default, b = default;
            float za = float.MinValue, zb = float.MinValue;
            foreach (var v in part.pos)
            {
                if (Along(v) < lo + 0.3f && v.z > za) { za = v.z; a = v; }
                if (Along(v) > hi - 0.3f && v.z > zb) { zb = v.z; b = v; }
            }
            hinge[(int)surface] = a;
            axis[(int)surface] = math.normalizesafe((float3)(b - a), upright ? new float3(0, 1, 0) : new float3(1, 0, 0));
        }

        void BuildSkin(PlaneModel model)
        {
            var frame = aircraft.frame;
            var rv = new List<float3>();
            var rn = new List<float3>();
            var uv = new List<Vector2>();
            var bone = new List<int4>();
            var weight = new List<float4>();
            var animated = new List<int>();
            var triangles = new List<int3>();
            var edges = new List<float3>();
            var meshOf = new List<int>();
            var keys = new List<int>();
            float2 wingBreaks = Parts.WingBreaks(aircraft.frame);
            var nearest = new List<(float d, int node)>();

            hinge[(int)Surface.FanL] = new float3(-5.75f, 1.66f, 4.8f);
            hinge[(int)Surface.FanR] = new float3(5.75f, 1.66f, 4.8f);
            axis[(int)Surface.FanL] = axis[(int)Surface.FanR] = new float3(0, 0, 1);

            var slotOf = new Dictionary<string, int>();
            if (motion != null)
                for (int i = 0; i < motion.parts.Length; i++) slotOf[motion.parts[i]] = motion.partSlots[i];

            for (int m = 0; m < model.materials.Count; m++)
            {
                int first = rv.Count, firstTri = triangles.Count;
                var chunkUv = new List<Vector2>();
                foreach (var part in model.parts)
                {
                    if (part.material != m) continue;
                    if (part.name.StartsWith("Gear_") || part.name.StartsWith("Rotor_"))
                    {
                        continue;
                    }
                    int moves;
                    if (motion != null) moves = slotOf.TryGetValue(part.name, out int slot) ? slot + 1 : 0;
                    else
                    {
                        Surface surface = SurfaceOf(part.name);
                        if (surface != Surface.None && surface != Surface.Slat && surface != Surface.SlatR && surface != Surface.FanL && surface != Surface.FanR)
                            FindHinge(surface, part, surface == Surface.Rudder);
                        moves = (int)surface;
                    }

                    var candidates = new List<int>();
                    for (int i = 0; i < frame.pos.Count; i++)
                        if (Allowed(part.name, frame.part[i])) candidates.Add(i);

                    int offset = rv.Count;
                    for (int v = 0; v < part.pos.Count; v++)
                    {
                        float3 p = part.pos[v];
                        nearest.Clear();
                        foreach (int i in candidates)
                        {
                            float d = math.distancesq(p, frame.pos[i]);
                            if (nearest.Count == 5 && d >= nearest[4].d) continue;
                            int at = 0;
                            while (at < nearest.Count && nearest[at].d < d) at++;
                            nearest.Insert(at, (d, i));
                            if (nearest.Count > 5) nearest.RemoveAt(5);
                        }
                        float reach = math.sqrt(nearest[4].d) * 1.02f + 0.01f;
                        int4 ids = nearest[0].node;
                        float4 w = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            float d = math.sqrt(nearest[k].d);
                            float fall = math.max(1f - d / reach, 0f);
                            ids[k] = nearest[k].node;
                            w[k] = fall * fall / (d + 0.15f);
                        }
                        w.x = math.max(w.x, 1e-4f);
                        rv.Add(p);
                        rn.Add(part.normal[v]);
                        chunkUv.Add(part.uv[v]);
                        bone.Add(ids);
                        weight.Add(w / math.csum(w));
                        animated.Add(moves);
                    }
                    NoteBlade(part.name, triangles.Count, part.tris.Count / 3);
                    for (int t = 0; t < part.tris.Count; t += 3)
                    {
                        var tri = new int3(part.tris[t], part.tris[t + 1], part.tris[t + 2]) + offset;
                        triangles.Add(tri);
                        edges.Add(new float3(math.distance(rv[tri.x], rv[tri.y]), math.distance(rv[tri.y], rv[tri.z]), math.distance(rv[tri.z], rv[tri.x])));
                        meshOf.Add(chunks.Count);
                        keys.Add(Parts.Of(part.name, frame.part[bone[tri.x].x], rv[tri.x].x, wingBreaks));
                    }
                }
                if (rv.Count == first) continue;

                var mesh = new Mesh { name = model.materials[m].name, indexFormat = IndexFormat.UInt32 };
                mesh.MarkDynamic();
                meshes.Add(mesh);
                chunks.Add(new Chunk { mesh = mesh, start = first, count = rv.Count - first, firstTri = firstTri, triCount = triangles.Count - firstTri, kind = KindOf(model.materials[m].name) });
                var go = new GameObject("Skin_" + model.materials[m].name);
                go.transform.SetParent(root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = materials[m];
                var start0 = rv.GetRange(first, rv.Count - first).ConvertAll(x => (Vector3)x);
                mesh.SetVertices(start0);
                mesh.SetUVs(0, chunkUv);
                mesh.SetUVs(1, start0);          // where each point started, so markings stay on the metal as it bends
            }

            foreach (var part in model.parts)
                if (part.name.StartsWith("Gear_")) BuildGearPiece(part);

            restVertex = new NativeArray<float3>(rv.ToArray(), Allocator.Persistent);
            restNormal = new NativeArray<float3>(rn.ToArray(), Allocator.Persistent);
            vertex = new NativeArray<float3>(rv.Count, Allocator.Persistent);
            normal = new NativeArray<float3>(rv.Count, Allocator.Persistent);
            colour = new NativeArray<Color32>(rv.Count, Allocator.Persistent);
            bones = new NativeArray<int4>(bone.ToArray(), Allocator.Persistent);
            weights = new NativeArray<float4>(weight.ToArray(), Allocator.Persistent);
            anim = new NativeArray<int>(animated.ToArray(), Allocator.Persistent);
            tris = new NativeArray<int3>(triangles.ToArray(), Allocator.Persistent);
            restEdge = new NativeArray<float3>(edges.ToArray(), Allocator.Persistent);
            triMesh = new NativeArray<int>(meshOf.ToArray(), Allocator.Persistent);
            hidden = new NativeArray<byte>(triangles.Count, Allocator.Persistent);
            triKey = new NativeArray<int>(keys.ToArray(), Allocator.Persistent);
            dirty = new NativeArray<byte>(chunks.Count, Allocator.Persistent);
            for (int i = 0; i < dirty.Length; i++) dirty[i] = 1;
        }

        void BuildGearPiece(ModelPart part)
        {
            var frame = aircraft.frame;
            var mesh = new Mesh { name = part.name };
            mesh.SetVertices(part.pos);
            mesh.SetNormals(part.normal);
            mesh.SetUVs(0, part.uv);
            mesh.SetUVs(1, part.pos);
            mesh.SetColors(new Color32[part.pos.Count]);
            mesh.SetTriangles(part.tris, 0);
            meshes.Add(mesh);
            var go = new GameObject(part.name);
            go.transform.SetParent(root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = materials[part.material];

            Bounds bounds = mesh.bounds;
            if (part.name.StartsWith("Gear_Nose_Door"))
            {
                var top = new float3(bounds.center.x, bounds.max.y, bounds.center.z);
                int node = 0;
                for (int i = 0; i < frame.pos.Count; i++)
                    if (frame.part[i] <= Part.Tail && math.distance(frame.pos[i], top) < math.distance(frame.pos[node], top)) node = i;
                doors.Add(new Door { transform = go.transform, hinge = top, sign = Has(part.name, "L") ? 1f : -1f, node = node });
                return;
            }

            var piece = new GearPiece { transform = go.transform };
            piece.leg = part.name.StartsWith("Gear_Nose") ? 0 : part.name.StartsWith("Gear_Center") ? 3 : Has(part.name, "L") ? 1 : 2;
            piece.lower = part.name.Contains("Piston") || part.name.Contains("Axle") || part.name.Contains("Link") || part.name.Contains("Bogie");
            if (part.name.Contains("Wheel"))
            {
                GearLeg leg = frame.gear[piece.leg];
                float3 c = bounds.center;
                int w = 0;
                for (int i = 1; i < leg.wheels.Length; i++)
                    if (math.distance(frame.pos[leg.wheels[i]], c) < math.distance(frame.pos[leg.wheels[w]], c)) w = i;
                piece.wheel = w;
                piece.rest = frame.pos[leg.wheels[w]];
            }
            gearPieces.Add(piece);
        }

        // ------------------------------------------------------------ every frame
        public void Update(float dt)
        {
            new RotationJob
            {
                pos = aircraft.pos, rest = restNode, beams = aircraft.beams,
                start = start, other = other, via = via, rotation = rotation
            }.Schedule(rotation.Length, 32).Complete();

            Animate(dt);
            foreach (var stuck in held) anims[stuck.Key] = stuck.Value;
            double3 origin = (float3)aircraft.centre;
            root.transform.position = aircraft.centre;

            if (aircraft.bursts.Count > 0 || aircraft.peels.Count > 0)
                for (int i = 0; i < fragile.Length; i++) fragile[i] = (byte)(aircraft.shattered[i] ? 1 : 0);
            fresh.Clear();
            ShedNow();
            Ruptures();
            for (; gougesSeen < aircraft.gouges.Count; gougesSeen++) Gouge(aircraft.gouges[gougesSeen]);

            var skin = new SkinJob
            {
                origin = origin,
                restVertex = restVertex, restNormal = restNormal, restNode = restNode,
                bones = bones, weights = weights, anim = anim, anims = anims,
                pos = aircraft.pos, rotation = rotation, damage = aircraft.damage, burnt = aircraft.burnt, aflame = aircraft.aflame, dirt = aircraft.dirt, component = aircraft.component,
                vertex = vertex, normal = normal, colour = colour
            }.Schedule(vertex.Length, 512);
            new TearJob
            {
                tris = tris, restEdge = restEdge, triMesh = triMesh, vertex = vertex, bones = bones,
                component = aircraft.component, hidden = hidden, dirty = dirty, fragile = fragile, fresh = fresh
            }.Schedule(skin).Complete();
            Scraps();

            for (int c = 0; c < chunks.Count; c++)
            {
                Chunk chunk = chunks[c];
                chunk.mesh.SetVertices(vertex, chunk.start, chunk.count);
                chunk.mesh.SetNormals(normal, chunk.start, chunk.count);
                chunk.mesh.SetColors(colour, chunk.start, chunk.count);
                if (dirty[c] != 0)
                {
                    dirty[c] = 0;
                    var indices = new List<int>(chunk.triCount * 3);
                    for (int t = chunk.firstTri; t < chunk.firstTri + chunk.triCount; t++)
                    {
                        if (hidden[t] != 0) continue;
                        int3 tri = tris[t] - chunk.start;
                        indices.Add(tri.x);
                        indices.Add(tri.y);
                        indices.Add(tri.z);
                    }
                    chunk.mesh.SetTriangles(indices, 0, false);
                }
                // pieces of wreckage can be far apart, so never cull by a tight box
                chunk.mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 600f);
            }

            Gear(dt);
            wires.Update(dt);
            rotor?.Update(dt, rotation, restNode);
        }

        /// <summary>Takes a ragged bite out of the skin round a spot given in model space.</summary>
        void Gouge(float4 bite)
        {
            for (int t = 0; t < tris.Length; t++)
            {
                if (hidden[t] != 0) continue;
                int3 v = tris[t];
                Part part = aircraft.frame.part[bones[v.x].x];
                if (part != Part.WingL && part != Part.WingR) continue;
                float3 middle = (restVertex[v.x] + restVertex[v.y] + restVertex[v.z]) / 3f;
                float ragged = 0.55f + 0.7f * (math.hash(new int2(t, 3)) % 100u) / 100f;
                if (math.distance(middle, bite.xyz) > bite.w * ragged) continue;
                hidden[t] = 1;
                dirty[triMesh[t]] = 1;
                if (fresh.Length < fresh.Capacity) fresh.AddNoResize(t);
            }
        }

        /// <summary>A sample of the triangles that just went, so there is something to see flying off.</summary>
        void Scraps()
        {
            flakes.Clear();
            int step = math.max(1, fresh.Length / 70);
            for (int k = 0; k < fresh.Length; k += step)
            {
                int t = fresh[k];
                int3 v = tris[t];
                float3 middle = (vertex[v.x] + vertex[v.y] + vertex[v.z]) / 3f + (float3)aircraft.centre;
                flakes.Add(new Flake { at = middle, velocity = aircraft.vel[bones[v.x].x], kind = chunks[triMesh[t]].kind });
            }
        }

        void Animate(float dt)
        {
            Controls c = aircraft.controls;
            float flaps = aircraft.flaps;
            for (int e = 0; e < fanAngle.Length; e++)
            {
                float wanted = aircraft.engineRunning[e] ? 5f + aircraft.spool[e] * 32f : 0f;
                fanSpeed[e] = math.lerp(fanSpeed[e], wanted, math.saturate(dt * 0.8f));
                fanAngle[e] += fanSpeed[e] * dt;
            }

            anims[0] = float4x4.identity;
            if (aircraft.frame.helicopter)
            {
                for (int s = 1; s < anims.Length; s++) anims[s] = float4x4.identity;
                return;
            }
            if (motion != null)
            {
                AnimateMotion();
                return;
            }
            Turn(Surface.AileronL, -c.aileron * math.radians(22f));
            Turn(Surface.AileronR, c.aileron * math.radians(22f));
            Turn(Surface.ElevatorL, c.elevator * math.radians(24f));
            Turn(Surface.ElevatorR, c.elevator * math.radians(24f));
            Turn(Surface.Rudder, -c.rudder * math.radians(25f));
            var extend = new float3(0, -0.18f, -0.6f) * flaps;
            foreach (var s in new[] { Surface.FlapL, Surface.FlapR, Surface.FlapOuterL, Surface.FlapOuterR })
                Turn(s, -flaps * math.radians(30f), extend);
            anims[(int)Surface.Slat] = anims[(int)Surface.SlatR] = float4x4.Translate(new float3(0, -0.12f, 0.28f) * flaps);
            Turn(Surface.FanL, fanAngle[0]);
            Turn(Surface.FanR, -fanAngle[1]);
        }

        static float3 Vec(float[] v) => new float3(v[0], v[1], v[2]);

        void AnimateMotion()
        {
            var frame = aircraft.frame;
            Controls c = aircraft.controls;
            // the doors open to let the legs by and close again; the small ones behind the nose leg stay open while it is down
            float shut = math.saturate((1f - aircraft.gearUp) / math.max(1f - frame.legTo, 0.01f));
            float doors = math.saturate(aircraft.gearUp / math.max(frame.legFrom, 0.01f)) * shut;

            for (int s = 0; s < motion.slots.Length; s++)
            {
                MotionSlot slot = motion.slots[s];
                float3 h = Vec(slot.hinge), about = math.normalize(Vec(slot.axis));
                float k = 0f;
                string channel = slot.channel;
                if (channel.StartsWith("fan_"))
                {
                    int e = Airframe.EngineOf(channel);
                    quaternion spin = quaternion.AxisAngle(about, fanAngle[e]);
                    anims[s + 1] = float4x4.TRS(h - math.mul(spin, h), spin, 1f);
                    continue;
                }
                if (channel.StartsWith("door:")) k = doors;
                else if (channel.StartsWith("legdoor:")) k = shut;
                else if (channel == "flap") k = aircraft.flaps;
                else if (channel == "slat") k = aircraft.slatOut[(h.x < 0f ? 0 : 2) + (math.abs(h.x) > 8.2f ? 1 : 0)];
                else if (channel == "spoiler")
                    // raised as speed brakes, and partly on the dropping wing to help the ailerons
                    k = math.max(aircraft.spoilers, math.saturate(c.rollSpoiler * math.sign(h.x)) * 0.6f);
                else if (channel.StartsWith("aileron")) k = math.abs(h.x) > 14f ? c.aileron * c.outerAileron : c.aileron;
                else if (channel.StartsWith("elevator")) k = math.clamp(c.elevator, -1f, 1f);
                else if (channel == "rudder") k = c.rudder;
                k *= slot.drive;
                quaternion q = quaternion.AxisAngle(about, math.radians(slot.angle) * k);
                anims[s + 1] = float4x4.TRS(h - math.mul(q, h) + Vec(slot.slide) * k, q, 1f);
            }
        }

        void Turn(Surface surface, float angle, float3 shift = default)
        {
            int s = (int)surface;
            float3 h = hinge[s];
            quaternion q = quaternion.AxisAngle(math.lengthsq(axis[s]) > 0 ? axis[s] : new float3(1, 0, 0), angle);
            anims[s] = float4x4.TRS(h - math.mul(q, h) + shift, q, 1f);
        }

        float3 Point(int node, float3 model) => (float3)aircraft.pos[node] + math.rotate(rotation[node], model - restNode[node]);

        void Gear(float dt)
        {
            var frame = aircraft.frame;
            int firstSlot = 0;
            for (int l = 0; l < frame.gear.Count; l++)
            {
                GearLeg leg = frame.gear[l];
                float eased = frame.LegUp(aircraft.LegPosition(l));
                int hold = leg.anchorNodes[0];
                foreach (int n in leg.anchorNodes)
                    if (math.distance(frame.pos[n], leg.hinge) < math.distance(frame.pos[hold], leg.hinge)) hold = n;

                float3 w0 = (float3)aircraft.pos[leg.wheels[0]], w1 = (float3)aircraft.pos[leg.wheels[1]];
                float3 mid = 0;
                foreach (int node in leg.wheels) mid += (float3)aircraft.pos[node] / leg.wheels.Length;
                quaternion turn = math.mul(rotation[hold], quaternion.AxisAngle(leg.axis, leg.upAngle * eased));
                bool attached = aircraft.legAttached[l];
                float3 anchor = attached ? Point(hold, leg.hinge + leg.slide * eased) : mid - math.rotate(turn, leg.restWheelMid - leg.hinge);

                // swing the strut to meet the wheels wherever the physics has put them
                float3 predicted = anchor + math.rotate(turn, leg.restWheelMid - leg.hinge);
                quaternion align = Quaternion.FromToRotation(predicted - anchor, mid - anchor);
                quaternion strut = math.mul(align, turn);
                float3 squash = mid - (anchor + math.rotate(strut, leg.restWheelMid - leg.hinge));

                float3 axle = math.rotate(strut, frame.pos[leg.wheels[1]] - frame.pos[leg.wheels[0]]);
                quaternion tilt = Quaternion.FromToRotation(axle, w1 - w0);

                for (int w = 0; w < leg.wheels.Length; w++)
                {
                    int node = leg.wheels[w], slot = firstSlot + w;
                    float3 p = (float3)aircraft.pos[node];
                    float radius = frame.info[node].radius;
                    bool rolling = aircraft.LegPosition(l) < 0.05f && !aircraft.GearBuckled(l) && p.y - GroundField.BaseHeight(p.x, p.z) < radius + 0.15f;
                    wheelSpeed[slot] = rolling ? math.dot(aircraft.vel[node], aircraft.forward) / radius : wheelSpeed[slot] * math.exp(-dt * 0.4f);
                    wheelAngle[slot] += wheelSpeed[slot] * dt;
                }

                foreach (var piece in gearPieces)
                {
                    if (piece.leg != l) continue;
                    if (piece.wheel >= 0)
                    {
                        quaternion q = math.mul(math.mul(tilt, strut), quaternion.RotateX(wheelAngle[firstSlot + piece.wheel]));
                        float3 at = (float3)aircraft.pos[leg.wheels[piece.wheel]];
                        piece.transform.SetPositionAndRotation(at - math.rotate(q, piece.rest), q);
                    }
                    else
                    {
                        float3 at = anchor - math.rotate(strut, leg.hinge);
                        if (piece.lower) at += squash;
                        piece.transform.SetPositionAndRotation(at, strut);
                    }
                }
                firstSlot += leg.wheels.Length;
            }

            float closed = math.saturate((aircraft.gearUp - 0.78f) / 0.22f);
            foreach (var door in doors)
            {
                quaternion air = rotation[door.node];
                quaternion q = math.mul(air, quaternion.RotateZ(door.sign * closed * math.radians(88f)));
                float3 at = Point(door.node, door.hinge);
                door.transform.SetPositionAndRotation(at - math.rotate(q, door.hinge), q);
            }
        }

        public void Dispose()
        {
            wires.Dispose();
            rotor?.Dispose();
            DisposeData();
            if (fragile.IsCreated) { fragile.Dispose(); fresh.Dispose(); }
            foreach (var m in meshes) UnityEngine.Object.Destroy(m);
            foreach (var m in materials) UnityEngine.Object.Destroy(m);
            UnityEngine.Object.Destroy(root);
        }

        public void DisposeData()
        {
            if (restNode.IsCreated)
            {
                restNode.Dispose(); restVertex.Dispose(); restNormal.Dispose(); vertex.Dispose(); normal.Dispose();
                restEdge.Dispose(); colour.Dispose(); bones.Dispose(); weights.Dispose(); anim.Dispose();
                start.Dispose(); other.Dispose(); via.Dispose(); triMesh.Dispose();
                tris.Dispose(); hidden.Dispose(); triKey.Dispose(); dirty.Dispose(); rotation.Dispose(); anims.Dispose();
            }
        }
    }
}
