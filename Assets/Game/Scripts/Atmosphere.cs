using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PlaneCrash
{
    /// <summary>Sun, sky, haze, reflections and the camera's film-like finishing.</summary>
    public class Atmosphere : IDisposable
    {
        /// <summary>Layer for the aircraft and effects, which the reflection camera leaves out.</summary>
        public const int HiddenFromReflections = 2;

        static readonly Color Zenith = new Color(0.075f, 0.20f, 0.52f);
        static readonly Color Horizon = new Color(0.50f, 0.64f, 0.80f);
        static readonly Color SunColour = new Color(1f, 0.84f, 0.62f);

        readonly Light sun;
        readonly Material sky;
        readonly GameObject volumeObject;
        readonly VolumeProfile profile;
        readonly ReflectionProbe probe;
        readonly ColorAdjustments grade;
        readonly Bloom bloom;
        float kick, probeTimer;

        public Atmosphere(Camera eye)
        {
            sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.90f, 0.76f);
            sun.intensity = 2.1f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.88f;
            sun.transform.rotation = Quaternion.Euler(31f, -58f, 0f);

            sky = new Material(Shader.Find("PlaneCrash/Sky"));
            Shader.SetGlobalVector("_SunDirection", -sun.transform.forward);
            Shader.SetGlobalColor("_ZenithColor", Zenith.linear);
            Shader.SetGlobalColor("_HorizonColor", Horizon.linear);
            Shader.SetGlobalColor("_SunColor", SunColour.linear);

            RenderSettings.skybox = sky;
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.50f, 0.64f, 0.88f);
            RenderSettings.ambientEquatorColor = new Color(0.50f, 0.54f, 0.58f);
            RenderSettings.ambientGroundColor = new Color(0.24f, 0.21f, 0.16f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = Horizon;
            RenderSettings.fogDensity = 0.000095f;
            DynamicGI.UpdateEnvironment();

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
            grade.saturation.Override(8f);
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
        }

        /// <summary>The jolt an explosion gives the picture: a blown-out flash.</summary>
        public void Kick(float strength) => kick = Mathf.Max(kick, Mathf.Clamp01(strength));

        public void Update(Vector3 focus, float dt)
        {
            kick = Mathf.MoveTowards(kick, 0f, dt * 1.6f);
            grade.postExposure.value = 0.35f + kick * kick * 0.9f;
            bloom.intensity.value = 0.75f + kick * 1.4f;

            probeTimer -= dt;
            if (probeTimer > 0f) return;
            probeTimer = 0.6f;
            probe.transform.position = new Vector3(focus.x, Mathf.Max(focus.y, GroundField.BaseHeight(focus.x, focus.z) + 6f), focus.z);
            probe.RenderProbe();
        }

        public void Dispose()
        {
            if (sun != null) UnityEngine.Object.Destroy(sun.gameObject);        // stopping Play may get there first
            if (probe != null) UnityEngine.Object.Destroy(probe.gameObject);
            UnityEngine.Object.Destroy(volumeObject);
            UnityEngine.Object.Destroy(profile);
            UnityEngine.Object.Destroy(sky);
        }
    }
}
