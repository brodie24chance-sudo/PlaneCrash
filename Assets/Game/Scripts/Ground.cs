using Unity.Collections;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// The world's ground: a natural height function plus sparse 0.5 m deformation tiles for craters and furrows.
    /// Used by the physics job and by the renderer, so what you see is what you hit.
    /// </summary>
    public struct GroundField
    {
        public const float TileSize = 64f;
        public const int Cells = 128;
        public const int Stride = Cells + 1;
        public const float CellSize = TileSize / Cells;
        public const int Grid = 512;                 // tiles across, centred on the origin
        public const int MaxTiles = 192;
        public const float RunwayHalfWidth = 24f;
        public const float RunwayHalfLength = 1500f;
        public const float MaxDepth = 2.6f;

        public NativeArray<int> index;               // tile grid -> slot, -1 when untouched
        public NativeArray<float> delta;             // height change per slot
        public NativeArray<int2> coords;             // slot -> tile coordinate
        public NativeArray<int> version;             // slot -> change counter, for the renderer
        public NativeArray<int> used;

        public static GroundField Create()
        {
            var g = new GroundField
            {
                index = new NativeArray<int>(Grid * Grid, Allocator.Persistent),
                delta = new NativeArray<float>(MaxTiles * Stride * Stride, Allocator.Persistent),
                coords = new NativeArray<int2>(MaxTiles, Allocator.Persistent),
                version = new NativeArray<int>(MaxTiles, Allocator.Persistent),
                used = new NativeArray<int>(1, Allocator.Persistent)
            };
            for (int i = 0; i < g.index.Length; i++) g.index[i] = -1;
            return g;
        }

        public void Clear()
        {
            for (int s = 0; s < used[0]; s++)
            {
                int2 c = coords[s] + Grid / 2;
                index[c.y * Grid + c.x] = -1;
                for (int i = s * Stride * Stride; i < (s + 1) * Stride * Stride; i++) delta[i] = 0f;
                version[s] = 0;
            }
            used[0] = 0;
        }

        public void Dispose()
        {
            if (!index.IsCreated) return;
            index.Dispose();
            delta.Dispose();
            coords.Dispose();
            version.Dispose();
            used.Dispose();
        }

        public static bool IsRunway(float x, float z)
        {
            return math.abs(x) < RunwayHalfWidth && math.abs(z) < RunwayHalfLength;
        }

        /// <summary>Height of the untouched landscape. The airfield around the origin is dead flat.</summary>
        public static float BaseHeight(float x, float z)
        {
            float2 box = new float2(math.abs(x) - 170f, math.abs(z) - 1750f);
            float away = math.length(math.max(box, 0f));
            if (away <= 0f) return 0f;

            float2 p = new float2(x, z);
            float h = noise.snoise(p / 2600f) * 90f
                    + noise.snoise(p / 950f + 17.3f) * 34f
                    + noise.snoise(p / 290f + 41.7f) * 7f
                    + noise.snoise(p / 75f + 7.1f) * 1.1f;
            h += 35f;

            // ridged mountains well away from the field
            float far = math.smoothstep(3500f, 8500f, math.length(new float2(x * 1.35f, z * 0.6f)));
            if (far > 0f)
            {
                float ridge = 1f - math.abs(noise.snoise(p / 4200f + 3.9f));
                float rough = 1f - math.abs(noise.snoise(p / 1400f + 11.2f));
                h += far * (ridge * ridge * ridge * 620f + rough * rough * 150f);
            }
            return h * math.smoothstep(0f, 900f, away);
        }

        int Slot(int tx, int tz)
        {
            int gx = tx + Grid / 2, gz = tz + Grid / 2;
            if (gx < 0 || gz < 0 || gx >= Grid || gz >= Grid) return -1;
            return index[gz * Grid + gx];
        }

        public float Delta(float x, float z)
        {
            int tx = (int)math.floor(x / TileSize), tz = (int)math.floor(z / TileSize);
            int slot = Slot(tx, tz);
            if (slot < 0) return 0f;
            float lx = (x - tx * TileSize) / CellSize, lz = (z - tz * TileSize) / CellSize;
            int cx = math.clamp((int)lx, 0, Cells - 1), cz = math.clamp((int)lz, 0, Cells - 1);
            float fx = lx - cx, fz = lz - cz;
            int o = slot * Stride * Stride + cz * Stride + cx;
            return math.lerp(math.lerp(delta[o], delta[o + 1], fx), math.lerp(delta[o + Stride], delta[o + Stride + 1], fx), fz);
        }

        public float Height(float x, float z) => BaseHeight(x, z) + Delta(x, z);

        /// <summary>Pushes the soil down to <paramref name="depth"/> (negative) and heaps a rim around it.</summary>
        public void Press(float x, float z, float depth, float radius)
        {
            if (IsRunway(x, z)) return;
            depth = math.max(depth, -MaxDepth);
            float outer = radius * 1.9f;
            int x0 = (int)math.floor((x - outer) / CellSize), x1 = (int)math.ceil((x + outer) / CellSize);
            int z0 = (int)math.floor((z - outer) / CellSize), z1 = (int)math.ceil((z + outer) / CellSize);
            for (int gz = z0; gz <= z1; gz++)
            {
                for (int gx = x0; gx <= x1; gx++)
                {
                    float d = math.length(new float2(gx * CellSize - x, gz * CellSize - z));
                    if (d >= outer) continue;
                    float target;
                    bool dig = d < radius;
                    if (dig) target = depth * (1f - (d * d) / (radius * radius));
                    else target = math.min(-depth * 0.22f, 0.4f) * math.sin(math.PI * (d - radius) / (outer - radius));

                    int tx = FloorDiv(gx, Cells), tz = FloorDiv(gz, Cells);
                    int lx = gx - tx * Cells, lz = gz - tz * Cells;
                    Write(tx, tz, lx, lz, target, dig);
                    // grid points on a tile border belong to both tiles
                    if (lx == 0) Write(tx - 1, tz, Cells, lz, target, dig);
                    if (lz == 0) Write(tx, tz - 1, lx, Cells, target, dig);
                    if (lx == 0 && lz == 0) Write(tx - 1, tz - 1, Cells, Cells, target, dig);
                }
            }
        }

        static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

        void Write(int tx, int tz, int lx, int lz, float target, bool dig)
        {
            int gx = tx + Grid / 2, gz = tz + Grid / 2;
            if (gx < 0 || gz < 0 || gx >= Grid || gz >= Grid) return;
            int slot = index[gz * Grid + gx];
            if (slot < 0)
            {
                slot = used[0];
                if (slot >= MaxTiles) return;
                used[0] = slot + 1;
                index[gz * Grid + gx] = slot;
                coords[slot] = new int2(tx, tz);
            }
            int o = slot * Stride * Stride + lz * Stride + lx;
            float current = delta[o];
            if (dig ? target < current - 0.01f : current >= 0f && target > current + 0.01f)
            {
                delta[o] = target;
                version[slot] = version[slot] + 1;
            }
        }
    }
}
