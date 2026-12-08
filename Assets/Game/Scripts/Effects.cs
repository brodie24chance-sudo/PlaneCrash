using System;
using System.Collections.Generic;
using Unity.Mathematics;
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
    public class Effects : IDisposable
    {
        public struct Boom
        {
            public Vector3 at;
            public float size;
        }

        class Fire
        {
            public int node = -1;              // follows this node, or stays put when -1
            public int[] near;                 // spots on the structure round it that flames come from
            public Vector3 at;
            public float time, size, age, flameClock, smokeClock, seed;
            public bool tall;                  // feeds a towering column of smoke
        }

        class Leak
        {
            public int node;
            public float time, ignite, size, burn, blast, clock;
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

        readonly Aircraft aircraft;
        readonly GroundField ground;
        readonly Scorch scorch;
        readonly GameObject root;
        readonly List<Material> materials = new List<Material>();
        readonly List<ParticleSystem> systems = new List<ParticleSystem>();
        readonly ParticleSystem smoke, vapour, dust, flame, glow, sparks, embers;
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
        readonly bool[] engineSeen = new bool[2];

        bool blown;
        int explosions;
        float lickClock, popClock = 2f, popUntil, creepClock = 1f, geyserWait, embersHeat;

        /// <summary>Explosions that went off in the last update, for sound and the camera.</summary>
        public readonly List<Boom> booms = new List<Boom>();
        /// <summary>How hard the last frame's worst hit was, for camera shake and sound.</summary>
        public float jolt;

        public Effects(Aircraft aircraft, GroundField ground, Scorch scorch)
        {
            this.aircraft = aircraft;
            this.ground = ground;
            this.scorch = scorch;
            jointSeen = new bool[aircraft.frame.joints.Count];
            root = new GameObject("Effects");

            //              name     max  mode glow soft  gravity  drag  size over life                 opacity over life                                    order
            smoke = Make("Smoke", 11000, 0, 1f, 4f, -0.015f, 0.9f, Curve(0.6f, 0.2f, 1.25f, 2.8f), Fade(0f, 0.55f, 0.05f, 1f, 0.55f, 0.7f, 1f, 0f), 0f);
            vapour = Make("Vapour", 3500, 0, 1.55f, 2.5f, 0.04f, 1.5f, Curve(0.4f, 0.3f, 1.7f, 3.3f), Fade(0f, 0.7f, 0.06f, 1f, 0.45f, 0.5f, 1f, 0f), -8f);
            dust = Make("Dust", 3200, 0, 1f, 2.5f, 0.06f, 1.7f, Curve(0.45f, 0.25f, 1.3f, 2.1f), Fade(0f, 0.35f, 0.05f, 1f, 0.5f, 0.55f, 1f, 0f), 6f);
            flame = Make("Flame", 4200, 1, 1f, 1.5f, -0.28f, 2f, Curve(0.65f, 0.25f, 1.1f, 1.2f), Fade(0f, 0.6f, 0.15f, 1f, 0.65f, 0.9f, 1f, 0f), -30f);
            glow = Make("Glow", 200, 2, 4f, 5f, 0f, 0f, Curve(1f, 0.5f, 0.9f, 0.7f), Fade(0f, 1f, 0.3f, 0.6f, 0.7f, 0.2f, 1f, 0f), -60f);
            sparks = Make("Sparks", 4000, 2, 9f, 0.2f, 1f, 0.2f, null, Fade(0f, 1f, 0.4f, 1f, 0.75f, 0.8f, 1f, 0f), -50f);
            embers = Make("Embers", 1400, 2, 7f, 0.5f, 0.08f, 0.5f, null, Fade(0f, 1f, 0.4f, 1f, 0.7f, 0.7f, 1f, 0f), -45f);

            var streak = sparks.GetComponent<ParticleSystemRenderer>();
            streak.renderMode = ParticleSystemRenderMode.Stretch;
            streak.velocityScale = 0.025f;
            streak.lengthScale = 1.6f;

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
                    Emit(flame, spot, velocity * 0.2f + Vector3.up * 1.5f, 0.6f + size * Random.Range(1.4f, 2.4f), Random.Range(0.2f, 0.45f), Color.white);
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

        static Color Soil(float alpha) => new Color(Random.Range(0.48f, 0.60f), 0.43f, 0.31f, alpha);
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

        void Later(int node, float wait, float size, bool main = false)
        {
            pending.Add(new Pending { node = node, wait = wait, size = size, drift = (Vector3)aircraft.velocity, main = main });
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
                    Random.Range(1f, 2.2f), Random.Range(0.6f, 1.5f), White(0.45f));
            }
        }

        void Explode(Vector3 at, Vector3 drift, float size)
        {
            if (explosions >= MaxExplosions) return;
            explosions++;
            float floor = ground.Height(at.x, at.z);
            aircraft.QueueBlast(at, size);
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
            for (int i = 0; i < 60; i++)
            {
                Vector3 d = Random.onUnitSphere;
                if (low) d.y = Mathf.Abs(d.y) * 0.8f;
                bool rising = i % 3 == 0;
                Vector3 v = d * (size * Random.Range(9f, rising ? 14f : 34f)) + drift * Random.Range(0.1f, 0.45f)
                            + Vector3.up * (rising ? Random.Range(7f, 17f) : Random.Range(1f, 6f));
                Emit(flame, at + d * (size * Random.Range(1f, 4f)), v, size * Random.Range(1.4f, 3.8f), Random.Range(0.5f, rising ? 1.9f : 1.2f), Blaze());
            }
            int clouds = low ? 70 : 26;
            for (int i = 0; i < clouds; i++)
            {
                Vector3 d = Random.onUnitSphere;
                d.y = Mathf.Abs(d.y);
                Emit(smoke, at + d * (size * 3.5f), d * (size * Random.Range(1f, 6f)) + drift * 0.12f + Vector3.up * Random.Range(3f, 10f),
                    size * Random.Range(5.5f, 11f), Random.Range(8f, 17f), Soot(0.95f));
            }
            if (low)
            {
                // blast wave kicking dust off the ground
                for (int i = 0; i < 56; i++)
                {
                    float round = i / 56f * Mathf.PI * 2f + Random.Range(-0.1f, 0.1f);
                    var way = new Vector3(Mathf.Cos(round), 0f, Mathf.Sin(round));
                    Emit(dust, new Vector3(at.x, floor + 1.2f, at.z) + way * (3f * size), way * (size * Random.Range(22f, 48f)) + Vector3.up * Random.Range(0.5f, 5f),
                        size * Random.Range(2.8f, 6f), Random.Range(1.8f, 3.8f), Soil(0.65f));
                }
                scorch.Add(new Vector3(at.x, floor, at.z), 13f * size);
            }
            for (int i = 0; i < 190; i++)
            {
                Vector3 d = Random.onUnitSphere;
                if (low) d.y = Mathf.Abs(d.y);
                Emit(sparks, at, d * (size * Random.Range(14f, 62f)) + drift * 0.3f, Random.Range(0.2f, 0.55f), Random.Range(0.5f, 2.4f), Spark());
            }
            for (int i = 0; i < 90; i++)
                Emit(embers, at + Random.insideUnitSphere * (4f * size), Random.insideUnitSphere * 9f + Vector3.up * Random.Range(3f, 16f),
                    Random.Range(0.2f, 0.5f), Random.Range(2f, 5f), Spark());
            for (int i = 0; i < 190; i++)
            {
                Vector3 d = Outwards(low ? 12f : -60f, 74f);
                bool big = i % 12 == 0;
                shrapnel.Add(at + d * 2f, d * (size * Random.Range(9f, big ? 30f : 50f)) + drift * Random.Range(0.2f, 0.7f),
                    big ? Random.Range(1f, 1.9f) : Random.Range(0.12f, 0.8f), Random.value < 0.4f ? Shrapnel.Kind.Charred : Scrap(), i < 9 ? Random.Range(1f, 3f) : 0f);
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

            volumes.Burst(Volumes.Kind.Fireball, at + Vector3.up * 5f, Vector3.up * 9f, 15f + 11f * huge, 3.6f + 1.6f * huge);
            for (int i = 0; i < 5; i++)
            {
                Vector3 d = Outwards(5f, 75f);
                volumes.Burst(Volumes.Kind.Fireball, at + d * (7f + 8f * huge), d * Random.Range(9f, 20f) + Vector3.up * 4f,
                    Random.Range(7f, 11f) + 5f * huge, Random.Range(2.4f, 4.2f));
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
                Ignite(roots[side][Random.Range(0, roots[side].Count)], at, 3.3f, Random.Range(45f, 70f), true);
            float floor = ground.Height(at.x, at.z);
            if (at.y - floor > 15f) return;
            for (int i = 0; i < 10; i++)
            {
                float out01 = (i + 1) / 10f;
                Vector2 around = Random.insideUnitCircle.normalized * (3f + out01 * 17f);
                var spot = new Vector3(at.x + around.x, 0f, at.z + around.y);
                spot.y = ground.Height(spot.x, spot.z) + 0.4f;
                Ignite(-1, spot, Random.Range(1.8f, 3.4f), Random.Range(45f, 90f), i % 4 == 1, 0.2f + out01 * 2.5f);
                scorch.Add(spot, Random.Range(3.5f, 7.5f));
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
            Vector3 at = (fire.node >= 0 ? At(fire.node) : fire.at) + Vector3.up;
            flashes.Add(new Flash { at = at + Vector3.up, size = 0.12f });
            Emit(glow, at, Vector3.zero, 9f, 0.2f, new Color(1f, 0.7f, 0.35f, 0.8f));
            volumes.Burst(Volumes.Kind.Fireball, at, Vector3.up * 3f, Random.Range(2f, 3.4f), Random.Range(0.7f, 1.3f));
            for (int i = 0; i < 45; i++)
                Emit(sparks, at, Outwards(5f, 80f) * Random.Range(8f, 30f), Random.Range(0.18f, 0.4f), Random.Range(0.4f, 1.5f), Spark());
            for (int i = 0; i < 12; i++)
                shrapnel.Add(at, Outwards(20f, 75f) * Random.Range(6f, 24f), Random.Range(0.1f, 0.45f), Random.value < 0.6f ? Shrapnel.Kind.Charred : Scrap(),
                    i < 2 ? Random.Range(1f, 3f) : 0f);
            booms.Add(new Boom { at = at, size = 0.16f });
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
            Vector2 step = Random.insideUnitCircle.normalized * Random.Range(2.5f, 7f) + new Vector2(1.4f, 0.6f);
            var spot = new Vector3(at.x + step.x, 0f, at.z + step.y);
            spot.y = ground.Height(spot.x, spot.z) + 0.2f;
            if (Mathf.Abs(spot.x) < 24f && Mathf.Abs(spot.z) < 1500f && Random.value < 0.7f) return;      // little to burn on tarmac
            Ignite(-1, spot, Random.Range(0.5f, 1.1f), Random.Range(18f, 40f), false);
            scorch.Add(spot, Random.Range(2.5f, 4.5f));
        }

        // ------------------------------------------------------------ every frame
        public void Update(float dt, List<Flake> flakes)
        {
            jolt = 0f;
            booms.Clear();
            if (dt <= 0f) return;

            volumes.Begin();
            Impacts();
            Breakage(flakes);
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
                    if (p.size > 0.95f) Inferno(at, p.size);
                }
            }

            CookOff(dt);
            Creep(dt);
            Burn(dt);
            Lick(dt);
            volumes.Update(dt);
            shrapnel.Update(dt, ground, trail);
            Lighting(dt);

            // flame, smoke and vapour flow round the airframe rather than through it
            hull.Build(aircraft);
            hull.Deflect(flame);
            hull.Deflect(smoke);
            hull.Deflect(vapour);
        }

        void Impacts()
        {
            geyserWait -= Time.deltaTime;
            int dustLeft = 30, clodsLeft = 40, sparksLeft = 170, geysers = geyserWait > 0f ? 0 : 3;
            foreach (float4 hit in aircraft.impacts)
            {
                var at = new Vector3(hit.x, hit.y, hit.z);
                float speed = Mathf.Abs(hit.w);
                jolt = Mathf.Max(jolt, speed);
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
                        along * Random.value + new Vector3(Random.Range(-8f, 8f), Random.Range(2f, 14f), Random.Range(-8f, 8f)) * force,
                        Random.Range(1.4f, 3.2f) * (0.5f + force), Random.Range(1.6f, 4.5f), Soil(0.55f));
                    for (int i = 0; i < 3 && clodsLeft > 0 && speed > 12f; i++, clodsLeft--)
                        shrapnel.Add(at + Vector3.up * 0.3f + Random.insideUnitSphere, along * Random.value + new Vector3(Random.Range(-11f, 11f), Random.Range(4f, 22f), Random.Range(-11f, 11f)) * force * 0.8f,
                            Random.Range(0.1f, 0.75f), Shrapnel.Kind.Earth);
                    if (geysers > 0 && speed > 36f)
                    {
                        // a hard hit throws up a column of soil
                        geysers--;
                        geyserWait = 0.07f;
                        for (int i = 0; i < 9; i++)
                            Emit(dust, at + Random.insideUnitSphere * 2f + Vector3.up, along * 0.4f + new Vector3(Random.Range(-5f, 5f), Random.Range(6f, 11f + speed * 0.16f), Random.Range(-5f, 5f)),
                                Random.Range(3.5f, 7.5f), Random.Range(2f, 4.5f), Soil(0.55f));
                        for (int i = 0; i < 14; i++)
                            shrapnel.Add(at + Vector3.up * 0.5f, along * 0.5f + Outwards(35f, 85f) * Random.Range(10f, 14f + speed * 0.28f), Random.Range(0.15f, 0.9f), Shrapnel.Kind.Earth);
                    }
                }
            }
            SplitTanks();
        }

        /// <summary>
        /// The first really bad meeting with the ground, soft or tarmac, splits the tanks. How hard it went
        /// in decides how big the fire is: a nosedive gets the lot at once.
        /// </summary>
        void SplitTanks()
        {
            if (blown || aircraft.brokenCount <= 40) return;
            float into = 0f;
            int worst = -1;
            for (int i = 0; i < aircraft.slam.Length; i++)
                if (aircraft.slam[i] > into)
                {
                    into = aircraft.slam[i];
                    worst = i;
                }
            // or it has come badly apart while still sliding fast
            bool grinding = false;
            if (aircraft.brokenCount > 400)
                foreach (float4 hit in aircraft.impacts)
                    if (Mathf.Abs(hit.w) > 55f && hit.y - ground.Height(hit.x, hit.z) < 2.5f)
                    {
                        grinding = true;
                        if (worst < 0) worst = aircraft.frame.rootNodes[0][0];
                        break;
                    }
            if (into <= 26f && !grinding) return;

            blown = true;
            var roots = aircraft.frame.rootNodes;
            Spurt(Underside(roots[0][0], p => p == Part.WingL, 3.5f), 9);
            Spurt(Underside(roots[1][0], p => p == Part.WingR, 3.5f), 9);
            Later(worst, 0.2f, Mathf.Clamp(0.85f + (into - 35f) / 90f, 0.85f, 1.6f), true);
            pending[pending.Count - 1].spot = At(worst);
        }

        void Breakage(List<Flake> flakes)
        {
            Vector3 drift = (Vector3)aircraft.velocity;
            var sideways = new Vector3(drift.x, 0f, drift.z);

            // fragments bursting apart as they drive into the ground or are blown out
            int bursts = 0;
            foreach (float4 burst in aircraft.bursts)
            {
                var at = new Vector3(burst.x, burst.y + 1f, burst.z);
                float power = burst.w;
                jolt = Mathf.Max(jolt, 45f);
                for (int i = 0; i < 24 && bursts < 40; i++)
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
                    Emit(dust, at, Outwards(15f, 60f) * Random.Range(6f, 18f), Random.Range(3.5f, 7f), Random.Range(2f, 4.5f), Soil(0.55f));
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
                for (int i = 0; i < 55; i++)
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
                else if (name.Contains("engine"))
                {
                    Part pod = name.StartsWith("left") ? Part.EngineL : Part.EngineR;
                    if (blown || Random.value < 0.6f) Spring(Underside(node, p => p == pod, 4f), 1f, 35f, 0.38f);
                }
                else if (name.StartsWith("fuselage"))
                {
                    for (int i = 0; i < 34; i++)
                    {
                        bool seat = i < 10, bag = !seat && i < 20;
                        shrapnel.Add(at + Random.insideUnitSphere * 1.5f, v * Random.Range(0.75f, 1f) + Random.insideUnitSphere * 8f + Vector3.up * 2f,
                            seat ? Random.Range(0.9f, 1.2f) : bag ? Random.Range(0.45f, 0.9f) : Random.Range(0.18f, 0.35f),
                            seat ? Shrapnel.Kind.Seat : bag ? (i % 2 == 0 ? Shrapnel.Kind.RedBag : Shrapnel.Kind.BlueBag) : Shrapnel.Kind.Paper);
                    }
                }
            }

            for (int e = 0; e < 2; e++)
                if (!aircraft.engineRunning[e] && !engineSeen[e])
                {
                    engineSeen[e] = true;
                    Part pod = e == 0 ? Part.EngineL : Part.EngineR;
                    Spring(Underside(aircraft.frame.engines[e].back, p => p == pod, 3f), 0.9f, 40f, 0f);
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
            if (ignite < 0f || !blown && Random.value > 0.35f) blast = 0f;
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
                        Emit(glow, at, v * 0.5f, 7f * leak.size, 0.22f, new Color(1f, 0.62f, 0.25f, 0.8f));
                        volumes.Burst(Volumes.Kind.Fireball, at, v * 0.5f, leak.size * 2.6f, 1.1f);
                        if (leak.blast > 0f) Later(leak.node, Random.Range(0.15f, 0.9f), leak.blast);
                    }
                }
                if (leak.time <= 0f)
                {
                    leaks.RemoveAt(k);
                    continue;
                }

                // a thin jet under the break, filled in along the path so it streams out behind
                float flow = Mathf.Clamp01(leak.time);
                int along = Mathf.Clamp(Mathf.CeilToInt(v.magnitude * dt / 0.9f), 1, 4);
                leak.clock -= dt;
                if (along == 1 && leak.clock > 0f) continue;
                leak.clock = 0.04f;
                for (int i = 0; i < along; i++)
                {
                    Vector3 spot = at + Vector3.down * 0.6f - v * (dt * (i + Random.value) / along) + Random.insideUnitSphere * 0.15f;
                    Vector3 jet = Vector3.down * Random.Range(1.5f, 4f) + Random.insideUnitSphere * 1.3f;
                    Emit(vapour, spot, v * 0.3f + jet, Random.Range(1.7f, 2.6f), Random.Range(0.6f, 1.4f), White(0.62f * flow));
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
                Vector3 tail = moving ? -v.normalized * Mathf.Min(v.magnitude / 24f, 3.2f) : Vector3.zero;
                volumes.Hold(moving ? Volumes.Kind.Stream : Volumes.Kind.Fire, seat, size * (moving ? 0.95f : 1.25f) + 0.3f,
                    strength * Mathf.Lerp(0.55f, 1f, growth), tail, fire.seed);

                if (moving)
                {
                    // loose tongues and smoke shed along the path just travelled, left behind in the air
                    int along = Mathf.Clamp(Mathf.CeilToInt(v.magnitude * dt / (size * 0.7f + 0.35f)), 1, 4);
                    for (int i = 0; i < along; i++)
                    {
                        Vector3 spot = at - v * (dt * (i + Random.value) / along) + Random.insideUnitSphere * (size * 0.45f);
                        Emit(flame, spot, v * Random.Range(0.25f, 0.6f) + Random.insideUnitSphere * 5f, size * Random.Range(0.6f, 1.5f), Random.Range(0.1f, 0.4f), Blaze());
                        Color fumes = Color.Lerp(White(0.5f), Soot(0.92f), (fire.age - 0.2f) / 0.8f);
                        Emit(smoke, spot - v * 0.05f, v * 0.08f + Vector3.up * 1.5f + Random.insideUnitSphere * 1.2f, size * Random.Range(2.8f, 4.4f), Random.Range(2.5f, 4.5f), fumes);
                    }
                    continue;
                }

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
                    Emit(flame, spot, v * 0.4f + outward * Random.Range(0.4f, 2f) + Vector3.up * Random.Range(2f, 6.5f),
                        size * Random.Range(0.5f, 1.3f), Random.Range(0.35f, 0.95f), blaze);
                    if (Random.value < 0.14f)
                        Emit(embers, spot, v * 0.2f + Random.insideUnitSphere * 3f + Vector3.up * Random.Range(3f, 10f),
                            Random.Range(0.16f, 0.36f), Random.Range(1.5f, 3.5f), Spark());
                }

                fire.smokeClock -= dt;
                for (int guard = 0; fire.smokeClock <= 0f && guard < 3; guard++)
                {
                    fire.smokeClock += fire.tall ? 0.09f : 0.22f;
                    Emit(smoke, at + Random.insideUnitSphere * size + Vector3.up * (size * 2.6f),
                        v * 0.12f + Vector3.up * Random.Range(3.5f, 7.5f) + Random.insideUnitSphere,
                        size * Random.Range(2f, 3.4f) + 1f, fire.tall ? Random.Range(11f, 19f) : Random.Range(5f, 10f), Fumes(fire.age, fire.time));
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

        /// <summary>How loud the roar of the fires is from a given spot.</summary>
        public float Roar(Vector3 listener)
        {
            float total = 0f;
            foreach (Fire fire in fires)
            {
                if (fire.time <= 0f || fire.age <= 0f) continue;
                Vector3 at = fire.node >= 0 ? At(fire.node) : fire.at;
                total += Mathf.Clamp01(fire.time / 10f) * fire.size * 0.2f / (1f + Vector3.Distance(at, listener) / 40f);
            }
            return Mathf.Clamp01(total);
        }

        /// <summary>Wreckage and volumes are drawn by hand, which has to be asked for every frame.</summary>
        public void Draw()
        {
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
