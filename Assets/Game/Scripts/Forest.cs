using System.Collections.Generic;
using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>Where one tree stands. A size of 1 is about nine metres tall.</summary>
    public struct Trunk
    {
        public float x, y, z, size, spin;
    }

    /// <summary>
    /// The woods. Every tree is decided by where it is, so the physics and the picture agree without
    /// sharing anything but this. Remembers which have been hit and which have come down.
    /// </summary>
    public class Forest
    {
        public const float Cell = 128f;
        const float Spacing = 9.2f;

        public class Wood
        {
            public long key;
            public Trunk[] trees;
            public bool[] down;
            public float[] taken;        // the shoving each has put up with so far, newton seconds
        }

        public struct Fall
        {
            public long wood;
            public int tree;
            public float3 way;           // which way it goes over
        }

        readonly Dictionary<long, Wood> woods = new Dictionary<long, Wood>();
        /// <summary>Trees brought down, in order. The view works through it.</summary>
        public readonly List<Fall> falls = new List<Fall>();
        /// <summary>Goes up when everything is stood up again.</summary>
        public int generation;

        /// <summary>How much shoving a tree takes before it snaps.</summary>
        public static float Strength(float size) => 80000f * size * size * size;

        public static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        public bool TryGet(long key, out Wood wood) => woods.TryGetValue(key, out wood);

        public Wood At(int x, int z)
        {
            long key = Key(x, z);
            if (!woods.TryGetValue(key, out Wood wood)) woods[key] = wood = Grow(x, z);
            return wood;
        }

        static Wood Grow(int x, int z)
        {
            var list = new List<Trunk>();
            var random = new Unity.Mathematics.Random(math.hash(new int2(x, z)) | 1u);
            int n = (int)(Cell / Spacing);
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    float px = x * Cell + (i + random.NextFloat()) * Spacing;
                    float pz = z * Cell + (j + random.NextFloat()) * Spacing;
                    float size = random.NextFloat(0.7f, 1.45f), spin = random.NextFloat(0f, 360f), pick = random.NextFloat();
                    if (math.abs(px) < 240f && math.abs(pz) < 1900f) continue;
                    float forest = noise.snoise(new float2(px, pz) / 340f + 2.7f) + noise.snoise(new float2(px, pz) / 90f) * 0.35f;
                    if (forest < 0.22f && pick > 0.012f) continue;
                    float h = GroundField.BaseHeight(px, pz);
                    if (h > 260f || h < GroundField.WaterLevel + 2.5f || math.abs(GroundField.BaseHeight(px + 4f, pz) - h) > 2.6f || math.abs(GroundField.BaseHeight(px, pz + 4f) - h) > 2.6f) continue;
                    list.Add(new Trunk { x = px, y = h, z = pz, size = size, spin = spin });
                }
            return new Wood { key = Key(x, z), trees = list.ToArray(), down = new bool[list.Count], taken = new float[list.Count] };
        }

        public void Clear()
        {
            woods.Clear();
            falls.Clear();
            generation++;
        }
    }
}
