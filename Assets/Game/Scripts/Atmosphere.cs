using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PlaneCrash
{
    public enum Weather { Clear, Cloudy, Overcast, Rain, Storm, Fog, Snow }

    /// <summary>Sun and moon, sky, haze, weather, reflections and the camera's film-like finishing.</summary>
    public class Atmosphere : IDisposable
    {
        /// <summary>Layer for the aircraft and effects, which the reflection camera leaves out.</summary>
        public const int HiddenFromReflections = 2;

        struct Mood { public float cover, storm, rain, snow, fog, wet; }
        static readonly Mood[] Moods =
        {
            new Mood { cover = 0.12f },
            new Mood { cover = 0.55f },
            new Mood { cover = 0.92f, wet = 0.1f },
            new Mood { cover = 0.95f, storm = 0.35f, rain = 0.55f, wet = 1f, fog = 0.12f },
            new Mood { cover = 1f, storm = 0.9f, rain = 1f, wet = 1f, fog = 0.2f },
            new Mood { cover = 0.6f, fog = 1f, wet = 0.3f },
            new Mood { cover = 0.92f, snow = 1f, fog = 0.25f },
        };

        readonly Light sun;
        readonly Material sky;
        readonly GameObject volumeObject;
        readonly VolumeProfile profile;
        readonly ReflectionProbe probe;
        readonly ColorAdjustments grade;
        readonly Bloom bloom;
        readonly Precipitation precipitation;
        float kick, probeTimer;

        /// <summary>Hours, 0 to 24. Moves on by itself when <see cref="Cycle"/> is on.</summary>
        public float Hour = 15.5f;
        public bool Cycle;
        public Weather Now { get; private set; } = Weather.Clear;
        Mood mood = Moods[0];
        float flash, nextFlash = 6f, thunder = -1f;
        /// <summary>Daylight, 0 at night to 1 by day: what the lights on the ground follow.</summary>
        public float Night { get; private set; }
        /// <summary>How hard it is raining or snowing, for the ears.</summary>
        public float Rain => mood.rain;
        public float Gusts => mood.cover * 0.4f + mood.storm * 0.6f;
        /// <summary>Set to the delay in seconds until thunder, when a flash has gone off.</summary>
        public float ThunderIn { get; set; } = -1f;
        public float WetGround => mood.wet;

        public Atmosphere(Camera eye)
        {
            sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.88f;

            sky = new Material(Shader.Find("PlaneCrash/Sky"));
            RenderSettings.skybox = sky;
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;

            // what the paint and bare metal mirror
            probe = new GameObject("Reflections").AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
            probe.resolution = 128;
            probe.hdr = true;
            probe.size = new Vector3(4000f, 4000f, 4000f);
            probe.farClipPlane = 6000f;
            probe.nearClipPlane = 1f;
            probe.importance = 10;
            probe.cullingMask = ~(1 << HiddenFromReflections);
            probe.shadowDistance = 0f;

            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var tone = profile.Add<Tonemapping>();
            tone.mode.Override(TonemappingMode.ACES);
            bloom = profile.Add<Bloom>();
            bloom.threshold.Override(1.05f);
            bloom.intensity.Override(0.75f);
            bloom.scatter.Override(0.68f);
            bloom.highQualityFiltering.Override(true);
            grade = profile.Add<ColorAdjustments>();
            grade.postExposure.Override(0.35f);
            grade.contrast.Override(10f);
            grade.saturation.Override(-6f);
            var vignette = profile.Add<Vignette>();
            vignette.intensity.Override(0.23f);
            vignette.smoothness.Override(0.45f);

            volumeObject = new GameObject("Finishing");
            var volume = volumeObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 10f;
            volume.sharedProfile = profile;

            var data = eye.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            data.antialiasingQuality = AntialiasingQuality.High;
            data.dithering = true;

            precipitation = new Precipitation();
            Apply(0f, true);
        }

        public void Set(Weather weather) => Now = weather;
        public void NextWeather() => Now = (Weather)(((int)Now + 1) % Moods.Length);
        /// <summary>Jumps the clock to the next of dawn, noon, dusk and midnight.</summary>
        public void NextTime()
        {
            float[] stops = { 6.3f, 12f, 17.6f, 0.2f };
            foreach (float h in stops)
                if (h > Hour + 0.05f) { Hour = h; return; }
            Hour = stops[0];
        }

        /// <summary>The jolt an explosion gives the picture: a blown-out flash.</summary>
        public void Kick(float strength) => kick = Mathf.Max(kick, Mathf.Clamp01(strength));

        static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        static Color Mix(Color a, Color b, float t) => Color.Lerp(a, b, Mathf.Clamp01(t));

        void Apply(float dt, bool snap)
        {
            Mood want = Moods[(int)Now];
            float k = snap ? 1f : 1f - Mathf.Exp(-dt * 0.35f);
            mood.cover = Mathf.Lerp(mood.cover, want.cover, k);
            mood.storm = Mathf.Lerp(mood.storm, want.storm, k);
            mood.rain = Mathf.Lerp(mood.rain, want.rain, k);
            mood.snow = Mathf.Lerp(mood.snow, want.snow, k);
            mood.fog = Mathf.Lerp(mood.fog, want.fog, k);
            mood.wet = Mathf.Lerp(mood.wet, want.wet, snap ? 1f : 1f - Mathf.Exp(-dt * 0.05f));

            float elev = Mathf.Sin((Hour - 6f) / 12f * Mathf.PI) * 66f;
            float turn = -105f + (Hour - 6f) / 12f * 210f;
            Quaternion sunRotation = Quaternion.Euler(elev, turn, 0f);
            Vector3 sunDir = -(sunRotation * Vector3.forward);
            Vector3 moonDir = new Vector3(-sunDir.x, -sunDir.y, -sunDir.z);
            if (moonDir.y < 0.15f) moonDir = new Vector3(moonDir.x, 0.15f - moonDir.y * 0.2f, moonDir.z).normalized;
            Vector3 moonDirSky = new Vector3(-sunDir.x, Mathf.Max(-sunDir.y, 0.12f), -sunDir.z).normalized;

            float night = 1f - Smooth(-9f, 3f, elev);
            Night = night;
            float gold = 1f - Smooth(2f, 24f, elev);
            Color dayH = new Color(0.56f, 0.68f, 0.82f), goldH = new Color(0.97f, 0.58f, 0.34f), nightH = new Color(0.025f, 0.035f, 0.075f);
            Color dayZ = new Color(0.10f, 0.25f, 0.55f), goldZ = new Color(0.20f, 0.28f, 0.50f), nightZ = new Color(0.004f, 0.008f, 0.026f);
            Color horizon = Mix(Mix(nightH, goldH, Smooth(-10f, 0f, elev)), dayH, Smooth(2f, 22f, elev));
            Color zenith = Mix(Mix(nightZ, goldZ, Smooth(-10f, 0f, elev)), dayZ, Smooth(2f, 22f, elev));
            Color sunColour = Mix(new Color(1f, 0.50f, 0.22f), new Color(1f, 0.97f, 0.92f), Smooth(0f, 30f, elev));

            // weather greys and darkens everything
            float grey = Mathf.Clamp01(mood.cover * 0.8f + mood.fog * 0.3f);
            float dim = 1f - mood.storm * 0.55f - mood.cover * 0.12f;
            float lum = 0.3f * horizon.r + 0.59f * horizon.g + 0.11f * horizon.b;
            horizon = Mix(horizon, new Color(lum, lum, lum * 1.03f) * 0.95f, grey) * dim;
            float zl = 0.3f * zenith.r + 0.59f * zenith.g + 0.11f * zenith.b;
            zenith = Mix(zenith, new Color(zl * 1.4f, zl * 1.4f, zl * 1.5f), grey * 0.85f) * dim;
            if (mood.fog > 0.01f) horizon = Mix(horizon, new Color(lum, lum, lum) * 1.05f, mood.fog * 0.8f);

            // lightning
            flash = Mathf.MoveTowards(flash, 0f, dt * 3.5f);
            if (mood.storm > 0.5f && !snap)
            {
                nextFlash -= dt;
                if (nextFlash <= 0f)
                {
                    flash = UnityEngine.Random.Range(0.6f, 1f);
                    nextFlash = UnityEngine.Random.Range(4f, 15f);
                    ThunderIn = UnityEngine.Random.Range(0.4f, 5f);
                }
            }

            Shader.SetGlobalVector("_SunDirection", sunDir);
            Shader.SetGlobalVector("_MoonDirection", moonDirSky);
            Shader.SetGlobalColor("_ZenithColor", zenith.linear);
            Shader.SetGlobalColor("_HorizonColor", horizon.linear);
            Shader.SetGlobalColor("_SunColor", sunColour.linear);
            Shader.SetGlobalFloat("_Cover", mood.cover);
            Shader.SetGlobalFloat("_Storm", mood.storm);
            Shader.SetGlobalFloat("_Night", night);
            Shader.SetGlobalFloat("_Lightning", flash);
            Shader.SetGlobalFloat("_Wet", mood.wet);
            Shader.SetGlobalFloat("_SnowCover", mood.snow);
            Shader.SetGlobalFloat("_NightAmount", night);

            // one directional light: the sun by day, the moon after dark
            float sunPower = Smooth(-1f, 14f, elev) * 2.15f * (1f - mood.cover * 0.82f - mood.storm * 0.1f);
            float moonPower = Smooth(-2f, -10f, elev) * 0.85f * (1f - mood.cover * 0.7f);
            if (elev > -2f)
            {
                sun.transform.rotation = sunRotation;
                sun.color = Mix(new Color(1f, 0.62f, 0.38f), new Color(1f, 0.91f, 0.78f), Smooth(0f, 25f, elev));
                sun.intensity = sunPower;
            }
            else
            {
                sun.transform.rotation = Quaternion.LookRotation(-moonDir);
                sun.color = new Color(0.55f, 0.67f, 1f);
                sun.intensity = moonPower;
            }
            sun.shadowStrength = Mathf.Lerp(0.88f, 0.5f, mood.cover);

            RenderSettings.skybox = sky;
            Color amb = Mix(zenith * 1.25f, new Color(0.45f, 0.5f, 0.6f) * 0.7f, mood.cover * 0.5f);
            amb += new Color(0.01f, 0.014f, 0.03f) * night * 2f;
            RenderSettings.ambientSkyColor = amb * Mathf.Lerp(1.5f, 1.2f, night);
            RenderSettings.ambientEquatorColor = Mix(horizon, amb, 0.4f) * 0.8f;
            RenderSettings.ambientGroundColor = new Color(0.24f, 0.21f, 0.16f) * (0.15f + 0.85f * (1f - night)) * dim * (1f - mood.snow * -1.4f);
            RenderSettings.fogColor = horizon;
            RenderSettings.fogDensity = 0.000095f + mood.fog * 0.0035f + mood.rain * 0.00045f + mood.snow * 0.0006f;
            RenderSettings.reflectionIntensity = 1f - mood.cover * 0.3f;

            precipitation.Update(mood.rain, mood.snow, mood.cover, (horizon.maxColorComponent * 0.7f + 0.05f) * (1f - night * 0.7f) + flash, dt);
            grade.postExposure.value = 0.35f + night * 0.75f + kick * kick * 0.9f + flash * 0.8f;
            bloom.intensity.value = 0.75f + kick * 1.4f + flash * 0.6f;
            grade.saturation.value = -6f - mood.cover * 18f - mood.fog * 10f;
        }

        public void Update(Vector3 focus, float dt)
        {
            kick = Mathf.MoveTowards(kick, 0f, dt * 1.6f);
            if (Cycle) Hour = (Hour + dt / 20f) % 24f;       // a day in eight minutes
            Apply(dt, false);

            probeTimer -= dt;
            if (probeTimer > 0f) return;
            probeTimer = 0.6f;
            probe.transform.position = new Vector3(focus.x, Mathf.Max(focus.y, GroundField.BaseHeight(focus.x, focus.z) + 6f), focus.z);
            probe.RenderProbe();
        }

        public void Dispose()
        {
            precipitation.Dispose();
            if (sun != null) UnityEngine.Object.Destroy(sun.gameObject);        // stopping Play may get there first
            if (probe != null) UnityEngine.Object.Destroy(probe.gameObject);
            UnityEngine.Object.Destroy(volumeObject);
            UnityEngine.Object.Destroy(profile);
            UnityEngine.Object.Destroy(sky);
        }
    }

    /// <summary>Rain and snow falling round the camera.</summary>
    public class Precipitation : IDisposable
    {
        readonly Mesh rain, snow;
        readonly Material material;
        const float Box = 70f;

        static Mesh Make(int count)
        {
            var random = new System.Random(3);
            var pos = new List<Vector3>(count * 4);
            var corner = new List<Vector2>(count * 4);
            var index = new List<int>(count * 6);
            Vector2[] c = { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            for (int i = 0; i < count; i++)
            {
                var p = new Vector3((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble());
                int o = pos.Count;
                for (int k = 0; k < 4; k++) { pos.Add(p); corner.Add(c[k]); }
                index.AddRange(new[] { o, o + 2, o + 1, o, o + 3, o + 2 });
            }
            var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(pos);
            mesh.SetUVs(1, corner);
            mesh.SetTriangles(index, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
            return mesh;
        }

        public Precipitation()
        {
            rain = Make(7000);
            snow = Make(5000);
            material = new Material(Shader.Find("PlaneCrash/Rain"));
        }

        public void Update(float rainAmount, float snowAmount, float cover, float light, float dt)
        {
            if (rainAmount > 0.02f)
            {
                material.SetVector("_Box", new Vector3(Box, Box * 0.6f, Box));
                material.SetVector("_Fall", new Vector4(22f, 0.9f + rainAmount * 0.4f, 0.022f, 0f));
                material.SetVector("_Wind", new Vector4(3f + rainAmount * 4f, 1.5f, 0, 0));
                material.SetColor("_Tint", new Color(0.7f, 0.78f, 0.9f) * Mathf.Clamp(light, 0.15f, 1.6f) + new Color(0, 0, 0, 0.5f * rainAmount));
                material.SetFloat("_Round", 0f);
                Graphics.DrawMesh(rain, Matrix4x4.identity, material, Atmosphere.HiddenFromReflections, null, 0, null, false, false);
            }
            if (snowAmount > 0.02f)
            {
                material.SetVector("_Box", new Vector3(Box, Box * 0.6f, Box));
                material.SetVector("_Fall", new Vector4(1.7f, 0.05f, 0.05f, 0.6f));
                material.SetVector("_Wind", new Vector4(1.2f, 0.6f, 0, 0));
                material.SetColor("_Tint", new Color(0.95f, 0.97f, 1f) * Mathf.Clamp(light, 0.25f, 1.4f) + new Color(0, 0, 0, 0.75f * snowAmount));
                material.SetFloat("_Round", 1f);
                Graphics.DrawMesh(snow, Matrix4x4.identity, material, Atmosphere.HiddenFromReflections, null, 0, null, false, false);
            }
        }

        public void Dispose()
        {
            UnityEngine.Object.Destroy(rain);
            UnityEngine.Object.Destroy(snow);
            UnityEngine.Object.Destroy(material);
        }
    }
}
