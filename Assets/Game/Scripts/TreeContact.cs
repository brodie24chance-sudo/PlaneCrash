using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// Running into trees. The trunks near the aircraft are handed to the physics, where they stop any
    /// member that meets them until they have taken more than they can bear and snap.
    /// </summary>
    public partial class Aircraft
    {
        const int MaxTrunks = 192;
        static readonly Unity.Profiling.ProfilerMarker brushing = new Unity.Profiling.ProfilerMarker("PC.Brush");

        public struct TreeHit
        {
            public float3 at, velocity;
            public int node;             // the node that took the blow, -1 for a brush through the branches
            public float speed, size;
            public bool felled;
        }

        /// <summary>The woods this aircraft can run into. Left empty, there are none.</summary>
        public Forest forest;
        public readonly List<TreeHit> treeHits = new List<TreeHit>();

        NativeArray<float4> trunks;                  // x, ground height, z, size
        NativeArray<float> trunkTaken;
        NativeArray<float4> trunkHit;                // where it was hit hardest this step, and how fast
        NativeArray<int> trunkNode;
        NativeList<int2> treePairs;                  // beam and trunk that may meet this step
        NativeArray<float> struck;                   // like slam, for trunks: parts joints, but sets nothing off

        readonly List<(Forest.Wood wood, int tree)> gathered = new List<(Forest.Wood, int)>();
        readonly HashSet<int2> low = new HashSet<int2>();
        readonly HashSet<long> cells = new HashSet<long>();

        void BuildTrees()
        {
            trunks = new NativeArray<float4>(MaxTrunks, Allocator.Persistent);
            trunkTaken = new NativeArray<float>(MaxTrunks, Allocator.Persistent);
            trunkHit = new NativeArray<float4>(MaxTrunks, Allocator.Persistent);
            trunkNode = new NativeArray<int>(MaxTrunks, Allocator.Persistent);
            treePairs = new NativeList<int2>(16384, Allocator.Persistent);
            struck = new NativeArray<float>(pos.Length, Allocator.Persistent);
        }

        void DisposeTrees()
        {
            if (!trunks.IsCreated) return;
            trunks.Dispose();
            trunkTaken.Dispose();
            trunkHit.Dispose();
            trunkNode.Dispose();
            treePairs.Dispose();
            struck.Dispose();
        }

        void GatherTrees(float dt)
        {
            treeHits.Clear();
            treePairs.Clear();
            gathered.Clear();
            for (int i = 0; i < struck.Length; i++) struck[i] = 0f;
            if (forest == null) return;

            // squares of ground with something low enough over them to hit a tree
            low.Clear();
            cells.Clear();
            for (int i = 0; i < pos.Length; i++)
            {
                float3 p = (float3)pos[i];
                if (p.y - soil[i].x > 15f && p.y - GroundField.BaseHeight(p.x, p.z) > 15f) continue;
                low.Add((int2)math.floor(p.xz / 6f));
            }
            if (low.Count == 0) return;
            foreach (int2 square in low)
                for (int c = 0; c < 4; c++)
                {
                    float2 corner = ((float2)square + new float2(c & 1, c >> 1) * 3f - 1f) * 6f;
                    int cx = (int)math.floor(corner.x / Forest.Cell), cz = (int)math.floor(corner.y / Forest.Cell);
                    if (!cells.Add(Forest.Key(cx, cz))) continue;
                    Forest.Wood wood = forest.At(cx, cz);
                    for (int t = 0; t < wood.trees.Length && gathered.Count < MaxTrunks; t++)
                    {
                        if (wood.down[t]) continue;
                        Trunk tree = wood.trees[t];
                        int2 at = (int2)math.floor(new float2(tree.x, tree.z) / 6f);
                        bool near = false;
                        for (int x = -1; x <= 1 && !near; x++)
                            for (int z = -1; z <= 1 && !near; z++)
                                near = low.Contains(at + new int2(x, z));
                        if (!near) continue;
                        int n = gathered.Count;
                        trunks[n] = new float4(tree.x, tree.y, tree.z, tree.size);
                        trunkTaken[n] = wood.taken[t];
                        trunkHit[n] = 0f;
                        gathered.Add((wood, t));
                    }
                }
            if (gathered.Count == 0) return;

            new TreePairsJob
            {
                dt = dt, count = gathered.Count, trunks = trunks, pos = pos, vel = vel, beams = beams, pairs = treePairs
            }.Run();
        }

        void AfterTrees(float dt)
        {
            for (int n = 0; n < gathered.Count; n++)
            {
                (Forest.Wood wood, int t) = gathered[n];
                wood.taken[t] = trunkTaken[n];
                float size = trunks[n].w;
                float speed = trunkHit[n].w;
                bool felled = trunkTaken[n] >= Forest.Strength(size);
                if (felled && !wood.down[t])
                {
                    wood.down[t] = true;
                    float3 v = speed > 0f ? vel[trunkNode[n]] : velocity;
                    v.y = 0f;
                    float3 way = math.normalizesafe(v, new float3(1, 0, 0));
                    forest.falls.Add(new Forest.Fall { wood = wood.key, tree = t, way = way });
                    if (speed <= 0f) trunkHit[n] = new float4(trunks[n].x, trunks[n].y + 2f, trunks[n].z, 1f);
                }
                if (trunkHit[n].w <= 3f && !felled) continue;
                int node = speed > 0f ? trunkNode[n] : -1;
                treeHits.Add(new TreeHit
                {
                    at = trunkHit[n].xyz, velocity = node < 0 ? velocity : vel[node], node = node, speed = speed, size = size, felled = felled
                });
            }
            TreeCuts();
            using (brushing.Auto()) Brush(dt);
        }

        /// <summary>
        /// A trunk is a narrow thing: it goes through the airframe where it meets it and does not jar the
        /// rest. A wing loses what is outboard of the strike, the fuselage can crack at the nearest seam.
        /// </summary>
        void TreeCuts()
        {
            foreach (TreeHit hit in treeHits)
            {
                if (hit.node < 0) continue;
                Part part = frame.part[hit.node];
                bool wing = part == Part.WingL || part == Part.WingR;
                if (!wing && part > Part.Tail) continue;
                // a thin tree gives way before it can do the worst
                float bite = hit.speed * math.saturate((hit.size - 0.4f) / 0.6f);
                float3 at = frame.pos[hit.node];

                Joint cut = null;
                float best = -1e9f;
                foreach (Joint joint in frame.joints)
                {
                    if (joint.a1 == null || joint.b0 == null) continue;
                    if (wing ? !joint.name.Contains("wing") : !joint.name.StartsWith("fuselage")) continue;
                    float3 seam = 0f;
                    foreach (int n in joint.a1) seam += frame.pos[n];
                    foreach (int n in joint.b0) seam += frame.pos[n];
                    seam /= joint.a1.Length + joint.b0.Length;
                    if (wing && math.sign(seam.x) != math.sign(at.x)) continue;
                    // wing: the outermost seam inboard of the strike (the root if it is inboard of them all)
                    float score = !wing ? -math.abs(seam.z - at.z)
                                  : math.abs(seam.x) <= math.abs(at.x) + 0.5f ? math.abs(seam.x) : -1000f - math.abs(seam.x);
                    if (score <= best) continue;
                    best = score;
                    cut = joint;
                }
                if (cut == null || cut.torn || (!wing && best < -8f)) continue;
                float needs = !wing ? 55f : cut.name.EndsWith("outer") ? 28f : cut.name.EndsWith("middle") ? 40f : 52f;
                if (bite < needs) continue;
                cut.torn = true;
                cut.rate = bite > needs * 1.4f ? 60f : 18f;
                if (cut.takes != null) cut.takes.torn = true;
            }
        }

        /// <summary>Branches are no trunk: they drag at what passes through and shed a lot of green.</summary>
        void Brush(float dt)
        {
            if (gathered.Count == 0) return;
            int shed = 0;
            for (int i = 0; i < pos.Length; i += 2)
            {
                float3 p = (float3)pos[i];
                float3 v = vel[i];
                if (math.lengthsq(v) < 100f) continue;
                for (int n = 0; n < gathered.Count; n++)
                {
                    float4 tree = trunks[n];
                    float2 off = p.xz - tree.xz;
                    float up = p.y - tree.y;
                    if (up < 1.8f * tree.w || up > 8.6f * tree.w || math.lengthsq(off) > 2.2f * tree.w * tree.w) continue;
                    vel[i] = v * math.max(1f - dt * 0.25f, 0f);
                    if (shed < 5 && (i + (int)(p.x * 3f)) % 7 == 0)
                    {
                        shed++;
                        treeHits.Add(new TreeHit { at = p, velocity = v, node = -1, size = tree.w });
                    }
                    break;
                }
            }
        }
    }

    /// <summary>Which members are close enough to which trunk to be worth checking every substep.</summary>
    [BurstCompile]
    struct TreePairsJob : IJob
    {
        public float dt;
        public int count;
        [ReadOnly] public NativeArray<float4> trunks;
        [ReadOnly] public NativeArray<double3> pos;
        [ReadOnly] public NativeArray<float3> vel;
        [ReadOnly] public NativeArray<Beam> beams;
        public NativeList<int2> pairs;

        public void Execute()
        {
            for (int b = 0; b < beams.Length; b++)
            {
                Beam beam = beams[b];
                if (beam.broken != 0) continue;
                float3 p = (float3)pos[beam.a], q = (float3)pos[beam.b];
                // the ground it covers this step, plus a trunk's width
                float3 to = vel[beam.a] * dt, on = vel[beam.b] * dt;
                float2 lo = math.min(math.min(p.xz, p.xz + to.xz), math.min(q.xz, q.xz + on.xz)) - 0.9f;
                float2 hi = math.max(math.max(p.xz, p.xz + to.xz), math.max(q.xz, q.xz + on.xz)) + 0.9f;
                float bottom = math.min(p.y, q.y) + math.min(math.min(to.y, on.y), 0f);
                for (int t = 0; t < count; t++)
                {
                    float4 tree = trunks[t];
                    if (tree.x < lo.x || tree.x > hi.x || tree.z < lo.y || tree.z > hi.y || bottom > tree.y + 8f * tree.w) continue;
                    if (pairs.Length >= pairs.Capacity) return;
                    pairs.AddNoResize(new int2(b, t));
                }
            }
        }
    }

    public partial struct StepJob
    {
        [ReadOnly] public NativeArray<float4> trunks;
        public NativeArray<float> trunkTaken, struck;
        public NativeArray<float4> trunkHit;
        public NativeArray<int> trunkNode;
        [ReadOnly] public NativeArray<int2> treePairs;

        void Trees(float h)
        {
            for (int k = 0; k < treePairs.Length; k++)
            {
                int index = treePairs[k].x, t = treePairs[k].y;
                float4 tree = trunks[t];
                float strength = Forest.Strength(tree.w);
                if (trunkTaken[t] >= strength) continue;
                Beam beam = beams[index];
                if (beam.broken != 0) continue;
                int a = beam.a, b = beam.b;
                double3 pa = pos[a], pb = pos[b], axis = new double3(tree.x, 0.0, tree.z);

                // the closest the member comes to the trunk, seen from above
                float2 ra = (float2)(pa.xz - axis.xz), rb = (float2)(pb.xz - axis.xz);
                float2 along = rb - ra;
                float u = math.saturate(math.dot(-ra, along) / math.max(math.lengthsq(along), 1e-6f));
                float2 near = ra + along * u;
                float dist = math.length(near);
                float radius = 0.38f * tree.w + 0.12f;
                // which side it was on a moment ago, so something moving fast is not let through
                float2 was = math.lerp((float2)(prev[a].xz - axis.xz), (float2)(prev[b].xz - axis.xz), u);
                bool crossed = math.dot(near, was) < 0f && math.lengthsq(was) > 1e-4f && math.lengthsq(near) < 4f;
                if (!crossed && dist >= radius) continue;
                float up = (float)math.lerp(pa.y, pb.y, (double)u) - tree.y;
                if (up < -0.5f || up > 7.6f * tree.w) continue;

                float2 n = crossed ? math.normalize(was) : dist > 1e-3f ? near / dist : math.normalizesafe(was, new float2(1, 0));
                if (crossed) dist = -dist;
                float2 move = math.lerp((float2)(pa.xz - prev[a].xz), (float2)(pb.xz - prev[b].xz), u);
                float closing = math.max(-math.dot(move, n), 0f);
                float push = math.min(radius - dist, closing + 3f * h);
                float wa = invMass[a], wb = invMass[b];
                float lambda = push / math.max(wa * (1f - u) * (1f - u) + wb * u * u, 1e-9f);
                float left = strength - trunkTaken[t];
                float impulse = lambda / h;
                if (impulse >= left)
                {
                    // snapped. Written past the mark so rounding cannot leave it a hair short for ever
                    lambda = left * h;
                    trunkTaken[t] = strength * 1.01f;
                }
                else trunkTaken[t] += impulse;
                double3 out3 = new double3(n.x, 0.0, n.y);
                pos[a] = pa + out3 * (double)(lambda * wa * (1f - u));
                pos[b] = pb + out3 * (double)(lambda * wb * u);

                // a tree strike is a knock like any other: the airframe is a soft body again
                hold = 0f;
                shapeOut[0] = 1f;
                float speed = closing / h;
                int worst = u < 0.5f ? a : b;
                if (speed > trunkHit[t].w)
                {
                    trunkHit[t] = new float4((float)axis.x + n.x * radius, tree.y + up, (float)axis.z + n.y * radius, speed);
                    trunkNode[t] = worst;
                }
                if (speed < 12f) continue;
                float hurt = math.min((speed - 12f) * 0.006f, 0.45f);
                damage[a] = math.min(damage[a] + hurt * (1f - u), 1.5f);
                damage[b] = math.min(damage[b] + hurt * u, 1.5f);
                struck[a] = math.max(struck[a], speed * math.saturate(1.4f - u));
                struck[b] = math.max(struck[b], speed * math.saturate(0.4f + u));
            }
        }
    }
}
