using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace PlaneCrash
{
    /// <summary>
    /// Sixteen soft, ragged puffs, built from clusters of rounded lumps, that all the smoke, dust and fire is drawn with.
    /// Red and green hold the surface direction (so the sun can light them), blue a turbulence value, alpha the density.
    /// </summary>
    public static class PuffAtlas
    {
        const int Cell = 256, Across = 4, Size = Cell * Across, Blobs = 26;
        static Texture2D atlas;

        public static Texture2D Get()
        {
            if (atlas == null) Build();
            return atlas;
        }

        static void Build()
        {
            var blobs = new NativeArray<float4>(Across * Across * Blobs, Allocator.TempJob);
            var random = new Unity.Mathematics.Random(0x5eed);
            for (int c = 0; c < Across * Across; c++)
                for (int b = 0; b < Blobs; b++)
                {
                    float angle = random.NextFloat(0f, 6.2832f);
                    float out01 = math.sqrt(random.NextFloat());
                    float radius = math.lerp(0.34f, 0.15f, out01) * random.NextFloat(0.8f, 1.2f);
                    float2 centre = new float2(math.cos(angle), math.sin(angle)) * out01 * 0.54f;
                    blobs[c * Blobs + b] = new float4(centre, random.NextFloat(0f, 0.3f) * (1f - out01), radius);
                }

            var field = new NativeArray<float3>(Size * Size, Allocator.TempJob);
            var pixels = new NativeArray<Color32>(Size * Size, Allocator.TempJob);
            var shape = new ShapeJob { blobs = blobs, field = field }.Schedule(Size * Size, 512);
            new SurfaceJob { field = field, pixels = pixels }.Schedule(Size * Size, 512, shape).Complete();

            atlas = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true) { name = "puffs", wrapMode = TextureWrapMode.Clamp, anisoLevel = 1 };
            atlas.SetPixelData(pixels, 0);
            atlas.Apply(true, true);
            blobs.Dispose();
            field.Dispose();
            pixels.Dispose();
        }

        [BurstCompile]
        struct ShapeJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float4> blobs;
            public NativeArray<float3> field;      // height, density, turbulence

            static float Fbm(float2 p)
            {
                float sum = 0f, amp = 0.5f;
                for (int i = 0; i < 5; i++)
                {
                    sum += noise.snoise(p) * amp;
                    p = p * 2.07f + 11.3f;
                    amp *= 0.55f;
                }
                return sum;
            }

            public void Execute(int i)
            {
                int x = i % Size, y = i / Size;
                int cell = y / Cell * Across + x / Cell;
                float2 p = (new float2(x % Cell, y % Cell) + 0.5f) / Cell * 2f - 1f;
                float2 q = p + new float2(Fbm(p * 2.1f + cell * 7.1f), Fbm(p * 2.1f + cell * 3.3f + 40f)) * 0.24f;

                // rounded lumps that melt into one another, so there is no hard outline anywhere
                float height = 0f, mass = 0f;
                for (int b = 0; b < Blobs; b++)
                {
                    float4 s = blobs[cell * Blobs + b];
                    float d = math.distance(q, s.xy) / (s.w * 1.4f);
                    if (d >= 1f) continue;
                    float k = (1f - d * d) * (1f - d * d);
                    mass += k;
                    height += k * (s.w + s.z * 0.5f);
                }
                float fine = Fbm(q * 4.8f + cell * 5.7f);
                float r = math.length(p);
                float density = math.saturate(math.saturate(mass * 0.7f) * 1.35f + fine * 0.95f - 0.08f);
                density = math.saturate(density + math.smoothstep(0.75f, 0.2f, r) * 0.35f) * math.smoothstep(0.99f, 0.42f, r);
                height = height * 0.4f + fine * 0.09f * math.saturate(mass);
                float turbulence = math.saturate(0.5f + Fbm(q * 3.4f + 71f + cell * 2.9f) * 1.35f);
                field[i] = new float3(height, density, turbulence);
            }
        }

        [BurstCompile]
        struct SurfaceJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float3> field;
            public NativeArray<Color32> pixels;

            public void Execute(int i)
            {
                int x = i % Size, y = i / Size;
                float left = field[y * Size + math.max(x - 4, 0)].x, right = field[y * Size + math.min(x + 4, Size - 1)].x;
                float below = field[math.max(y - 4, 0) * Size + x].x, above = field[math.min(y + 4, Size - 1) * Size + x].x;
                float step = 16f / Cell;          // eight pixels, in puff units
                float3 n = math.normalize(new float3((left - right) / step * 0.75f, (below - above) / step * 0.75f, 1f));
                float3 f = field[i];
                pixels[i] = new Color32((byte)((n.x * 0.5f + 0.5f) * 255f), (byte)((n.y * 0.5f + 0.5f) * 255f),
                    (byte)(f.z * 255f), (byte)(math.saturate(f.y) * 255f));
            }
        }
    }
}
