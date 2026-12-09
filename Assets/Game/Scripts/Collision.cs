using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// Stops the wreck passing through itself. Every node is kept outside every beam it did not start
    /// next to, so a wing that comes off and flies back over the fuselage hits it.
    /// </summary>
    public partial class Aircraft
    {
        /// <summary>Which separate piece each node belongs to (wheels aside).</summary>
        public NativeArray<int> component;
        public int pieceCount = 1;

        NativeArray<float3> restPos;
        NativeArray<byte> bulk;              // 1 cabin, 2 engine, 3 engine on its way past the wing
        NativeArray<int> stamp;
        NativeParallelMultiHashMap<int, int> grid;
        NativeList<int2> contacts;
        int[] parent;

        void BuildCollision()
        {
            int n = frame.pos.Count;
            component = new NativeArray<int>(n, Allocator.Persistent);
            restPos = new NativeArray<float3>(frame.pos.ToArray(), Allocator.Persistent);
            stamp = new NativeArray<int>(frame.beams.Count, Allocator.Persistent);
            grid = new NativeParallelMultiHashMap<int, int>(160000, Allocator.Persistent);
            contacts = new NativeList<int2>(12000, Allocator.Persistent);
            parent = new int[n];
            bulk = new NativeArray<byte>(n, Allocator.Persistent);
            for (int i = 0; i < n; i++)
                bulk[i] = (byte)(frame.part[i] <= Part.Tail ? 1 : IsEngine(frame.part[i]) ? 2 : 0);
            Split();
        }

        int Root(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }

        /// <summary>Works out which nodes are still joined to which.</summary>
        void Split()
        {
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            for (int b = 0; b < beams.Length; b++)
            {
                Beam beam = beams[b];
                if (beam.broken == 0 && beam.kind != (int)BeamKind.Strut && beam.kind != (int)BeamKind.Axle)
                    parent[Root(beam.a)] = Root(beam.b);
            }
            int pieces = 0;
            for (int i = 0; i < parent.Length; i++)
            {
                component[i] = Root(i);
                if (component[i] == i && frame.part[i] != Part.Gear) pieces++;
            }
            pieceCount = pieces;

            if (frame.looseDrag == null) return;
            // pieces that have come away tumble, so they drag like the bluff lumps they are
            int body = component[frame.rings[ringMid][0]];
            for (int i = 0; i < component.Length; i++)
            {
                if (component[i] == body || frame.info[i].wheel != 0) continue;
                NodeInfo node = info[i];
                node.drag = frame.looseDrag[i];
                info[i] = node;
            }
        }

        /// <summary>Lists which nodes could touch which beams during the coming step.</summary>
        void FindContacts(float dt)
        {
            contacts.Clear();
            // an airframe in one sound piece never touches itself
            if (pieceCount < 2 && brokenCount < 30) return;
            new FindContactsJob
            {
                pos = pos, vel = vel, rest = restPos, beams = beams, info = info, component = component,
                drift = velocity, dt = dt, grid = grid, stamp = stamp, contacts = contacts, bulk = bulk
            }.Run();
        }

        void DisposeCollision()
        {
            if (!component.IsCreated) return;
            component.Dispose();
            restPos.Dispose();
            stamp.Dispose();
            grid.Dispose();
            contacts.Dispose();
            bulk.Dispose();
        }
    }

    [BurstCompile]
    struct FindContactsJob : IJob
    {
        public const float Radius = 0.55f;
        const float Cell = 2.5f;

        [ReadOnly] public NativeArray<double3> pos;
        [ReadOnly] public NativeArray<float3> vel, rest;
        [ReadOnly] public NativeArray<Beam> beams;
        [ReadOnly] public NativeArray<NodeInfo> info;
        [ReadOnly] public NativeArray<int> component;
        [ReadOnly] public NativeArray<byte> bulk;
        public float3 drift;
        public float dt;
        public NativeParallelMultiHashMap<int, int> grid;
        public NativeArray<int> stamp;
        public NativeList<int2> contacts;

        static int Key(int x, int y, int z) => (x * 73856093) ^ (y * 19349663) ^ (z * 83492791);

        static float Distance(float3 p, float3 a, float3 b)
        {
            float3 along = b - a;
            float t = math.saturate(math.dot(p - a, along) / math.max(math.lengthsq(along), 1e-6f));
            return math.distance(p, a + along * t);
        }

        public void Execute()
        {
            grid.Clear();
            for (int b = 0; b < stamp.Length; b++) stamp[b] = 0;
            double3 origin = pos[0];

            int room = grid.Capacity;
            for (int b = 0; b < beams.Length; b++)
            {
                Beam beam = beams[b];
                if (beam.broken != 0 || beam.kind > (int)BeamKind.Spar) continue;
                float3 a = (float3)(pos[beam.a] - origin), c = (float3)(pos[beam.b] - origin);
                if (math.lengthsq(c - a) > 3.8f * 3.8f) continue;
                float3 ma = a + (vel[beam.a] - drift) * dt, mc = c + (vel[beam.b] - drift) * dt;
                int3 lo = (int3)math.floor((math.min(math.min(a, c), math.min(ma, mc)) - Radius) / Cell);
                int3 hi = (int3)math.floor((math.max(math.max(a, c), math.max(ma, mc)) + Radius) / Cell);
                int3 span = hi - lo + 1;
                int cells = span.x * span.y * span.z;
                if (cells > 48 || cells > room) continue;
                room -= cells;
                for (int x = lo.x; x <= hi.x; x++)
                    for (int y = lo.y; y <= hi.y; y++)
                        for (int z = lo.z; z <= hi.z; z++) grid.Add(Key(x, y, z), b);
            }

            for (int i = 0; i < pos.Length; i++)
            {
                if (info[i].solid == 0) continue;
                float3 p = (float3)(pos[i] - origin);
                float3 to = p + (vel[i] - drift) * dt;
                int3 lo = (int3)math.floor(math.min(p, to) / Cell), hi = (int3)math.floor(math.max(p, to) / Cell);
                int3 span = hi - lo + 1;
                if (span.x * span.y * span.z > 48) continue;
                for (int x = lo.x; x <= hi.x; x++)
                    for (int y = lo.y; y <= hi.y; y++)
                        for (int z = lo.z; z <= hi.z; z++)
                        {
                            if (!grid.TryGetFirstValue(Key(x, y, z), out int b, out var it)) continue;
                            do
                            {
                                if (stamp[b] == i + 1) continue;
                                stamp[b] = i + 1;
                                Beam beam = beams[b];
                                if (beam.a == i || beam.b == i) continue;
                                int mine = bulk[i], theirs = bulk[beam.a];
                                if (mine == 3 || theirs == 3) continue;
                                // an engine and the cabin meeting at speed: Ram() cuts the way through instead
                                if (mine + theirs == 3 && mine > 0 && theirs > 0
                                    && math.lengthsq(vel[i] - (vel[beam.a] + vel[beam.b]) * 0.5f) > Aircraft.RamSpeed * Aircraft.RamSpeed) continue;
                                // neighbours as built never push each other, or every tear would blow itself apart
                                bool joined = component[i] == component[beam.a];
                                if (Distance(rest[i], rest[beam.a], rest[beam.b]) < (joined ? 3.4f : 1.1f)) continue;
                                float closing = math.length(vel[i] - (vel[beam.a] + vel[beam.b]) * 0.5f) * dt;
                                if (Distance(p, (float3)(pos[beam.a] - origin), (float3)(pos[beam.b] - origin)) > Radius + 0.1f + closing) continue;
                                if (contacts.Length < contacts.Capacity) contacts.AddNoResize(new int2(i, b));
                            }
                            while (grid.TryGetNextValue(out b, ref it));
                        }
            }
        }
    }
}
