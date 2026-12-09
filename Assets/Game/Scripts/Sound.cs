using UnityEngine;

namespace PlaneCrash
{
    /// <summary>Engine drone, rushing air, and crunches, all synthesised so there are no audio files.</summary>
    public class Sound
    {
        const int Rate = 44100;
        readonly AudioSource engines, wind, hits, blasts, flames;
        readonly AudioClip crunch, clunk, blast;
        readonly System.Collections.Generic.List<(float when, float volume, float pitch)> coming = new System.Collections.Generic.List<(float, float, float)>();
        float cooldown;

        public Sound(GameObject host)
        {
            var random = new System.Random(3);
            float Noise() => (float)random.NextDouble() * 2f - 1f;

            // whole numbers of cycles over two seconds, so the loops join without a click
            var drone = new float[Rate * 2];
            float low = 0;
            for (int i = 0; i < drone.Length; i++)
            {
                float t = i / (float)Rate;
                low += (Noise() - low) * 0.06f;
                drone[i] = low * 1.1f + Mathf.Sin(2 * Mathf.PI * 92f * t) * 0.10f + Mathf.Sin(2 * Mathf.PI * 138.5f * t) * 0.06f
                           + Mathf.Sin(2 * Mathf.PI * 611f * t) * 0.018f * (1f + Mathf.Sin(2 * Mathf.PI * 3f * t));
            }

            var air = new float[Rate * 2];
            float a = 0, b = 0;
            for (int i = 0; i < air.Length; i++)
            {
                a += (Noise() - a) * 0.22f;
                b += (a - b) * 0.01f;
                air[i] = (a - b) * 0.9f;
            }

            var smash = new float[(int)(Rate * 1.6f)];
            float deep = 0;
            for (int i = 0; i < smash.Length; i++)
            {
                float t = i / (float)Rate;
                deep += (Noise() - deep) * 0.025f;
                float crackle = random.NextDouble() < 0.004 ? Noise() * 3f : 0f;
                smash[i] = Mathf.Clamp((deep * 4f + Noise() * 0.5f * Mathf.Exp(-t * 9f) + crackle * Mathf.Exp(-t * 2f)) * Mathf.Exp(-t * 2.4f), -1f, 1f);
            }

            var thud = new float[Rate / 2];
            for (int i = 0; i < thud.Length; i++)
            {
                float t = i / (float)Rate;
                thud[i] = (Mathf.Sin(2 * Mathf.PI * 70f * t) * 0.8f + Noise() * 0.15f) * Mathf.Exp(-t * 11f);
            }

            // an explosion: a sharp crack, then a long rolling rumble
            var burst = new float[Rate * 4];
            float rumble = 0, rolling = 0;
            for (int i = 0; i < burst.Length; i++)
            {
                float t = i / (float)Rate;
                rumble += (Noise() - rumble) * 0.012f;
                rolling += (Noise() - rolling) * 0.0015f;
                float crack = Noise() * Mathf.Exp(-t * 22f) * 0.9f;
                float body = rumble * 6f * Mathf.Exp(-t * 1.5f) + rolling * 12f * Mathf.Exp(-t * 0.9f) * Mathf.Clamp01(t * 6f);
                burst[i] = (float)System.Math.Tanh((crack + body + Mathf.Sin(2 * Mathf.PI * 38f * t) * Mathf.Exp(-t * 5f)) * 1.4f);
            }
            var roar = new float[Rate * 3];
            float hiss = 0, pop = 0;
            for (int i = 0; i < roar.Length; i++)
            {
                hiss += (Noise() - hiss) * 0.09f;
                if (random.NextDouble() < 0.0006) pop = 1f;
                pop *= 0.992f;
                roar[i] = hiss * 0.8f + Noise() * pop * 0.55f;
            }

            blast = Clip("blast", burst);
            blasts = Source(host, null, false);
            flames = Source(host, Clip("fire", roar), true);
            engines = Source(host, Clip("engines", drone), true);
            wind = Source(host, Clip("wind", air), true);
            hits = Source(host, null, false);
            crunch = Clip("crunch", smash);
            clunk = Clip("clunk", thud);
        }

        static AudioClip Clip(string name, float[] samples)
        {
            var clip = AudioClip.Create(name, samples.Length, 1, Rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        static AudioSource Source(GameObject host, AudioClip clip, bool loop)
        {
            var s = host.AddComponent<AudioSource>();
            s.clip = clip;
            s.loop = loop;
            s.spatialBlend = 0f;
            s.volume = 0f;
            if (loop) s.Play();
            return s;
        }

        public void Gear() => hits.PlayOneShot(clunk, 0.8f);

        /// <summary>Heard a moment after it is seen, as the sound travels.</summary>
        public void Blast(float distance, float size)
        {
            coming.Add((Time.time + Mathf.Min(distance / 340f, 2.5f), Mathf.Clamp01(size * 180f / (distance + 90f)), Random.Range(0.8f, 1.15f)));
        }

        public void Dispose()
        {
            foreach (var source in new[] { engines, wind, hits, blasts, flames })
                if (source != null) Object.Destroy(source);
        }

        public void Update(Aircraft aircraft, float jolt, float fire, float distance, float timeScale, float dt)
        {
            flames.volume = timeScale > 0 ? fire * 0.8f : 0f;
            for (int i = coming.Count - 1; i >= 0; i--)
            {
                if (Time.time < coming[i].when) continue;
                blasts.pitch = coming[i].pitch * Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(timeScale));
                blasts.volume = 1f;
                blasts.PlayOneShot(blast, coming[i].volume);
                coming.RemoveAt(i);
            }

            float near = Mathf.Clamp01(60f / Mathf.Max(distance, 30f));
            float spool = 0f;
            bool running = false;
            for (int e = 0; e < aircraft.engineRunning.Length; e++)
            {
                if (!aircraft.engineRunning[e]) continue;
                running = true;
                spool += aircraft.spool[e] / aircraft.engineRunning.Length;
            }
            float pitch = Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(timeScale));

            engines.volume = running && timeScale > 0 ? (0.22f + spool * 0.4f) * near : 0f;
            engines.pitch = (0.65f + spool * 0.8f) * pitch;
            wind.volume = timeScale > 0 ? Mathf.Clamp01(aircraft.airspeed / 160f) * 0.35f : 0f;
            wind.pitch = (0.7f + aircraft.airspeed / 300f) * pitch;

            hits.volume = 1f;
            hits.pitch = pitch;
            cooldown -= dt;
            if (jolt > 8f && cooldown <= 0f)
            {
                hits.PlayOneShot(crunch, Mathf.Clamp01(jolt / 60f) * near);
                cooldown = 0.22f;
            }
        }
    }
}
