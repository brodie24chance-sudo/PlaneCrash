using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace PlaneCrash
{
    /// <summary>
    /// What a crash does to the ground: craters where it strikes, furrows where it slides, ruts under
    /// wheels on grass, and on the runway holes where it hits hard enough, cracks and long scrapes.
    /// </summary>
    public partial class Aircraft
    {
        /// <summary>Tarmac scraped this step: from x, z to x, z.</summary>
        public readonly List<float4> scrapes = new List<float4>();
        /// <summary>Tarmac cracked this step: x, z and how badly, 0 to 1.</summary>
        public readonly List<float3> cracks = new List<float3>();

        /// <summary>
        /// Soil ploughed this step: x, ground height, z, and how fast; negative for a wing or an engine,
        /// where the fuel is, and positive for the fuselage and tail.
        /// </summary>
        public readonly List<float4> furrows = new List<float4>();
        /// <summary>How much earth is plastered over each node.</summary>
        public NativeArray<float> dirt;
        /// <summary>Where the structure, not a wheel, is in the soil this step: x, ground height, z.</summary>
        readonly List<float3> ploughing = new List<float3>();

        /// <summary>How much of the structure is dragging along paving and through soil, for the sound of it.</summary>
        public float grindHard, grindSoft;

        void Scar(float dt)
        {
            scrapes.Clear();
            cracks.Clear();
            furrows.Clear();
            ploughing.Clear();
            grindHard = grindSoft = 0f;
            for (int i = 0; i < pos.Length; i++)
            {
                float into = slam[i];
                float4 under = soil[i];
                float3 p = (float3)pos[i];
                float radius = info[i].radius;
                float3 v = vel[i];
                float slide = math.length(v.xz);
                if (p.y - radius > under.x + 0.7f) continue;
                if (into < 8f && slide < 3f) continue;
                bool wheel = info[i].wheel != 0;
                bool touching = into > 0f || p.y - radius < under.x + ground.Delta(p.x, p.z) + 0.2f;
                if (!touching) continue;
                float2 from = p.xz - v.xz * dt;

                if (under.w > 0.5f)
                {
                    if (!wheel && slide > 3f)
                    {
                        scrapes.Add(new float4(from, p.xz));
                        grindHard += math.saturate((slide - 3f) / 27f);
                    }
                    if (into > (wheel ? 9f : 12f)) cracks.Add(new float3(p.xz, math.saturate((into - 9f) / 40f)));
                    // only some points gouge, so it is left with holes and not one flat dug-up patch
                    if (!wheel && into > 17f && math.frac(i * 0.618034f) < 0.4f)
                        ground.Dig(p.x, p.z, -math.min(0.14f + (into - 17f) * 0.012f, 0.6f), math.min(0.7f + (into - 17f) * 0.02f, 1.7f));
                    continue;
                }

                if (!wheel)
                {
                    ploughing.Add(new float3(p.x, under.x, p.z));
                    grindSoft += math.saturate((slide - 3f) / 27f);
                }
                if (wheel)
                {
                    if (slide > 3f) ground.Press(p.x, p.z, -0.13f, 0.5f);
                }
                else if (into > 14f)
                    ground.Press(p.x, p.z, -math.min(0.25f + (into - 14f) * 0.03f, 1.8f), math.min(1.1f + (into - 14f) * 0.045f, 3.4f));
                else if (slide > 4f)
                {
                    float depth = -math.min(0.14f + (slide - 4f) * 0.007f, 0.45f);
                    // dotted along the way it came, so a fast slide still leaves an unbroken line
                    int steps = math.clamp((int)(slide * dt / 0.6f) + 1, 1, 4);
                    float2 heading = v.xz / slide;
                    bool body = frame.part[i] <= Part.Tail;
                    for (int s = 0; s < steps; s++)
                    {
                        float2 at = math.lerp(from, p.xz, (s + 1f) / steps);
                        ground.Gouge(at.x, at.y, heading, depth, body ? 0.95f : 0.8f);
                    }
                    if (frame.part[i] != Part.Gear) furrows.Add(new float4(p.x, under.x, p.z, body || frame.part[i] > Part.WingR && !IsEngine(frame.part[i]) ? slide : -slide));
                }
            }
            if (ploughing.Count > 0) Muddy(dt);
        }

        /// <summary>
        /// Earth thrown up where the structure is ploughing plasters what is close to it, thickest low
        /// down, with its dust settling higher up. Wheels on grass and flying low over it throw none.
        /// </summary>
        void Muddy(float dt)
        {
            int stride = math.max(ploughing.Count / 48, 1);
            for (int i = 0; i < pos.Length; i++)
            {
                float speed = math.length(vel[i].xz);
                if (speed < 8f) continue;
                float3 p = (float3)pos[i];
                float near = float.MaxValue, floor = 0f;
                for (int c = 0; c < ploughing.Count; c += stride)
                {
                    float far = math.distancesq(p.xz, ploughing[c].xz);
                    if (far < near) { near = far; floor = ploughing[c].y; }
                }
                float reach = math.saturate(1.6f - math.sqrt(near) / 6f), clear = p.y - info[i].radius - floor;
                if (reach <= 0f || clear > 9f) continue;
                float most = math.max(math.saturate(1.5f - clear / 3.2f), 0.32f) * math.min(reach, 1f);
                if (frame.part[i] == Part.WingL || frame.part[i] == Part.WingR) most *= 0.7f;     // flung under it more than over
                dirt[i] = math.max(dirt[i], math.min(dirt[i] + dt * speed * 0.02f * most, most));
            }
        }
    }

    /// <summary>The marks on the tarmac, painted into one long picture the ground shader reads.</summary>
    public class RunwayScars : IDisposable
    {
        // covers the runway and its shoulders at a little under half a metre to a dot
        const int Wide = 160, Long = 7680;
        const float HalfWide = 31f, HalfLong = 1530f;

        readonly Texture2D texture;
        NativeArray<Color32> paint;
        bool dirty;
        float since;

        public RunwayScars()
        {
            texture = new Texture2D(Wide, Long, TextureFormat.RGBA32, false, true) { name = "runway scars", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            paint = new NativeArray<Color32>(Wide * Long, Allocator.Persistent);
            Clear();
            Shader.SetGlobalTexture("_RunwayScars", texture);
        }

        public void Clear()
        {
            for (int i = 0; i < paint.Length; i++) paint[i] = default;
            texture.SetPixelData(paint, 0);
            texture.Apply(false);
            dirty = false;
        }

        public void Add(Aircraft aircraft)
        {
            foreach (float4 s in aircraft.scrapes) Line(s.xy, s.zw, 90, 0);
            foreach (float3 c in aircraft.cracks) Crack(c.xy, c.z);
            since += Time.unscaledDeltaTime;
            if (!dirty || since < 0.05f) return;
            since = 0f;
            dirty = false;
            texture.SetPixelData(paint, 0);
            texture.Apply(false);
        }

        void Dot(float2 at, int amount, int channel)
        {
            int x = (int)((at.x + HalfWide) / (2f * HalfWide) * Wide);
            int z = (int)((at.y + HalfLong) / (2f * HalfLong) * Long);
            if (x < 0 || z < 0 || x >= Wide || z >= Long) return;
            Color32 c = paint[z * Wide + x];
            if (channel == 0) c.r = (byte)math.min(c.r + amount, 255);
            else c.g = (byte)math.min(c.g + amount, 255);
            paint[z * Wide + x] = c;
            dirty = true;
        }

        void Line(float2 a, float2 b, int amount, int channel)
        {
            float length = math.distance(a, b);
            if (length > 12f) return;
            int steps = (int)(length / 0.35f) + 1;
            for (int s = 0; s <= steps; s++) Dot(math.lerp(a, b, s / (float)steps), amount, channel);
        }

        /// <summary>A crushed patch with crooked cracks running out of it.</summary>
        void Crack(float2 at, float hard)
        {
            for (int k = 0; k < 6 + (int)(hard * 14f); k++)
                Dot(at + (float2)(Vector2)UnityEngine.Random.insideUnitCircle * (0.3f + hard * 1.2f), 120, 1);
            int arms = 2 + (int)(hard * 5f);
            for (int arm = 0; arm < arms; arm++)
            {
                float heading = UnityEngine.Random.Range(0f, 6.283f);
                float2 from = at;
                int links = 2 + (int)(hard * 6f);
                for (int link = 0; link < links; link++)
                {
                    heading += UnityEngine.Random.Range(-0.7f, 0.7f);
                    float2 to = from + new float2(math.cos(heading), math.sin(heading)) * UnityEngine.Random.Range(0.4f, 1f);
                    Line(from, to, 170, 1);
                    from = to;
                }
            }
        }

        public void Dispose()
        {
            if (!paint.IsCreated) return;
            paint.Dispose();
            UnityEngine.Object.Destroy(texture);
        }
    }
}
