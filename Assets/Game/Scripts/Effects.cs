using System;
using System.Collections.Generic;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using Random = UnityEngine.Random;

namespace PlaneCrash
{
    /// <summary>A scrap of skin that has just come away, for the effects to throw about.</summary>
    public struct Flake
    {
        public Vector3 at, velocity;
        public Shrapnel.Kind kind;
    }

    /// <summary>
    /// Fuel vapour, explosions, fire, smoke, dust, sparks and flying wreckage. A torn tank sprays white
    /// vapour first, then catches, then burns up from a lick to a blaze.
    /// </summary>
    public partial class Effects : IDisposable
    {
        public struct Boom
        {
            public Vector3 at;
            public float size;
            public string sound;      // null: an explosion to match the size
        }

        class Fire
        {
            public int node = -1;              // follows this node, or stays put when -1
            public int[] near;                 // spots on the structure round it that flames come from
            public Vector3 at;
            public float time, size, age, flameClock, smokeClock, seed;
            public bool tall;                  // feeds a towering column of smoke
            public Vector3 last;               // where the smoke trail has got to
            public bool trailing;
        }

        class Leak
        {
            public int node;
            public float time, ignite, size, burn, blast, clock;
            public bool steady;                // a torn fuel line: a thick plume that keeps coming
        }

        class Pending
        {
            public int node;
            public float wait, size;
            public Vector3 drift, spot;
            public bool main;
        }

        class Flash
        {
            public Vector3 at;
            public float age, size;
        }

        struct Glimmer
        {
            public Vector3 at;
            public Color colour;
            public float intensity, range;
        }

        const int Lamps = 10, MaxFires = 38, MaxExplosions = 9, MaxLeaks = 12;

        // for VfxShots.Measure
        static readonly ProfilerMarker updating = new ProfilerMarker("PC.Effects"), hulling = new ProfilerMarker("PC.Hull"),
            scraps = new ProfilerMarker("PC.Shrapnel"), drawing = new ProfilerMarker("PC.EffectsDraw");

        readonly Aircraft aircraft;
        readonly GroundField ground;
        readonly Scorch scorch;
        readonly GameObject root;
        readonly List<Material> materials = new List<Material>();
        readonly List<ParticleSystem> systems = new List<ParticleSystem>();
        readonly ParticleSystem smoke, vapour, dust, flame, jets, glow, sparks, embers;
        readonly Shrapnel shrapnel = new Shrapnel();
        readonly Hull hull = new Hull(11000);
        readonly Volumes volumes = new Volumes();
        readonly Action<Vector3, Vector3, float> trail;
        readonly List<Fire> fires = new List<Fire>();
        readonly List<Leak> leaks = new List<Leak>();
        readonly List<Pending> pending = new List<Pending>();
        readonly List<Flash> flashes = new List<Flash>();
        readonly List<Glimmer> glimmers = new List<Glimmer>();
        readonly Light[] lamps = new Light[Lamps];
        readonly Vector4[] firePos = new Vector4[8], fireColor = new Vector4[8];
        readonly bool[] jointSeen;
        readonly bool[] engineSeen;
        int lossesSeen;

        bool blown;
        readonly bool[] wingBurst = new bool[2];
        int explosions;
        float lickClock, popClock = 2f, popUntil, creepClock = 1f, geyserWait, embersHeat;

        /// <summary>Bangs not yet heard, for sound and the camera. Whoever reads them empties the list.</summary>
        public readonly List<Boom> booms = new List<Boom>();
        /// <summary>How hard the last frame's worst hit was, for camera shake and sound.</summary>
        public float jolt;

        // Everything below is sized for an airliner full of fuel. A helicopter holds a few drums of it, so
        // its blasts and fires are shrunk: all four are exactly 1 for the planes.
        readonly float bulk;      // how far across a blast is, and how hard it hits the structure
        readonly float flames;    // how big a standing fire is
        readonly float few;       // numbers of bits, and how high and long things hang
        readonly float lift;      // the same for what comes off a standing fire

        public Effects(Aircraft aircraft, GroundField ground, Scorch scorch)
        {
            this.aircraft = aircraft;
            bulk = aircraft.frame.helicopter ? 0.24f : 1f;
            flames = aircraft.frame.helicopter ? 0.27f : 1f;
            few = Mathf.Sqrt(bulk);
            lift = Mathf.Sqrt(flames);
            this.ground = ground;
            this.scorch = scorch;
            jointSeen = new bool[aircraft.frame.joints.Count];
            engineSeen = new bool[aircraft.engineRunning.Length];
            root = new GameObject("Effects");

            //              name     max  mode glow soft  gravity  drag  size over life                 opacity over life                                    order
            smoke = Make("Smoke", 11000, 0, 1f, 4f, -0.015f, 0.9f, Curve(0.6f, 0.2f, 1.25f, 2.8f), Fade(0f, 0.55f, 0.05f, 1f, 0.55f, 0.7f, 1f, 0f), 0f);
            vapour = Make("Vapour", 3500, 0, 1.55f, 2.5f, 0.04f, 1.5f, Curve(0.4f, 0.3f, 1.7f, 3.3f), Fade(0f, 0.7f, 0.06f, 1f, 0.45f, 0.5f, 1f, 0f), -8f);
            dust = Make("Dust", 3200, 0, 1f, 2.5f, 0.06f, 1.7f, Curve(0.45f, 0.25f, 1.3f, 2.1f), Fade(0f, 0.35f, 0.05f, 1f, 0.5f, 0.55f, 1f, 0f), 6f);
            flame = Make("Flame", 4200, 1, 1f, 1.5f, -0.28f, 2f, Curve(0.65f, 0.25f, 1.1f, 1.2f), Fade(0f, 0.6f, 0.15f, 1f, 0.65f, 0.9f, 1f, 0f), -30f);
            // flame that is going somewhere, drawn out along the way it goes so that it joins up
            jets = Make("Jets", 3600, 1, 1f, 1.5f, -0.12f, 2f, Curve(0.8f, 0.25f, 1.1f, 0.85f), Fade(0f, 0.75f, 0.1f, 1f, 0.65f, 0.85f, 1f, 0f), -31f);
            var drawn = jets.GetComponent<ParticleSystemRenderer>();
            drawn.renderMode = ParticleSystemRenderMode.Stretch;
            drawn.velocityScale = 0f;
            drawn.lengthScale = 2.4f;
            glow = Make("Glow", 200, 2, 4f, 5f, 0f, 0f, Curve(1f, 0.5f, 0.9f, 0.7f), Fade(0f, 1f, 0.3f, 0.6f, 0.7f, 0.2f, 1f, 0f), -60f);
            sparks = Make("Sparks", 4000, 2, 9f, 0.2f, 1f, 0.2f, null, Fade(0f, 1f, 0.4f, 1f, 0.75f, 0.8f, 1f, 0f), -50f);
            embers = Make("Embers", 1400, 2, 7f, 0.5f, 0.08f, 0.5f, null, Fade(0f, 1f, 0.4f, 1f, 0.7f, 0.7f, 1f, 0f), -45f);
            // its own pool, so dust left hanging never starves the dust of a fresh impact
            haze = Make("Haze", 1300, 0, 1f, 3f, 0f, 1f, Curve(0.6f, 0.25f, 1.15f, 1.7f), Fade(0f, 0f, 0.2f, 1f, 0.65f, 0.75f, 1f, 0f), 5f);
            Drift(haze, 0.7f, 0.3f);
            Churn(haze, 0.5f, 0.1f);

            var streak = sparks.GetComponent<ParticleSystemRenderer>();
            streak.renderMode = ParticleSystemRenderMode.Stretch;
            streak.velocityScale = 0.025f;
            streak.lengthScale = 1.6f;

            smoke.GetComponent<ParticleSystemRenderer>().sharedMaterial.SetFloat("_Aging", 0.12f);

            // drag that bites on speed, so puffs slow and hang together instead of sailing off alone
            Slow(smoke, 0.028f);
            Slow(dust, 0.075f);
            Slow(vapour, 0.05f);

            Drift(smoke, 2.4f, 1f);
            Drift(vapour, 1.6f, 0.7f);

            var flutter = embers.noise;
            flutter.enabled = true;
            flutter.strength = 3.5f;
            flutter.frequency = 0.25f;
            flutter.quality = ParticleSystemNoiseQuality.Low;

            Churn(smoke, 1.3f, 0.12f);
            Churn(flame, 2.4f, 0.3f);
            Churn(vapour, 1.6f, 0.2f);

            for (int i = 0; i < Lamps; i++)
            {
                var lamp = new GameObject("Firelight").AddComponent<Light>();
                lamp.transform.SetParent(root.transform, false);
                lamp.type = LightType.Point;
                lamp.shadows = LightShadows.None;
                lamp.enabled = false;
                lamps[i] = lamp;
            }
            Shader.SetGlobalVectorArray("_FirePos", firePos);
            Shader.SetGlobalVectorArray("_FireColor", fireColor);
            Shader.SetGlobalFloat("_FireCount", 0f);

            trail = (at, velocity, size) =>
            {
                // filled in along the way it came, so a flying piece draws a streak rather than dots
                int steps = Mathf.Clamp(Mathf.CeilToInt(velocity.magnitude * 0.04f / 0.8f), 1, 3);
                for (int k = 0; k < steps; k++)
                {
                    Vector3 spot = at - velocity * (0.04f * k / steps);
                    Emit(jets, spot, velocity * 0.2f + Vector3.up * 1.5f, 0.5f + size * Random.Range(1.1f, 1.9f), Random.Range(0.2f, 0.45f), Color.white);
                    if (Random.value < 0.5f)
                        Emit(smoke, spot, velocity * 0.1f + Vector3.up * 1.6f, 1.6f + size * Random.Range(1.6f, 2.8f), Random.Range(1.4f, 3f), Soot(0.26f));
                }
            };
        }

        // ------------------------------------------------------------ setting up
        static void Slow(ParticleSystem ps, float drag)
        {
            var slow = ps.limitVelocityOverLifetime;
            slow.drag = drag;
            slow.multiplyDragByParticleVelocity = true;
        }

        static void Drift(ParticleSystem ps, float x, float z)
        {
            var wind = ps.velocityOverLifetime;
            wind.enabled = true;
            wind.space = ParticleSystemSimulationSpace.World;
            wind.x = x;
            wind.y = 0f;
            wind.z = z;
        }

        /// <summary>Turbulence, so plumes roll and twist instead of rising in straight lines.</summary>
        static void Churn(ParticleSystem ps, float strength, float frequency)
        {
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = strength;
            noise.frequency = frequency;
            noise.scrollSpeed = 0.6f;
            noise.quality = ParticleSystemNoiseQuality.Medium;
        }

        static AnimationCurve Curve(float start, float knee, float middle, float end)
            => new AnimationCurve(new Keyframe(0f, start), new Keyframe(knee, middle), new Keyframe(1f, end));

        static Gradient Fade(float t0, float a0, float t1, float a1, float t2, float a2, float t3, float a3)
        {
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(a0, t0), new GradientAlphaKey(a1, t1), new GradientAlphaKey(a2, t2), new GradientAlphaKey(a3, t3) });
            return gradient;
        }

        ParticleSystem Make(string name, int max, float mode, float brightness, float softness, float gravity, float drag,
            AnimationCurve size, Gradient opacity, float order)
        {
            var go = new GameObject(name) { layer = Atmosphere.HiddenFromReflections };
            go.transform.SetParent(root.transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = max;
            main.gravityModifier = gravity;
            main.playOnAwake = false;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;

            var colour = ps.colorOverLifetime;
            colour.enabled = true;
            colour.color = opacity;
            if (size != null)
            {
                var grow = ps.sizeOverLifetime;
                grow.enabled = true;
                grow.size = new ParticleSystem.MinMaxCurve(1f, size);
            }
            if (drag > 0f)
            {
                var slow = ps.limitVelocityOverLifetime;
                slow.enabled = true;
                slow.limit = 1000f;
                slow.drag = drag;
                slow.multiplyDragByParticleSize = false;
                slow.multiplyDragByParticleVelocity = false;
            }

            var material = new Material(Shader.Find("PlaneCrash/Puff"));
            material.SetTexture("_Atlas", PuffAtlas.Get());
            material.SetFloat("_Mode", mode);
            material.SetFloat("_Glow", brightness);
            material.SetFloat("_Softness", softness);
            materials.Add(material);

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.maxParticleSize = 0.85f;
            renderer.sortMode = ParticleSystemSortMode.Distance;
            renderer.sortingFudge = order;
            renderer.alignment = ParticleSystemRenderSpace.View;
            renderer.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
            {
                ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Normal, ParticleSystemVertexStream.Color,
                ParticleSystemVertexStream.UV, ParticleSystemVertexStream.AgePercent, ParticleSystemVertexStream.StableRandomX,
                ParticleSystemVertexStream.Tangent
            });
            ps.Play();
            systems.Add(ps);
            return ps;
        }

        // ------------------------------------------------------------ building blocks
        static void Emit(ParticleSystem ps, Vector3 position, Vector3 velocity, float size, float life, Color colour)
        {
            ps.Emit(new ParticleSystem.EmitParams
            {
                position = position, velocity = velocity, startSize = size, startLifetime = life, startColor = colour,
                rotation = Random.Range(0f, 360f), angularVelocity = Random.Range(-35f, 35f)
            }, 1);
        }

        static Color Soot(float alpha)
        {
            float v = Random.Range(0.10f, 0.18f);
            return new Color(v * 1.08f, v, v * 0.93f, alpha);
        }

        static Color White(float alpha)
        {
            float v = Random.Range(0.86f, 0.97f);
            return new Color(v, v * 1.005f, v * 1.03f, alpha);
        }

        /// <summary>Dry dust off the ground: pale and greyish, or a thick cloud of it reads as a solid brown thing.</summary>
        static Color Soil(float alpha)
        {
            float v = Random.Range(0.58f, 0.70f);
            return new Color(v, v * 0.91f, v * 0.77f, alpha);
        }
        static Color Spark() => new Color(1f, Random.Range(0.5f, 0.8f), Random.Range(0.12f, 0.3f), 1f);

        static Color Blaze()
        {
            float shade = Random.Range(0.8f, 1f);
            return new Color(1f, shade, shade * 0.87f, 1f);
        }

        /// <summary>White as a fire catches, black once it is feeding on fuel, pale again as it dies.</summary>
        static Color Fumes(float age, float left)
        {
            Color pale = White(0.55f), black = Soot(0.95f);
            if (age < 2f) return Color.Lerp(pale, black, Mathf.SmoothStep(0f, 1f, (age - 0.3f) / 1.7f));
            return left < 10f ? Color.Lerp(pale, black, left / 10f) : black;
        }

        static Shrapnel.Kind Scrap()
        {
            float pick = Random.value;
            return pick < 0.34f ? Shrapnel.Kind.Paint : pick < 0.56f ? Shrapnel.Kind.Metal : pick < 0.68f ? Shrapnel.Kind.Primer : pick < 0.74f ? Shrapnel.Kind.Navy
                : pick < 0.86f ? Shrapnel.Kind.Tube : Shrapnel.Kind.Charred;
        }

        /// <summary>A direction thrown out low over the ground.</summary>
        static Vector3 Outwards(float lowest, float highest)
        {
            float round = Random.Range(0f, Mathf.PI * 2f), rise = Random.Range(lowest, highest) * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(round) * Mathf.Cos(rise), Mathf.Sin(rise), Mathf.Sin(round) * Mathf.Cos(rise));
        }

        Vector3 At(int node) => (float3)aircraft.pos[node];

        void Ignite(int node, Vector3 at, float size, float seconds, bool tall, float delay = 0f)
        {
            if (fires.Count >= MaxFires) fires.RemoveAll(f => f.time <= 0f);
            if (fires.Count >= MaxFires) return;
            size *= flames;
            var fire = new Fire { node = node, at = at, size = size, time = seconds, tall = tall, age = -delay, seed = Random.value * 9f };
            if (node >= 0)
            {
                var near = new List<int>();
                float reach = Mathf.Max(2.4f, size * 1.7f);
                var rest = aircraft.frame.pos;
                for (int i = 0; i < rest.Count; i++)
                    if (aircraft.frame.part[i] != Part.Gear && math.distance(rest[i], rest[node]) < reach) near.Add(i);
                fire.near = near.ToArray();
            }
            fires.Add(fire);
        }

        // ------------------------------------------------------------ asked for from the failures menu
        public void SetAlight(int node, float size) => Ignite(node, At(node), size, 90f, false);

        public void SpillFuel(int node) => leaks.Add(new Leak { node = node, size = 1f, ignite = -1f, time = 150f, steady = true });

        public void Hole(Vector3 at, Vector3 drift) => Explode(at, drift, 0.3f, true);

        void Later(int node, float wait, float size, bool main = false)
        {
            pending.Add(new Pending { node = node, wait = wait, size = size, drift = (Vector3)aircraft.vel[node], main = main });
        }

        /// <summary>The lowest point of a part close to a spot on it, which is where fuel runs out.</summary>
        int Underside(int near, Func<Part, bool> wanted, float reach)
        {
            var rest = aircraft.frame.pos;
            int best = -1, closest = near;
            float lowest = float.MaxValue, nearest = float.MaxValue;
            for (int i = 0; i < rest.Count; i++)
            {
                if (!wanted(aircraft.frame.part[i])) continue;
                float d = math.distance(rest[i], rest[near]);
                if (d < nearest)
                {
                    nearest = d;
                    closest = i;
                }
                if (d < reach && rest[i].y < lowest)
                {
                    lowest = rest[i].y;
                    best = i;
                }
            }
            return best >= 0 ? best : closest;
        }

        /// <summary>A quick spit of fuel from under a split tank, carried along with whatever it came from.</summary>
        void Spurt(int node, int count)
        {
            Vector3 at = At(node), v = aircraft.vel[node];
            for (int i = 0; i < count; i++)
            {
                Vector3 d = Random.insideUnitSphere;
                d.y = -Mathf.Abs(d.y);
                Emit(vapour, at + Vector3.down * 0.6f + d * 0.6f, v * Random.Range(0.2f, 0.7f) + d * Random.Range(2f, 8f),
                    Random.Range(1f, 2.2f) * few, Random.Range(0.6f, 1.5f), White(0.45f));
            }
        }

        void Explode(Vector3 at, Vector3 drift, float size, bool pierce = false)
        {
            if (explosions >= MaxExplosions) return;
            explosions++;
            size *= bulk;
            float floor = ground.Height(at.x, at.z);
            aircraft.QueueBlast(at, size, pierce);
            at.y = Mathf.Max(at.y, floor + 1.5f);
            bool low = at.y - floor < 11f * size;
            drift = Vector3.ClampMagnitude(drift, 55f);
            if (low) drift.y = Mathf.Max(drift.y, 0f);

            flashes.Add(new Flash { at = at + Vector3.up * 3f, size = size });
            Emit(glow, at + Vector3.up * 2f, drift * 0.2f, 46f * size, 0.18f, new Color(1f, 0.84f, 0.58f, 0.9f));
            Emit(glow, at + Vector3.up * 3f, drift * 0.2f, 22f * size, 0.8f, new Color(1f, 0.46f, 0.14f, 0.5f));

            // the fireball: one big volume and a few smaller ones rolling off it
            volumes.Burst(Volumes.Kind.Fireball, at + Vector3.up * (2f * size), drift * 0.35f, 9.5f * size + 1.5f, 2.2f + size);
            for (int i = 0; i < 3; i++)
            {
                Vector3 d = Outwards(low ? 10f : -40f, 65f);
                volumes.Burst(Volumes.Kind.Fireball, at + d * (3.5f * size), drift * 0.3f + d * (size * Random.Range(9f, 18f)),
                    size * Random.Range(4f, 6.5f) + 0.8f, Random.Range(1.2f, 2.4f));
            }
            // sprite tongues thrown out past it
            for (int i = 0; i < Mathf.RoundToInt(60f * few); i++)
            {
                Vector3 d = Random.onUnitSphere;
                if (low) d.y = Mathf.Abs(d.y) * 0.8f;
                bool rising = i % 3 == 0;
                Vector3 v = d * (size * Random.Range(9f, rising ? 14f : 34f)) + drift * Random.Range(0.1f, 0.45f)
                            + Vector3.up * ((rising ? Random.Range(7f, 17f) : Random.Range(1f, 6f)) * few);
                Emit(jets, at + d * (size * Random.Range(1f, 4f)), v, size * (rising ? Random.Range(1.4f, 2.8f) : Random.Range(1f, 2.2f)),
                    Random.Range(0.4f, rising ? 1.4f : 1.1f), Blaze());
            }
            int clouds = Mathf.RoundToInt((low ? 70 : 26) * few);
            for (int i = 0; i < clouds; i++)
            {
                Vector3 d = Random.onUnitSphere;
                d.y = Mathf.Abs(d.y);
                Emit(smoke, at + d * (size * 3.5f), d * (size * Random.Range(1f, 6f)) + drift * 0.12f + Vector3.up * (Random.Range(3f, 10f) * few),
                    size * Random.Range(5.5f, 11f), Random.Range(8f, 17f) * few, Soot(0.95f));
            }
            if (low)
            {
                // blast wave kicking dust off the ground
                int ring = Mathf.RoundToInt(56f * few);
                for (int i = 0; i < ring; i++)
                {
                    float round = i / (float)ring * Mathf.PI * 2f + Random.Range(-0.1f, 0.1f);
                    var way = new Vector3(Mathf.Cos(round), 0f, Mathf.Sin(round));
                    Emit(dust, new Vector3(at.x, floor + 1.2f, at.z) + way * (3f * size), way * (size * Random.Range(22f, 48f)) + Vector3.up * (Random.Range(0.5f, 5f) * few),
                        size * Random.Range(2.8f, 6f), Random.Range(1.8f, 3.8f), Soil(0.48f));
                }
                scorch.Add(new Vector3(at.x, floor, at.z), 13f * size);
            }
            for (int i = 0; i < Mathf.RoundToInt(190f * few); i++)
            {
                Vector3 d = Random.onUnitSphere;
                if (low) d.y = Mathf.Abs(d.y);
                Emit(sparks, at, d * (size * Random.Range(14f, 62f)) + drift * 0.3f, Random.Range(0.2f, 0.55f), Random.Range(0.5f, 2.4f), Spark());
            }
            for (int i = 0; i < Mathf.RoundToInt(90f * few); i++)
                Emit(embers, at + Random.insideUnitSphere * (4f * size), (Random.insideUnitSphere * 9f + Vector3.up * Random.Range(3f, 16f)) * few,
                    Random.Range(0.2f, 0.5f), Random.Range(2f, 5f), Spark());
            for (int i = 0; i < Mathf.RoundToInt(190f * few); i++)
            {
                Vector3 d = Outwards(low ? 12f : -60f, 74f);
                bool big = i % 12 == 0;
                shrapnel.Add(at + d * (2f * few), d * (size * Random.Range(9f, big ? 30f : 50f)) + drift * Random.Range(0.2f, 0.7f),
                    (big ? Random.Range(1f, 1.9f) : Random.Range(0.12f, 0.8f)) * few, Random.value < 0.62f ? Shrapnel.Kind.Charred : Scrap(), i < 9 ? Random.Range(1f, 3f) : 0f);
            }
            booms.Add(new Boom { at = at, size = size });
            jolt = Mathf.Max(jolt, 70f * size);
        }

        /// <summary>All the fuel going at once: a towering fireball and a black mushroom of smoke over it.</summary>
        void Inferno(Vector3 at, float size)
        {
            float huge = Mathf.InverseLerp(0.85f, 1.5f, size);
            float floor = ground.Height(at.x, at.z);
            if (at.y - floor > 20f) return;
            at.y = Mathf.Max(at.y, floor + 2f);

            volumes.Burst(Volumes.Kind.Fireball, at + Vector3.up * 6f, Vector3.up * 11f, 21f + 13f * huge, 4.2f + 1.8f * huge);
            for (int i = 0; i < 6; i++)
            {
                // half stay low and run out along the ground, half climb with the big one
                Vector3 d = i % 2 == 0 ? Outwards(1f, 14f) : Outwards(30f, 80f);
                volumes.Burst(Volumes.Kind.Fireball, at + d * (9f + 9f * huge), d * Random.Range(12f, 26f) + Vector3.up * 4f,
                    Random.Range(8f, 13f) + 6f * huge, Random.Range(2.6f, 4.6f));
            }
            for (int i = 0; i < 50; i++)
            {
                Vector3 d = Outwards(0f, 85f);
                Emit(jets, at + d * Random.Range(3f, 11f), d * Random.Range(6f, 22f) + Vector3.up * Random.Range(6f, 20f),
                    Random.Range(3f, 6f), Random.Range(0.9f, 2.4f), Blaze());
            }
            flashes.Add(new Flash { at = at + Vector3.up * 8f, size = 1.4f });

            // the column: packed puffs, the higher ones going up faster, so it stays joined to the ground
            int column = Mathf.RoundToInt(90f + 130f * huge);
            for (int i = 0; i < column; i++)
            {
                float high = (i + Random.value) / column;
                Vector2 round = Random.insideUnitCircle * Mathf.Lerp(7f, 4f + 11f * high * high, high);
                Emit(smoke, at + new Vector3(round.x, 2f + high * 14f, round.y),
                    new Vector3(round.x * 0.28f, 3f + high * (17f + 11f * huge), round.y * 0.28f),
                    Random.Range(8f, 13f) + 4f * high + 3f * huge, Random.Range(13f, 24f), Soot(0.96f));
            }
            for (int i = 0; i < 60; i++)
            {
                Vector3 d = Outwards(2f, 20f);
                Emit(smoke, at + d * 6f, d * Random.Range(4f, 12f), Random.Range(8f, 13f), Random.Range(7f, 13f), Soot(0.8f));
            }
            jolt = Mathf.Max(jolt, 100f);
        }

        /// <summary>The fuel tanks going up, and the pools of burning fuel running out from them.</summary>
        void FuelFire(Vector3 at)
        {
            var roots = aircraft.frame.rootNodes;
            for (int side = 0; side < 2; side++)
            {
                int root = roots[side][Random.Range(0, roots[side].Count)];
                if (Vector3.Distance(At(root), at) < 30f) Ignite(root, at, 3.3f, Random.Range(45f, 70f), true);
            }
            float floor = ground.Height(at.x, at.z);
            if (at.y - floor > 15f) return;
            int pools = Mathf.RoundToInt(10f * few);
            for (int i = 0; i < pools; i++)
            {
                float out01 = (i + 1) / (float)pools;
                Vector2 around = Random.insideUnitCircle.normalized * ((3f + out01 * 17f) * flames);
                var spot = new Vector3(at.x + around.x, 0f, at.z + around.y);
                spot.y = ground.Height(spot.x, spot.z) + 0.4f;
                Ignite(-1, spot, Random.Range(1.8f, 3.4f), Random.Range(45f, 90f), i % 4 == 1, 0.2f + out01 * 2.5f);
                scorch.Add(spot, Random.Range(3.5f, 7.5f) * lift);
            }
        }

        /// <summary>Tyres, bottles and fuel lines going off in the fire for a while afterwards.</summary>
        void CookOff(float dt)
        {
            popUntil -= dt;
            popClock -= dt;
            if (popClock > 0f || popUntil <= 0f || fires.Count == 0) return;
            popClock = Random.Range(0.8f, 4.5f);
            Fire fire = fires[Random.Range(0, fires.Count)];
            if (fire.time <= 0f || fire.age < 1f) return;
            if (fire.node >= 0 && math.lengthsq(aircraft.vel[fire.node]) > 100f) return;      // only in wreckage at rest
            Vector3 at = (fire.node >= 0 ? At(fire.node) : fire.at) + Vector3.up;
            flashes.Add(new Flash { at = at + Vector3.up, size = 0.12f * bulk });
            Emit(glow, at, Vector3.zero, 9f * few, 0.2f, new Color(1f, 0.7f, 0.35f, 0.8f));
            volumes.Burst(Volumes.Kind.Fireball, at, Vector3.up * 3f, Random.Range(2f, 3.4f) * few, Random.Range(0.7f, 1.3f));
            for (int i = 0; i < Mathf.RoundToInt(45f * few); i++)
                Emit(sparks, at, Outwards(5f, 80f) * (Random.Range(8f, 30f) * few), Random.Range(0.18f, 0.4f), Random.Range(0.4f, 1.5f), Spark());
            for (int i = 0; i < Mathf.RoundToInt(12f * few); i++)
                shrapnel.Add(at, Outwards(20f, 75f) * (Random.Range(6f, 24f) * few), Random.Range(0.1f, 0.45f) * few, Random.value < 0.6f ? Shrapnel.Kind.Charred : Scrap(),
                    i < 2 ? Random.Range(1f, 3f) : 0f);
            booms.Add(new Boom { at = at, size = 0.16f * bulk });
        }

        /// <summary>Burning fuel creeping on across the grass.</summary>
        void Creep(float dt)
        {
            creepClock -= dt;
            if (creepClock > 0f || popUntil <= 0f || fires.Count >= MaxFires || fires.Count == 0) return;
            creepClock = 0.9f;
            Fire from = fires[Random.Range(0, fires.Count)];
            if (from.time < 10f || from.age < 2f || from.node >= 0 && math.lengthsq(aircraft.vel[from.node]) > 9f) return;
            Vector3 at = from.node >= 0 ? At(from.node) : from.at;
            if (at.y - ground.Height(at.x, at.z) > 6f) return;
            Vector2 step = (Random.insideUnitCircle.normalized * Random.Range(2.5f, 7f) + new Vector2(1.4f, 0.6f)) * lift;
            var spot = new Vector3(at.x + step.x, 0f, at.z + step.y);
            spot.y = ground.Height(spot.x, spot.z) + 0.2f;
            if (Mathf.Abs(spot.x) < 24f && Mathf.Abs(spot.z) < 1500f && Random.value < 0.7f) return;      // little to burn on tarmac
            Ignite(-1, spot, Random.Range(0.5f, 1.1f), Random.Range(18f, 40f), false);
            scorch.Add(spot, Random.Range(2.5f, 4.5f) * lift);
        }

        // ------------------------------------------------------------ every frame
        public void Update(float dt, List<Flake> flakes)
        {
            jolt = 0f;
            if (dt <= 0f) return;
            using var timed = updating.Auto();

            volumes.Begin();
            Impacts();
            Splashes();
            Furrows(dt);
            Breakage(flakes);
            Engines(dt);
            Trees();
            Leaking(dt);

            for (int i = pending.Count - 1; i >= 0; i--)
            {
                Pending p = pending[i];
                p.wait -= dt;
                if (p.wait > 0f) continue;
                pending.RemoveAt(i);
                Vector3 at = p.main ? p.spot : At(p.node);     // the main one goes up where it struck
                Explode(at, p.drift, p.size);
                popUntil = Mathf.Max(popUntil, 35f);
                if (p.main)
                {
                    FuelFire(at);
                    if (p.size > 0.95f && !aircraft.frame.helicopter) Inferno(at, p.size);
                }
            }

            CookOff(dt);
            Creep(dt);
            Burn(dt);
            Lick(dt);
            volumes.Update(dt);
            using (scraps.Auto()) shrapnel.Update(dt, ground, trail);
            Lighting(dt);

            // flame, smoke and vapour flow round the airframe rather than through it
            using (hulling.Auto())
            {
                hull.Build(aircraft);
                hull.Deflect(flame);
                hull.Deflect(jets);
                hull.Deflect(smoke);
                hull.Deflect(vapour);
            }
        }

        void Impacts()
        {
            geyserWait -= Time.deltaTime;
            int dustLeft = 30, clodsLeft = 18, sparksLeft = 170, geysers = geyserWait > 0f ? 0 : 3;
            foreach (float4 hit in aircraft.impacts)
            {
                var at = new Vector3(hit.x, hit.y, hit.z);
                float speed = Mathf.Abs(hit.w);
                // a piece hitting the ground far below should not shake the aircraft still flying
                jolt = Mathf.Max(jolt, speed * Mathf.Clamp01(45f / (Vector3.Distance(at, aircraft.centre) + 1f)));
                Vector3 along = (Vector3)aircraft.velocity * 0.3f;
                along.y = Mathf.Max(along.y, 0f);
                if (hit.w < 0)
                {
                    // metal grinding on tarmac or on other metal
                    for (int i = 0; i < Mathf.Min(speed * 0.35f, 22) && sparksLeft > 0; i++, sparksLeft--)
                        Emit(sparks, at + Vector3.up * 0.15f, along * Random.Range(0.4f, 1.6f) + new Vector3(Random.Range(-8f, 8f), Random.Range(1f, 12f), Random.Range(-8f, 8f)),
                            Random.Range(0.2f, 0.45f), Random.Range(0.3f, 1.1f), Spark());
                    if (speed > 25f && Random.value < 0.2f) Emit(glow, at + Vector3.up * 0.4f, along, 2.5f, 0.09f, new Color(1f, 0.55f, 0.2f, 0.6f));
                }
                else if (dustLeft > 0 && Random.value < 0.8f)
                {
                    dustLeft--;
                    float force = Mathf.Clamp(speed / 40f, 0.15f, 1.8f);
                    Emit(dust, at + Random.insideUnitSphere + Vector3.up * 0.6f,
                        along * Random.value + new Vector3(Random.Range(-10f, 10f), Random.Range(1f, 8f), Random.Range(-10f, 10f)) * force,
                        Random.Range(2.2f, 4.4f) * (0.5f + force) * lift, Random.Range(1.6f, 4.5f), Soil(0.3f));
                    for (int i = 0; i < 1 && clodsLeft > 0 && speed > 12f; i++, clodsLeft--)
                        shrapnel.Add(at + Vector3.up * 0.3f + Random.insideUnitSphere, along * Random.value + new Vector3(Random.Range(-11f, 11f), Random.Range(4f, 22f), Random.Range(-11f, 11f)) * force * 0.8f,
                            Random.Range(0.08f, 0.4f), Shrapnel.Kind.Earth);
                    if (geysers > 0 && speed > 36f)
                    {
                        // a hard hit throws up a column of soil
                        geysers--;
                        geyserWait = 0.07f;
                        for (int i = 0; i < 9; i++)
                            Emit(dust, at + Random.insideUnitSphere * 2f + Vector3.up, along * 0.4f + new Vector3(Random.Range(-5f, 5f), Random.Range(6f, 11f + speed * 0.16f) * lift, Random.Range(-5f, 5f)),
                                Random.Range(4f, 8.5f) * lift, Random.Range(2f, 4.5f), Soil(0.36f));
                        for (int i = 0; i < 7; i++)
                            shrapnel.Add(at + Vector3.up * 0.5f, along * 0.5f + Outwards(35f, 85f) * Random.Range(10f, 14f + speed * 0.28f), Random.Range(0.12f, 0.5f), Shrapnel.Kind.Earth);
                    }
                }
            }
            SplitTanks();
        }

        /// <summary>
        /// The tanks splitting on the ground. Only the piece that actually hit burns: a tail or an engine
        /// that has dropped off does nothing to the aircraft still flying. A torn-off wing has its own fuel
        /// and goes up where it lands. How hard the main body went in decides how big its fire is.
        /// </summary>
        void SplitTanks()
        {
            if (aircraft.brokenCount <= 40) return;
            var roots = aircraft.frame.rootNodes;
            var component = aircraft.component;
            // the main tanks are wherever the wing roots are
            var body = new HashSet<int>();
            foreach (int i in roots[0]) body.Add(component[i]);
            foreach (int i in roots[1]) body.Add(component[i]);

            float into = 0f;
            int worst = -1;
            int grinding = -1;
            for (int i = 0; i < aircraft.slam.Length; i++)
            {
                Part part = aircraft.frame.part[i];
                if (part == Part.Gear || aircraft.slam[i] <= 0f) continue;
                if (body.Contains(component[i]))
                {
                    if (aircraft.slam[i] > into)
                    {
                        into = aircraft.slam[i];
                        worst = i;
                    }
                    if (grinding < 0 && math.lengthsq(aircraft.vel[i]) > 55f * 55f) grinding = i;
                }
                else if (aircraft.slam[i] > 30f && (part == Part.WingL || part == Part.WingR))
                {
                    int side = part == Part.WingL ? 0 : 1;
                    if (wingBurst[side]) continue;
                    wingBurst[side] = true;
                    Spurt(i, 9);
                    Later(i, 0.15f, Mathf.Clamp(0.45f + (aircraft.slam[i] - 30f) / 200f, 0.45f, 0.75f));
                    Ignite(i, At(i), 1.8f, Random.Range(35f, 60f), true, 0.35f);
                }
            }

            if (blown) return;
            // or it has come badly apart while still sliding fast along the ground
            bool sliding = aircraft.brokenCount > 400 && grinding >= 0;
            if (into <= 26f && !sliding) return;
            if (worst < 0) worst = grinding;

            blown = true;
            for (int side = 0; side < 2; side++)
                if (body.Contains(component[roots[side][0]]))
                    Spurt(Underside(roots[side][0], p => p == (side == 0 ? Part.WingL : Part.WingR), 3.5f), 9);
            Later(worst, 0.2f, Mathf.Clamp(0.85f + (into - 35f) / 90f, 0.85f, 1.6f), true);
            pending[pending.Count - 1].spot = At(worst);
        }

        void Breakage(List<Flake> flakes)
        {
            Vector3 drift = (Vector3)aircraft.velocity;
            var sideways = new Vector3(drift.x, 0f, drift.z);
            Departures();

            // fragments bursting apart as they drive into the ground or are blown out
            int bursts = 0;
            foreach (float4 burst in aircraft.bursts)
            {
                var at = new Vector3(burst.x, burst.y + 1f, burst.z);
                float power = burst.w;
                jolt = Mathf.Max(jolt, 45f);
                for (int i = 0; i < Mathf.RoundToInt(24f * few) && bursts < 40; i++)
                {
                    Vector3 d = Outwards(8f, 50f);
                    var kind = Scrap();
                    float size = Random.Range(0.12f, 0.75f);
                    if (i < 2) size = Random.Range(0.9f, 1.8f);
                    else if (i == 2 && Random.value < 0.6f) { kind = Random.value < 0.5f ? Shrapnel.Kind.RedBag : Shrapnel.Kind.BlueBag; size = Random.Range(0.5f, 0.9f); }
                    else if (i == 3 && Random.value < 0.5f) { kind = Shrapnel.Kind.Seat; size = Random.Range(0.9f, 1.2f); }
                    else if (i < 7) { kind = Shrapnel.Kind.Insulation; size = Random.Range(0.3f, 0.8f); }
                    else if (i < 9) { kind = Shrapnel.Kind.Paper; size = Random.Range(0.2f, 0.35f); }
                    shrapnel.Add(at + Random.insideUnitSphere * 1.5f, d * Random.Range(7f, 18f + 32f * power) + sideways * Random.Range(0.1f, 0.4f), size, kind);
                }
                bursts++;
                if (Random.value < 0.45f && at.y - GroundField.BaseHeight(at.x, at.z) < 8f)
                    Emit(dust, at, Outwards(15f, 60f) * Random.Range(6f, 18f), Random.Range(3.5f, 7f), Random.Range(2f, 4.5f), Soil(0.34f));
            }

            // sections peeling off in the wind: skin and framing, and whatever the cabin had in it
            foreach (float4 peel in aircraft.peels)
            {
                var at = new Vector3(peel.x, peel.y, peel.z);
                jolt = Mathf.Max(jolt, 12f);
                int bits = peel.w > 0.5f ? 14 : 9;
                for (int i = 0; i < bits; i++)
                {
                    var kind = i < 4 ? Shrapnel.Kind.Paint : i < 6 ? Shrapnel.Kind.Metal : i < 8 ? Shrapnel.Kind.Tube : i == 8 ? Shrapnel.Kind.Primer
                        : i == 9 ? Shrapnel.Kind.Seat : i == 10 ? Shrapnel.Kind.BlueBag : i < 12 ? Shrapnel.Kind.Paper : Shrapnel.Kind.Insulation;
                    shrapnel.Add(at + Random.insideUnitSphere, drift * Random.Range(0.75f, 0.95f) + Random.insideUnitSphere * 7f,
                        kind == Shrapnel.Kind.Seat ? 1f : Random.Range(0.12f, 0.6f), kind);
                }
            }

            foreach (Flake flake in flakes)
            {
                var carried = new Vector3(flake.velocity.x, 0f, flake.velocity.z);
                float violence = Mathf.Clamp01(flake.velocity.magnitude / 90f);
                for (int i = 0; i < 3; i++)
                    shrapnel.Add(flake.at + Random.insideUnitSphere * 0.6f, carried * Random.Range(0.35f, 0.9f) + Outwards(5f, 55f) * Random.Range(3f, 8f + 24f * violence),
                        i == 0 ? Random.Range(0.35f, 0.95f) : Random.Range(0.1f, 0.35f), flake.kind);
            }

            // slivers wherever the structure snaps
            int slivers = Mathf.Min(aircraft.broken.Length / 3, 36);
            for (int i = 0; i < slivers; i++)
            {
                Beam beam = aircraft.beams[aircraft.broken[i * 3]];
                var at = (Vector3)(float3)math.lerp(aircraft.pos[beam.a], aircraft.pos[beam.b], 0.5);
                Vector3 v = (Vector3)aircraft.vel[beam.a] * Random.Range(0.6f, 0.95f) + Random.insideUnitSphere * 8f;
                if (at.y - GroundField.BaseHeight(at.x, at.z) < 4f) v.y = Mathf.Abs(v.y) * 0.3f + Random.Range(2f, 9f);
                shrapnel.Add(at, v, Random.Range(0.1f, 0.4f), Scrap());
            }
            if (slivers > 1) jolt = Mathf.Max(jolt, Mathf.Min(slivers * 5, 60));

            var joints = aircraft.frame.joints;
            for (int j = 0; j < joints.Count; j++)
            {
                if (jointSeen[j] || !joints[j].torn) continue;
                jointSeen[j] = true;
                string name = joints[j].name;
                if (name.Contains("gear") || name.Contains("Gear")) continue;
                int node = aircraft.beams[joints[j].beams[0]].a;
                Vector3 at = At(node), v = aircraft.vel[node];

                // torn insulation and scraps
                for (int i = 0; i < Mathf.RoundToInt(55f * few); i++)
                    shrapnel.Add(at + Random.insideUnitSphere * 1.5f, v * Random.Range(0.7f, 1f) + Random.insideUnitSphere * 11f, Random.Range(0.1f, 0.75f),
                        i < 8 ? Shrapnel.Kind.Insulation : i < 14 ? Shrapnel.Kind.Paper : Scrap());

                // fuel only comes out where there is fuel: wing tanks, the belly tank and the engine lines
                Part wing = name.StartsWith("left") ? Part.WingL : Part.WingR;
                if (name.Contains("wing root"))
                {
                    if (blown || Random.value < 0.8f) Spring(Underside(node, p => p == wing, 3.5f), 1.8f, 45f, Random.Range(0.55f, 0.85f));
                }
                else if (name == "centre section")
                {
                    if (blown || Random.value < 0.8f) Spring(Underside(node, p => p >= Part.Cabin1 && p <= Part.Cabin4, 3.5f), 1.8f, 45f, Random.Range(0.55f, 0.85f));
                }
                else if (name.Contains("wing middle"))
                {
                    if (blown || Random.value < 0.5f) Spring(Underside(node, p => p == wing, 3f), 1.2f, 30f, 0.45f);
                }
                else if (name.StartsWith("fuselage"))
                {
                    for (int i = 0; i < Mathf.RoundToInt(34f * few); i++)
                    {
                        bool seat = i < Mathf.RoundToInt(10f * few), bag = !seat && i < Mathf.RoundToInt(20f * few);
                        shrapnel.Add(at + Random.insideUnitSphere * 1.5f, v * Random.Range(0.75f, 1f) + Random.insideUnitSphere * 8f + Vector3.up * 2f,
                            seat ? Random.Range(0.9f, 1.2f) : bag ? Random.Range(0.45f, 0.9f) : Random.Range(0.18f, 0.35f),
                            seat ? Shrapnel.Kind.Seat : bag ? (i % 2 == 0 ? Shrapnel.Kind.RedBag : Shrapnel.Kind.BlueBag) : Shrapnel.Kind.Paper);
                    }
                }
            }

            // an engine wrecked but still hanging on
            for (int e = 0; e < engineSeen.Length; e++)
                if (!aircraft.engineRunning[e] && !engineSeen[e] && !aircraft.EngineGone(e) && !aircraft.FanGone(e))   // a burst fan sees to itself
                {
                    engineSeen[e] = true;
                    Part pod = aircraft.frame.part[aircraft.frame.engines[e].back];
                    Spring(Underside(aircraft.frame.engines[e].back, p => p == pod, 3f), 0.9f, 40f, 0f);
                }
        }

        /// <summary>The node of the airframe nearest a spot a little way off from another, leaving engines out.</summary>
        int Toward(int from, float3 offset)
        {
            var rest = aircraft.frame.pos;
            Part part = aircraft.frame.part[from];
            float3 spot = rest[from] + offset;
            int best = from;
            for (int i = 0; i < rest.Count; i++)
                if (aircraft.frame.part[i] == part && math.distancesq(rest[i], spot) < math.distancesq(rest[best], spot)) best = i;
            return best;
        }

        /// <summary>
        /// Engines that have just let go. The fuel lines torn out with one stream white from where it
        /// hung, and go on streaming. Nothing blows up: the engine catches first, then the pylon, then
        /// the fire works its way into the wing round it.
        /// </summary>
        void Departures()
        {
            for (; lossesSeen < aircraft.losses.Count; lossesSeen++)
            {
                Aircraft.Loss loss = aircraft.losses[lossesSeen];
                EngineSpec spec = aircraft.frame.engines[loss.engine];
                int stub = loss.stub;
                Vector3 at = At(stub), v = aircraft.vel[stub];
                engineSeen[loss.engine] = true;
                jolt = Mathf.Max(jolt, 55f);
                for (int i = 0; i < 60; i++)
                    Emit(sparks, at, v * Random.Range(0.7f, 1f) + Random.insideUnitSphere * 14f, Random.Range(0.18f, 0.4f), Random.Range(0.3f, 1.2f), Spark());
                for (int i = 0; i < 34; i++)
                    shrapnel.Add(at + Random.insideUnitSphere, v * Random.Range(0.75f, 0.95f) + Random.insideUnitSphere * 9f, Random.Range(0.12f, 0.55f), i < 10 ? Shrapnel.Kind.Tube : Scrap());

                leaks.RemoveAll(l => math.distance(aircraft.frame.pos[l.node], aircraft.frame.pos[stub]) < 3f);
                leaks.Add(new Leak { node = stub, size = 1f, ignite = -1f, time = 70f, steady = true });
                leaks.Add(new Leak { node = spec.back, size = 0.7f, ignite = -1f, time = 2f });

                if (!loss.flew && Random.value > 0.7f) continue;     // sometimes it just leaks
                float first = loss.flew ? 1.8f : 2.6f;
                float inward = aircraft.frame.pos[stub].x < 0f ? 1f : -1f;
                Ignite(spec.back, at, 1.3f, Random.Range(25f, 40f), false, first);
                Ignite(stub, at, 1.15f, 75f, false, first + 1.7f);
                Ignite(Toward(stub, new float3(0f, 0f, -2f)), at, 1f, 70f, false, first + 4f);
                Ignite(Toward(stub, new float3(inward * 2f, 0f, -0.6f)), at, 0.9f, 65f, false, first + 6.5f);
                Ignite(Toward(stub, new float3(-inward * 2f, 0f, -1.4f)), at, 0.9f, 65f, false, first + 9f);
            }
        }

        /// <summary>
        /// A fuel line or tank has split and streams white mist. In a ground crash it catches within a
        /// second or so; torn open in mid-air it may only stream out and never light.
        /// </summary>
        void Spring(int node, float size, float burn, float blast)
        {
            if (leaks.Count >= MaxLeaks) return;
            foreach (Leak other in leaks)
                if (math.distance(aircraft.frame.pos[other.node], aircraft.frame.pos[node]) < 2.5f) return;
            float ignite = Random.value < (blown ? 1f : 0.5f) ? Random.Range(0.5f, 1.6f) : -1f;
            if (ignite < 0f || !blown) blast = 0f;      // in the air it burns, it does not go off like a bomb
            leaks.Add(new Leak
            {
                node = node, size = size, burn = burn, blast = blast, ignite = ignite,
                time = ignite < 0f ? Random.Range(3.5f, 7f) : ignite + Random.Range(0.3f, 0.9f)
            });
        }

        void Leaking(float dt)
        {
            for (int k = leaks.Count - 1; k >= 0; k--)
            {
                Leak leak = leaks[k];
                leak.time -= dt;
                Vector3 at = At(leak.node), v = aircraft.vel[leak.node];
                if (leak.ignite > 0f)
                {
                    leak.ignite -= dt;
                    if (leak.ignite <= 0f)
                    {
                        Ignite(leak.node, at, leak.size, leak.burn, false);
                        popUntil = Mathf.Max(popUntil, 20f);
                        flashes.Add(new Flash { at = at + Vector3.up, size = 0.15f });
                        Emit(glow, at, v * 0.5f, 7f * leak.size * few, 0.22f, new Color(1f, 0.62f, 0.25f, 0.8f));
                        volumes.Burst(Volumes.Kind.Fireball, at, v * 0.5f, leak.size * 2.6f * few, 1.1f);
                        if (leak.blast > 0f) Later(leak.node, Random.Range(0.15f, 0.9f), leak.blast);
                    }
                }
                if (leak.time <= 0f)
                {
                    leaks.RemoveAt(k);
                    continue;
                }

                // a jet under the break, filled in along the path so it streams out behind
                float flow = Mathf.Clamp01(leak.time * (leak.steady ? 0.25f : 1f));
                int along = Mathf.Clamp(Mathf.CeilToInt(v.magnitude * dt / 0.9f), 1, 4);
                leak.clock -= dt;
                if (along == 1 && leak.clock > 0f) continue;
                leak.clock = 0.04f;
                for (int i = 0; i < along; i++)
                {
                    Vector3 spot = at + Vector3.down * 0.6f - v * (dt * (i + Random.value) / along) + Random.insideUnitSphere * 0.15f;
                    Vector3 jet = Vector3.down * Random.Range(1.5f, 4f) + Random.insideUnitSphere * 1.3f;
                    if (leak.steady) Emit(vapour, spot, v * 0.18f + jet * 0.6f, Random.Range(1.9f, 2.9f) * few, Random.Range(1.8f, 3.2f), White(0.7f * flow));
                    else Emit(vapour, spot, v * 0.3f + jet, Random.Range(1.7f, 2.6f) * leak.size * few, Random.Range(0.6f, 1.4f), White(0.62f * flow));
                }
            }
        }

        void Burn(float dt)
        {
            foreach (Fire fire in fires)
            {
                if (fire.time <= 0f) continue;
                fire.age += dt;
                if (fire.age < 0f) continue;
                fire.time -= dt;
                Vector3 at = fire.node >= 0 ? At(fire.node) : fire.at;
                Vector3 v = fire.node >= 0 ? (Vector3)aircraft.vel[fire.node] : Vector3.zero;
                bool moving = v.sqrMagnitude > 144f;
                float strength = Mathf.Clamp01(fire.time / 10f);
                float growth = Mathf.SmoothStep(0f, 1f, fire.age / 1.8f);
                float size = fire.size * (0.4f + 0.6f * strength) * Mathf.Lerp(0.25f, 1f, growth);

                // the body of the fire, sat just off the side of whatever it is burning on
                Vector3 seat = at;
                if (fire.node >= 0) seat += (at - (Vector3)aircraft.centre).normalized * Mathf.Min(size * 0.35f, 0.9f);
                Vector3 tail = moving ? -v.normalized * Mathf.Min(v.magnitude / 18f, 5f) : Vector3.zero;
                volumes.Hold(moving ? Volumes.Kind.Stream : Volumes.Kind.Fire, seat, size * (moving ? 0.95f : 1.25f) + 0.3f,
                    strength * Mathf.Lerp(0.55f, 1f, growth), tail, fire.seed);

                if (moving)
                {
                    // one tongue of flame trailing from the source: streaks that travel nearly as fast as it
                    // does, spread down its length rather than along the path, so a slow frame leaves no gaps
                    Vector3 back = -v.normalized;
                    float length = Mathf.Min(v.magnitude * 0.06f, 6f) * (0.55f + size * 0.4f);
                    fire.flameClock = Mathf.Max(fire.flameClock - dt, -0.1f);
                    while (fire.flameClock <= 0f)
                    {
                        fire.flameClock += 0.011f;
                        float u = Random.value * Random.value;
                        Emit(jets, at + back * (u * length) + Random.insideUnitSphere * (size * (0.12f + u * 0.35f)),
                            v * Random.Range(0.9f, 0.97f) + Random.insideUnitSphere * 2.5f,
                            size * Random.Range(0.55f, 1.05f) * (1.1f - u * 0.5f), Random.Range(0.09f, 0.24f), Blaze());
                    }

                    // smoke shed along the way come since the last puff, one every metre or so whatever the
                    // frame rate, left behind in the air
                    float spacing = size * 0.55f + 0.45f;
                    if (!fire.trailing || (at - fire.last).sqrMagnitude > 1600f) fire.last = at;
                    fire.trailing = true;
                    float gone = Vector3.Distance(fire.last, at);
                    int along = gone < spacing ? 0 : Mathf.Min(Mathf.CeilToInt(gone / spacing), 24);
                    for (int i = 0; i < along; i++)
                    {
                        Vector3 spot = Vector3.Lerp(fire.last, at, (i + Random.value) / along) + Random.insideUnitSphere * (size * 0.3f);
                        Color fumes = Color.Lerp(White(0.5f), Soot(0.92f), (fire.age - 0.2f) / 0.8f);
                        Emit(smoke, spot - v * 0.04f, v * 0.06f + Vector3.up * 1.5f + Random.insideUnitSphere * 0.8f, size * Random.Range(3.2f, 4.4f), Random.Range(4.5f, 7.5f), fumes);
                    }
                    if (along > 0) fire.last = at;
                    continue;
                }
                fire.trailing = false;

                fire.flameClock -= dt;
                for (int guard = 0; fire.flameClock <= 0f && guard < 3; guard++)
                {
                    fire.flameClock += 0.07f;
                    Vector3 spot = at, outward = Vector3.zero;
                    if (fire.near != null && fire.near.Length > 0)
                    {
                        // small tongues come off the structure all round the break, not from one point
                        int n = fire.near[Random.Range(0, fire.near.Length)];
                        if (aircraft.component[n] == aircraft.component[fire.node])
                        {
                            spot = At(n);
                            outward = (spot - (Vector3)aircraft.centre).normalized;
                        }
                        spot += Random.insideUnitSphere * (size * 0.35f);
                    }
                    else
                    {
                        Vector2 disc = Random.insideUnitCircle * (size * 1.2f);
                        spot += new Vector3(disc.x, Random.Range(-0.1f, 0.4f), disc.y);
                    }
                    Color blaze = Blaze();
                    blaze.a = strength * 0.4f + 0.6f;
                    Emit(flame, spot, v * 0.4f + outward * Random.Range(0.4f, 2f) + Vector3.up * (Random.Range(2f, 6.5f) * lift),
                        size * Random.Range(0.5f, 1.3f), Random.Range(0.35f, 0.95f), blaze);
                    if (Random.value < 0.14f)
                        Emit(embers, spot, v * 0.2f + Random.insideUnitSphere * 3f + Vector3.up * (Random.Range(3f, 10f) * lift),
                            Random.Range(0.16f, 0.36f), Random.Range(1.5f, 3.5f), Spark());
                }

                fire.smokeClock -= dt;
                for (int guard = 0; fire.smokeClock <= 0f && guard < 3; guard++)
                {
                    fire.smokeClock += (fire.tall ? 0.09f : 0.22f) / lift;
                    Emit(smoke, at + Random.insideUnitSphere * size + Vector3.up * (size * 2.6f),
                        v * 0.12f + Vector3.up * (Random.Range(3.5f, 7.5f) * lift) + Random.insideUnitSphere,
                        size * Random.Range(2f, 3.4f) + lift, (fire.tall ? Random.Range(11f, 19f) : Random.Range(5f, 10f)) * lift, Fumes(fire.age, fire.time));
                }
            }
        }

        /// <summary>Which parts of the structure have fire on them, and what that does to the paint.</summary>
        void Lick(float dt)
        {
            lickClock += dt;
            if (lickClock < 0.1f) return;
            lickClock = 0f;
            for (int i = 0; i < aircraft.aflame.Length; i++) aircraft.aflame[i] *= 0.7f;
            foreach (Fire fire in fires)
            {
                if (fire.time <= 0f || fire.age <= 0f) continue;
                Vector3 at = fire.node >= 0 ? At(fire.node) : fire.at;
                float heat = Mathf.Clamp01(fire.time / 10f) * Mathf.Clamp01(fire.age / 1.5f);
                float reach = fire.size * 2.6f + 0.6f;
                for (int i = 0; i < aircraft.pos.Length; i++)
                {
                    float3 d = (float3)aircraft.pos[i] - (float3)at;
                    float far = math.lengthsq(d);
                    if (far >= reach * reach) continue;
                    float close = 1f - Mathf.Sqrt(far) / reach;
                    aircraft.aflame[i] = Mathf.Max(aircraft.aflame[i], Mathf.Clamp01(heat * (close * 1.3f + 0.2f)));
                    aircraft.burnt[i] = Mathf.Min(aircraft.burnt[i] + 0.012f * close * heat, 1f);
                }
            }
        }

        void Lighting(float dt)
        {
            glimmers.Clear();
            for (int i = flashes.Count - 1; i >= 0; i--)
            {
                Flash flash = flashes[i];
                flash.age += dt;
                float power = flash.size * Mathf.Exp(-flash.age * 3.8f);
                if (power < 0.02f)
                {
                    flashes.RemoveAt(i);
                    continue;
                }
                glimmers.Add(new Glimmer { at = flash.at, colour = new Color(1f, 0.64f, 0.30f), intensity = 3200f * power, range = 190f * flash.size + 12f });
            }
            bool alight = false;
            for (int i = 0; i < fires.Count; i++)
            {
                Fire fire = fires[i];
                if (fire.time <= 0f || fire.age <= 0f) continue;
                alight |= fire.time > 8f;
                float flicker = 0.65f + 0.7f * Mathf.PerlinNoise(Time.time * 8f + i * 7.3f, i * 1.7f);
                float strength = Mathf.Clamp01(fire.time / 10f) * Mathf.Clamp01(fire.age / 1.5f);
                Vector3 at = fire.node >= 0 ? At(fire.node) : fire.at;
                glimmers.Add(new Glimmer
                {
                    at = at + Vector3.up * (fire.size * 1.5f), colour = new Color(1f, 0.48f, 0.14f),
                    intensity = 42f * fire.size * fire.size * flicker * strength, range = 12f + fire.size * 9f
                });
            }
            glimmers.Sort((a, b) => b.intensity.CompareTo(a.intensity));

            embersHeat = Mathf.MoveTowards(embersHeat, alight ? 1f : 0f, dt * 0.15f);
            Shader.SetGlobalFloat("_EmberHeat", embersHeat);

            for (int i = 0; i < Lamps; i++)
            {
                bool lit = i < glimmers.Count;
                lamps[i].enabled = lit;
                if (!lit) continue;
                Glimmer g = glimmers[i];
                lamps[i].transform.position = g.at;
                lamps[i].color = g.colour;
                lamps[i].intensity = g.intensity;
                lamps[i].range = g.range;
            }

            int shown = Mathf.Min(glimmers.Count, 8);
            for (int i = 0; i < shown; i++)
            {
                Glimmer g = glimmers[i];
                firePos[i] = new Vector4(g.at.x, g.at.y, g.at.z, g.range);
                Color c = g.colour.linear * Mathf.Min(g.intensity / 480f, 2f);
                fireColor[i] = new Vector4(c.r, c.g, c.b, 0f);
            }
            Shader.SetGlobalVectorArray("_FirePos", firePos);
            Shader.SetGlobalVectorArray("_FireColor", fireColor);
            Shader.SetGlobalFloat("_FireCount", shown);
        }

        /// <summary>
        /// How loud the roar of the fires is from a given spot, 0 to 1, and where it comes from (among the flames,
        /// weighted to the loudest). Fire carries only so far: out of earshot it is nothing.
        /// </summary>
        public float Roar(Vector3 listener, out Vector3 at)
        {
            float total = 0f;
            Vector3 weighted = Vector3.zero;
            foreach (Fire fire in fires)
            {
                if (fire.time <= 0f || fire.age <= 0f) continue;
                Vector3 spot = fire.node >= 0 ? At(fire.node) : fire.at;
                float heard = Mathf.Clamp01(fire.time / 10f) * fire.size * 0.5f * Sound.Fall(Vector3.Distance(spot, listener), 12f, 60f + fire.size * 40f);
                total += heard;
                weighted += spot * heard;
            }
            at = total > 0f ? weighted / total : listener;
            return Mathf.Clamp01(total);
        }

        /// <summary>How much fuel can be heard pouring out, 0 to 1, and from where.</summary>
        public float Hiss(Vector3 listener, out Vector3 at)
        {
            float total = 0f;
            Vector3 weighted = Vector3.zero;
            foreach (Leak leak in leaks)
            {
                Vector3 spot = At(leak.node);
                float heard = Mathf.Clamp01(leak.time * 0.25f) * leak.size * 0.9f * Sound.Fall(Vector3.Distance(spot, listener), 5f, 70f);
                total += heard;
                weighted += spot * heard;
            }
            at = total > 0f ? weighted / total : listener;
            return Mathf.Clamp01(total);
        }

        /// <summary>Wreckage and volumes are drawn by hand, which has to be asked for every frame.</summary>
        public void Draw()
        {
            using var timed = drawing.Auto();
            shrapnel.Draw();
            volumes.Draw(hull);
        }

        /// <summary>Keeps particles in step with slow motion and pause.</summary>
        public void SetTimeScale(float scale)
        {
            foreach (var ps in systems)
            {
                var main = ps.main;
                main.simulationSpeed = scale;
            }
        }

        public void Dispose()
        {
            Shader.SetGlobalFloat("_FireCount", 0f);
            shrapnel.Dispose();
            volumes.Dispose();
            hull.Dispose();
            foreach (var m in materials) UnityEngine.Object.Destroy(m);
            UnityEngine.Object.Destroy(root);
        }
    }
}
