using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace PlaneCrash
{
    /// <summary>
    /// The solid-looking half of the effects: standing fire, fire streaming off moving wreckage, and
    /// fireballs, ray-marched in 3D round the airframe. Sprites do smoke, fuel mist and sparks.
    /// </summary>
    public class Volumes : IDisposable
    {
        public enum Kind { Fire, Fireball, Stream }

        class Cloud
        {
            public Kind kind;
            public Vector3 at, velocity, stretch;   // stretch points the way the tail trails, length = how much longer
            public float radius, strength, age, life, seed;
        }

        const int Most = 22;

        /// <summary>Fires wanting a volume last frame, and volumes actually drawn.</summary>
        public int asked, shown;

        readonly Mesh cube;
        readonly Material material;
        readonly Texture3D noise;
        readonly List<Cloud> bursts = new List<Cloud>();
        readonly List<Cloud> steady = new List<Cloud>();       // handed in afresh every frame
        readonly List<Cloud> showing = new List<Cloud>();
        readonly List<MaterialPropertyBlock> blocks = new List<MaterialPropertyBlock>();
        readonly Vector4[] capA = new Vector4[8], capB = new Vector4[8];

        public Volumes()
        {
            cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            noise = Noise();
            material = new Material(Shader.Find("PlaneCrash/Volume"));
            material.SetTexture("_Noise3D", noise);
        }

        float clock;     // follows slow motion and pause

        public void Begin() => steady.Clear();

        /// <summary>A fire for this frame only. Ones that overlap are drawn as one.</summary>
        public void Hold(Kind kind, Vector3 at, float radius, float strength, Vector3 stretch, float seed)
        {
            foreach (Cloud c in steady)
            {
                if (c.kind != kind || (c.at - at).sqrMagnitude > (c.radius + radius) * (c.radius + radius) * 0.42f) continue;
                float share = radius * radius / (radius * radius + c.radius * c.radius);
                c.at = Vector3.Lerp(c.at, at, share);
                c.radius = Mathf.Min(Mathf.Sqrt(c.radius * c.radius + radius * radius * 0.45f), 8.5f);
                c.strength = Mathf.Max(c.strength, strength);
                return;
            }
            steady.Add(new Cloud { kind = kind, at = at, radius = radius, strength = strength, stretch = stretch, seed = seed });
        }

        /// <summary>A fireball that swells and burns out on its own.</summary>
        public void Burst(Kind kind, Vector3 at, Vector3 velocity, float radius, float life)
        {
            bursts.Add(new Cloud { kind = kind, at = at, velocity = velocity, radius = radius, life = life, seed = UnityEngine.Random.value * 7f });
        }

        public void Update(float dt)
        {
            clock += dt;
            for (int i = bursts.Count - 1; i >= 0; i--)
            {
                Cloud c = bursts[i];
                c.age += dt;
                c.velocity *= Mathf.Exp(-dt * 1.5f);
                c.at += c.velocity * dt + Vector3.up * (dt * (5.5f * c.age / c.life + 1f));
                if (c.age >= c.life) bursts.RemoveAt(i);
            }
        }

        public void Draw(Hull hull)
        {
            material.SetFloat("_Clock", clock);
            showing.Clear();
            // fireballs first, but never so many that the standing fires go without
            for (int i = Mathf.Max(bursts.Count - Mathf.Max(Most - steady.Count, 11), 0); i < bursts.Count; i++) showing.Add(bursts[i]);
            // by how big each looks from here, so the ones left to sprites are the ones hard to see
            Vector3 eye = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
            steady.Sort((a, b) => (b.radius * b.radius * (a.at - eye).sqrMagnitude).CompareTo(a.radius * a.radius * (b.at - eye).sqrMagnitude));
            for (int i = 0; i < steady.Count && showing.Count < Most; i++) showing.Add(steady[i]);
            asked = bursts.Count + steady.Count;
            shown = showing.Count;

            for (int i = 0; i < showing.Count; i++)
            {
                Cloud c = showing[i];
                Vector3 at = c.at;
                float radius = c.radius, strength = c.strength;
                var rotation = Quaternion.identity;
                var scale = Vector3.one;

                if (c.life > 0f)
                {
                    float t = c.age / c.life;
                    radius = c.radius * (0.28f + 0.72f * (1f - Mathf.Pow(1f - t, 3f)));
                    strength = t;
                    at.y = Mathf.Max(at.y, GroundField.BaseHeight(at.x, at.z) + radius * 0.4f);
                    scale = Vector3.one * radius * 2f;
                }
                else if (c.kind == Kind.Stream)
                {
                    // length and width never hold still; the source sits just inside the front end
                    float beat = Mathf.PerlinNoise(clock * 11f, c.seed);
                    float longer = 1f + c.stretch.magnitude * (0.6f + 0.8f * beat);
                    float wide = radius * (0.82f + 0.36f * Mathf.PerlinNoise(c.seed, clock * 15f));
                    Vector3 way = c.stretch.normalized;
                    rotation = Quaternion.LookRotation(way);
                    at += way * (wide * longer * 0.7f);
                    scale = new Vector3(wide * 2f, wide * 2f, wide * 2f * longer);
                }
                else
                {
                    // standing flames are taller than they are wide, and flicker
                    float beat = Mathf.PerlinNoise(clock * 7f, c.seed);
                    at.y += radius * 0.75f;
                    scale = new Vector3(radius * 2f, radius * (2.8f + 1.1f * beat), radius * 2f);
                }

                while (blocks.Count <= i) blocks.Add(new MaterialPropertyBlock());
                var block = blocks[i];
                float reach = Mathf.Max(scale.x, Mathf.Max(scale.y, scale.z)) * 0.5f;
                int count = c.kind == Kind.Fireball ? 0 : hull.Near(at, reach, capA, capB);     // a fireball swallows everything
                block.SetVectorArray("_CapA", capA);
                block.SetVectorArray("_CapB", capB);
                block.SetVector("_Shape", new Vector4((float)c.kind, strength, c.seed, count));

                var rp = new RenderParams(material)
                {
                    matProps = block, worldBounds = new Bounds(at, Vector3.one * reach * 2.2f),
                    shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = Atmosphere.HiddenFromReflections
                };
                Graphics.RenderMesh(rp, cube, 0, Matrix4x4.TRS(at, rotation, scale));
            }
        }

        public void Dispose()
        {
            UnityEngine.Object.Destroy(material);
            UnityEngine.Object.Destroy(noise);
        }

        // ------------------------------------------------------------ the noise it is carved from
        const int Size = 64;

        static Texture3D Noise()
        {
            var values = new NativeArray<byte>(Size * Size * Size, Allocator.TempJob);
            new Bake { values = values }.Schedule(values.Length, 1024).Complete();
            var texture = new Texture3D(Size, Size, Size, TextureFormat.R8, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear };
            texture.SetPixelData(values, 0);
            texture.Apply(true, true);
            values.Dispose();
            return texture;
        }

        [BurstCompile]
        struct Bake : IJobParallelFor
        {
            public NativeArray<byte> values;

            public void Execute(int i)
            {
                float3 p = new float3(i % Size, i / Size % Size, i / (Size * Size)) / Size;
                float sum = 0f, amplitude = 0.62f, period = 4f;
                for (int octave = 0; octave < 4; octave++)
                {
                    sum += Unity.Mathematics.noise.pnoise(p * period, new float3(period)) * amplitude;
                    period *= 2f;
                    amplitude *= 0.55f;
                }
                values[i] = (byte)(math.saturate(0.5f + sum * 0.62f) * 255f);
            }
        }
    }
}
