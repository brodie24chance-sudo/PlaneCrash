using UnityEngine;

namespace PlaneCrash
{
    /// <summary>
    /// Close-up surface detail painted at start-up, so there are no image files to ship.
    /// Red is grass blades, green is stony soil, blue is cracked tarmac, alpha is broad mottling.
    /// All of it tiles.
    /// </summary>
    public static class SurfaceTextures
    {
        const int Size = 1024;
        static Texture2D detail;

        public static void Bind()
        {
            if (detail == null) detail = Paint();
            Shader.SetGlobalTexture("_GroundDetail", detail);
        }

        static Texture2D Paint()
        {
            var random = new System.Random(5);
            float R(float a, float b) => a + (float)random.NextDouble() * (b - a);

            var grass = Mottle(random, 64, 0.40f, 0.18f);
            var soil = Mottle(random, 32, 0.50f, 0.34f);
            var tar = Mottle(random, 256, 0.50f, 0.28f);
            var broad = Mottle(random, 8, 0.50f, 0.70f);

            // tufts of short blades, each tapering to a bright tip
            for (int tuft = 0; tuft < 9000; tuft++)
            {
                float x = R(0, Size), y = R(0, Size), shade = R(-0.2f, 0.28f);
                for (int blade = 0; blade < 6; blade++)
                {
                    float angle = R(0, 6.283f), length = R(7f, 17f);
                    float dx = Mathf.Cos(angle), dy = Mathf.Sin(angle);
                    for (float s = 0; s < length; s += 0.8f)
                        Put(grass, x + dx * s, y + dy * s, 0.38f + shade + 0.45f * s / length, 0.8f);
                }
            }
            // pebbles lit from one side
            for (int stone = 0; stone < 5200; stone++)
            {
                float x = R(0, Size), y = R(0, Size), radius = R(1.2f, 4f) * (stone % 40 == 0 ? 3f : 1f), tone = R(0.35f, 0.75f);
                for (int j = -(int)radius - 2; j <= radius + 2; j++)
                    for (int i = -(int)radius - 2; i <= radius + 2; i++)
                    {
                        float d = Mathf.Sqrt(i * i + j * j) / radius;
                        float shadow = Mathf.Sqrt((i - 2) * (i - 2) + (j + 2) * (j + 2)) / radius;
                        if (d < 1f) Put(soil, x + i, y + j, tone + 0.25f * (-i + j) / radius, 1f);
                        else if (shadow < 1f) Put(soil, x + i, y + j, 0.22f, 0.75f);
                    }
            }
            // grit, and wandering cracks
            for (int grit = 0; grit < 90000; grit++) Put(tar, R(0, Size), R(0, Size), R(0.2f, 0.85f), 0.8f);
            for (int crack = 0; crack < 26; crack++)
            {
                float x = R(0, Size), y = R(0, Size), angle = R(0, 6.283f);
                int length = random.Next(80, 420);
                for (int s = 0; s < length; s++)
                {
                    angle += R(-0.35f, 0.35f);
                    x += Mathf.Cos(angle);
                    y += Mathf.Sin(angle);
                    Put(tar, x, y, 0.12f, 0.85f);
                }
            }

            var pixels = new Color32[Size * Size];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = new Color32(Byte(grass[i]), Byte(soil[i]), Byte(tar[i]), Byte(broad[i]));
            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true)
            {
                name = "ground detail", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 16
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        static byte Byte(float v) => (byte)(Mathf.Clamp01(v) * 255f);

        static void Put(float[] map, float x, float y, float value, float opacity)
        {
            int i = ((int)x % Size + Size) % Size, j = ((int)y % Size + Size) % Size;
            map[j * Size + i] = Mathf.Lerp(map[j * Size + i], value, opacity);
        }

        /// <summary>Tiling value noise with a few octaves.</summary>
        static float[] Mottle(System.Random random, int cells, float middle, float spread)
        {
            var map = new float[Size * Size];
            for (int i = 0; i < map.Length; i++) map[i] = middle;
            float amount = spread;
            for (int octave = 0; octave < 4 && cells <= Size; octave++, cells *= 2, amount *= 0.55f)
            {
                var lattice = new float[cells * cells];
                for (int i = 0; i < lattice.Length; i++) lattice[i] = (float)random.NextDouble() - 0.5f;
                float step = cells / (float)Size;
                for (int y = 0; y < Size; y++)
                {
                    float v = y * step;
                    int y0 = (int)v, y1 = (y0 + 1) % cells;
                    float fy = v - y0;
                    fy = fy * fy * (3f - 2f * fy);
                    for (int x = 0; x < Size; x++)
                    {
                        float u = x * step;
                        int x0 = (int)u, x1 = (x0 + 1) % cells;
                        float fx = u - x0;
                        fx = fx * fx * (3f - 2f * fx);
                        float low = lattice[y0 * cells + x0] + (lattice[y0 * cells + x1] - lattice[y0 * cells + x0]) * fx;
                        float high = lattice[y1 * cells + x0] + (lattice[y1 * cells + x1] - lattice[y1 * cells + x0]) * fx;
                        map[y * Size + x] += (low + (high - low) * fy) * amount;
                    }
                }
            }
            return map;
        }
    }
}
