using System.Collections.Generic;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// What a failed engine looks like: blades missing from the fan, the hole torn out through the
    /// cowling with its edges peeled back, the slash where a piece went into the plane, and the bare
    /// fan left behind when the inlet goes.
    /// </summary>
    public partial class PlaneView
    {
        struct Blade { public int engine, firstTri, triCount; public bool hubPiece; }

        readonly List<Blade> blades = new List<Blade>();
        int rupturesSeen;
        int inletsTorn;          // one bit per engine

        void NoteBlade(string name, int firstTri, int triCount)
        {
            bool hubPiece = name.StartsWith("Engine_Spinner") || name.StartsWith("Engine_Spiral");
            if (!hubPiece && !name.StartsWith("Engine_Fan_Blade")) return;
            int engine = Airframe.EngineOf(name);
            blades.Add(new Blade { engine = engine, firstTri = firstTri, triCount = triCount, hubPiece = hubPiece });
        }

        void Ruptures()
        {
            for (; rupturesSeen < aircraft.ruptures.Count; rupturesSeen++)
            {
                Aircraft.Rupture r = aircraft.ruptures[rupturesSeen];
                DropBlades(r);
                OpenCowl(r);
                if (r.node >= 0) Punch(r);
            }
            for (int e = 0; e < fanAngle.Length; e++)
                if (aircraft.InletGone(e) && (inletsTorn & (1 << e)) == 0)
                {
                    inletsTorn |= 1 << e;
                    TearInlet(e);
                }
        }

        void Hide(int t)
        {
            if (hidden[t] != 0) return;
            hidden[t] = 1;
            dirty[triMesh[t]] = 1;
            if (fresh.Length < fresh.Capacity) fresh.AddNoResize(t);
        }

        float3 RestMiddle(int t)
        {
            int3 v = tris[t];
            return (restVertex[v.x] + restVertex[v.y] + restVertex[v.z]) / 3f;
        }

        static float Ragged(int t, int salt) => (math.hash(new int2(t, salt)) % 1000u) / 1000f;

        static float3 Across(float3 way, float3 axis) => math.normalizesafe(way - axis * math.dot(way, axis), new float3(0, 1, 0));

        /// <summary>The blades facing the way the debris went are the ones that left.</summary>
        void DropBlades(Aircraft.Rupture r)
        {
            float3 side = Across(r.way, r.axis);
            var facing = new List<(float dot, int index)>();
            for (int i = 0; i < blades.Count; i++)
            {
                Blade blade = blades[i];
                if (blade.engine != r.engine) continue;
                if (r.disc)
                {
                    for (int t = blade.firstTri; t < blade.firstTri + blade.triCount; t++) Hide(t);
                    continue;
                }
                if (blade.hubPiece || hidden[blade.firstTri] != 0) continue;
                float3 middle = 0;
                for (int t = blade.firstTri; t < blade.firstTri + blade.triCount; t++) middle += RestMiddle(t) / blade.triCount;
                // where it is now, with the fan turned to its present angle
                middle = math.transform(anims[anim[tris[blade.firstTri].x]], middle);
                facing.Add((math.dot(Across(middle - r.hub, r.axis), side), i));
            }
            facing.Sort((a, b) => b.dot.CompareTo(a.dot));
            for (int k = 0; k < 3 && k < facing.Count; k++)
            {
                Blade blade = blades[facing[k].index];
                for (int t = blade.firstTri; t < blade.firstTri + blade.triCount; t++) Hide(t);
            }
        }

        /// <summary>A ragged hole out through the nacelle, the metal round it bent outwards.</summary>
        void OpenCowl(Aircraft.Rupture r)
        {
            int key = Parts.Key(PartKind.Engine, 0, r.engine);
            float3 side = Across(r.way, r.axis);
            float inner = aircraft.FanRadius(r.engine) * 0.9f, outer = aircraft.FanRadius(r.engine) * 1.55f;
            float width = r.disc ? 0.6f : 0.42f;      // half the hole's width, in radians round the engine

            // how far from the middle of the hole a point is: 1 at its edge
            float Reach(float3 p, out float3 radial)
            {
                float3 rel = p - r.hub;
                float along = math.dot(rel, r.axis);
                radial = rel - r.axis * along;
                float radius = math.length(radial);
                if (radius < inner || radius > outer) return 100f;
                radial /= radius;
                float off = math.acos(math.clamp(math.dot(radial, side), -1f, 1f));
                return math.length(new float2(off / width, (along + 0.2f) / 0.8f));
            }

            var rim = new HashSet<int>();
            for (int t = 0; t < tris.Length; t++)
            {
                if (triKey[t] != key || hidden[t] != 0 || anim[tris[t].x] != 0) continue;
                float reach = Reach(RestMiddle(t), out _);
                if (reach < 0.65f + 0.6f * Ragged(t, 11)) Hide(t);
                else if (reach < 2.2f)
                {
                    rim.Add(tris[t].x);
                    rim.Add(tris[t].y);
                    rim.Add(tris[t].z);
                }
            }

            var moved = new HashSet<int>();
            foreach (int v in rim)
            {
                float3 p = restVertex[v];
                float reach = Reach(p, out float3 radial);
                float lift = math.saturate(1f - (reach - 0.8f) / 1.1f);
                if (lift <= 0f) continue;
                // by position, so that points shared across a seam move together
                float jag = (math.hash((int3)math.round(p * 25f)) % 1000u) / 1000f;
                restVertex[v] = p + radial * (lift * (0.12f + 0.5f * jag));
                moved.Add(v);
            }
            Remeasure(moved);
        }

        /// <summary>Metal bent on purpose must not then count as torn for being stretched.</summary>
        void Remeasure(HashSet<int> moved)
        {
            if (moved.Count == 0) return;
            for (int t = 0; t < tris.Length; t++)
            {
                int3 v = tris[t];
                if (!moved.Contains(v.x) && !moved.Contains(v.y) && !moved.Contains(v.z)) continue;
                restEdge[t] = new float3(math.distance(restVertex[v.x], restVertex[v.y]),
                    math.distance(restVertex[v.y], restVertex[v.z]), math.distance(restVertex[v.z], restVertex[v.x]));
            }
        }

        /// <summary>
        /// The slash where a piece went in: longer than it is tall, with an irregular outline and
        /// the edges driven inwards.
        /// </summary>
        void Punch(Aircraft.Rupture r)
        {
            int family = Family(aircraft.frame.part[r.node]);
            float size = (r.struck == Aircraft.Struck.Fuselage ? 0.6f : 0.52f) * (r.disc ? 1.25f : 1f);
            // the skin lies roughly square to the way the piece came
            float3 along = math.normalizesafe(new float3(0, 0, 1) - r.way * r.way.z, new float3(0, 0, 1));
            float3 across = math.cross(r.way, along);
            float seed = math.hash(new int2(r.node, r.engine)) % 97u;

            // where a point is against the outline: under 1 is inside the hole
            float Out(float3 p)
            {
                float3 d = p - r.at;
                if (math.abs(math.dot(d, r.way)) > 1.1f) return 100f;
                float u = math.dot(d, along) / 1.7f, v = math.dot(d, across);
                float angle = math.atan2(v, u);
                float edge = size * (0.9f + 0.55f * noise.snoise(new float2(math.cos(angle), math.sin(angle)) * 2.4f + seed));
                return math.length(new float2(u, v)) / edge;
            }

            bool Struck(int t) => hidden[t] == 0 && triKey[t] >= 0        // the cabin stays, to be seen through the hole
                && Family(aircraft.frame.part[bones[tris[t].x].x]) == family;
            int3 Spot(float3 p) => (int3)math.round(p * 200f);

            var cut = new HashSet<int3>();
            for (int t = 0; t < tris.Length; t++)
            {
                if (!Struck(t) || Out(RestMiddle(t)) >= 1f) continue;
                for (int k = 0; k < 3; k++) cut.Add(Spot(restVertex[tris[t][k]]));
                Hide(t);
            }

            // pull what is left of the edge onto the outline, or it keeps the saw teeth of the mesh
            var moved = new HashSet<int>();
            for (int t = 0; t < tris.Length; t++)
            {
                if (!Struck(t)) continue;
                for (int k = 0; k < 3; k++)
                {
                    int v = tris[t][k];
                    float3 p = restVertex[v];
                    if (moved.Contains(v) || !cut.Contains(Spot(p))) continue;
                    float jag = (math.hash(Spot(p)) % 1000u) / 1000f;
                    float3 d = p - r.at;
                    float deep = math.dot(d, r.way);
                    float factor = math.clamp((0.92f + 0.3f * jag) / math.max(Out(p), 0.01f), 0.7f, 1.4f);
                    restVertex[v] = r.at + (d - r.way * deep) * factor + r.way * (deep + 0.04f + 0.2f * jag);
                    moved.Add(v);
                }
            }
            Remeasure(moved);
        }

        void TearInlet(int e)
        {
            int key = Parts.Key(PartKind.Engine, 0, e);
            float3 hub = aircraft.FanHub(e);
            float3 axis = math.normalize(aircraft.frame.pos[aircraft.frame.engines[e].front] - aircraft.frame.pos[aircraft.frame.engines[e].back]);
            float inner = aircraft.FanRadius(e) * 0.85f, outer = aircraft.FanRadius(e) * 1.55f;
            int3 Spot(float3 p) => (int3)math.round(p * 200f);
            var cut = new HashSet<int3>();
            for (int t = 0; t < tris.Length; t++)
            {
                if (triKey[t] != key || anim[tris[t].x] != 0) continue;
                float3 rel = RestMiddle(t) - hub;
                float along = math.dot(rel, axis);
                float radius = math.length(rel - axis * along);
                if (radius <= inner || radius >= outer || along <= 0.02f + 0.3f * Ragged(t, 23)) continue;
                for (int k = 0; k < 3; k++) cut.Add(Spot(restVertex[tris[t][k]]));
                Hide(t);
            }

            // torn, not sawn: what is left of the edge goes in and out and curls back
            var moved = new HashSet<int>();
            for (int t = 0; t < tris.Length; t++)
            {
                if (triKey[t] != key || hidden[t] != 0 || anim[tris[t].x] != 0) continue;
                for (int k = 0; k < 3; k++)
                {
                    int v = tris[t][k];
                    float3 p = restVertex[v];
                    if (moved.Contains(v) || !cut.Contains(Spot(p))) continue;
                    // by direction round the engine, so inner and outer skins tear in the same places
                    float3 rel = p - hub;
                    float3 radial = math.normalizesafe(rel - axis * math.dot(rel, axis));
                    float jag = (math.hash((int3)math.round(radial * 9f)) % 1000u) / 1000f;
                    float curl = (math.hash((int3)math.round(radial * 9f) + 7) % 1000u) / 1000f;
                    restVertex[v] = p + axis * (jag * 0.75f - 0.4f) + radial * (curl * 0.22f - 0.04f);
                    moved.Add(v);
                }
            }
            Remeasure(moved);
        }
    }
}
