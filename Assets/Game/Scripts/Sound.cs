using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace PlaneCrash
{
    /// <summary>
    /// Engines, wind and rotor, and the noise of coming apart. The recordings are in Resources/Sounds;
    /// this listens to what the aircraft and the effects report and plays them to match.
    /// </summary>
    public class Sound
    {
        class Queued
        {
            public float when, volume, pitch;
            public string name;
        }

        readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        /// <summary>How many times each one-off has been played, for the tests.</summary>
        public readonly Dictionary<string, int> played = new Dictionary<string, int>();

        readonly List<AudioSource> sources = new List<AudioSource>();
        readonly AudioSource engines, wind, rotor, flames, scrape, dirt, leak;      // loops
        readonly AudioSource blasts, hits, thuds, snaps, tears, rain;               // one-offs
        // each one-off source keeps the pitch it was last given, dragged down with the rest in slow motion
        readonly Dictionary<AudioSource, float> tuned = new Dictionary<AudioSource, float>();
        float slow = 1f;
        readonly List<Queued> coming = new List<Queued>();
        // its own dice: the shared ones decide things in the crash, and sound must not change what happens
        readonly System.Random dice = new System.Random(3);
        readonly Dictionary<string, float> quiet = new Dictionary<string, float>();  // not again before this time

        // what the aircraft was like a moment ago, to hear what changes
        Aircraft heard;
        int torn, lost, blades;
        bool[] fanGone;
        float[] airborne;
        float clock, knock, knockAgain;

        static readonly string[] Names =
        {
            "explosion_big", "explosion_small", "crash_impact", "fire_loop", "jet_loop", "wind_loop", "heli_rotor_loop",
            "gear_clunk", "metal_scrape_loop", "dirt_slide_loop", "metal_tear", "spar_snap", "debris_rain", "window_break",
            "tree_hit", "tyre_touchdown", "engine_blade_failure", "engine_surge", "rotor_strike", "fuel_leak_loop"
        };

        /// <summary>The recordings that could not be loaded.</summary>
        public static List<string> Missing()
        {
            var missing = new List<string>();
            foreach (string name in Names)
                if (Resources.Load<AudioClip>("Sounds/" + name) == null) missing.Add(name);
            return missing;
        }

        public Sound(GameObject host)
        {
            foreach (string name in Names)
            {
                var clip = Resources.Load<AudioClip>("Sounds/" + name);
                if (clip != null) clips[name] = clip;
                else Debug.LogWarning("Sound missing: Resources/Sounds/" + name);
            }
            engines = Loop(host, "jet_loop");
            wind = Loop(host, "wind_loop");
            rotor = Loop(host, "heli_rotor_loop");
            flames = Loop(host, "fire_loop");
            scrape = Loop(host, "metal_scrape_loop");
            dirt = Loop(host, "dirt_slide_loop");
            leak = Loop(host, "fuel_leak_loop");
            blasts = Source(host);
            hits = Source(host);
            thuds = Source(host);
            snaps = Source(host);
            tears = Source(host);
            rain = Source(host);
        }

        AudioSource Source(GameObject host)
        {
            var s = host.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 0f;
            sources.Add(s);
            return s;
        }

        AudioSource Loop(GameObject host, string name)
        {
            var s = Source(host);
            s.clip = clips.TryGetValue(name, out var clip) ? clip : null;
            s.loop = true;
            s.volume = 0f;
            if (s.clip != null) s.Play();
            return s;
        }

        float Between(float a, float b) => a + (float)dice.NextDouble() * (b - a);

        void Play(AudioSource source, string name, float volume, float tune = 1f)
        {
            if (volume < 0.02f || !clips.TryGetValue(name, out var clip)) return;
            tuned[source] = tune;
            source.pitch = tune * slow;
            played.TryGetValue(name, out int times);
            played[name] = times + 1;
            source.PlayOneShot(clip, Mathf.Clamp01(volume));
        }

        /// <summary>True if this one has not been heard for a while, and if so starts the wait again.</summary>
        bool Ready(string name, float wait)
        {
            if (quiet.TryGetValue(name, out float until) && clock < until) return false;
            quiet[name] = clock + wait;
            return true;
        }

        void Later(string name, float wait, float volume, float pitch = 1f) =>
            coming.Add(new Queued { name = name, when = clock + wait, volume = volume, pitch = pitch });

        public void Gear() => Play(hits, "gear_clunk", 0.8f);

        /// <summary>Heard a moment after it is seen, as the sound travels.</summary>
        /// <param name="own">a recording to use in place of an explosion, or "" for none</param>
        public void Blast(float distance, float size, bool onGround = false, string own = null)
        {
            float travel = Mathf.Min(distance / 340f, 2.5f);
            if (own != null)
            {
                if (own.Length > 0) Later(own, travel, Mathf.Clamp01(60f / Mathf.Max(distance, 30f)), Between(0.9f, 1.1f));
                return;
            }
            float volume = Mathf.Clamp01(size * 180f / (distance + 90f));
            Later(size >= 0.8f ? "explosion_big" : "explosion_small", travel, volume, Between(0.9f, 1.1f));
            if (onGround && size >= 0.4f && Ready("debris_rain", 3.5f)) Later("debris_rain", travel + 0.9f, volume * 0.8f);
        }

        public void Dispose()
        {
            foreach (var source in sources)
                if (source != null) Object.Destroy(source);
            sources.Clear();
        }

        /// <summary>A fresh aircraft: forget the last one and cut off its noise.</summary>
        void Listen(Aircraft aircraft)
        {
            heard = aircraft;
            torn = Torn(aircraft, out _);
            lost = aircraft.losses.Count;
            blades = aircraft.bladesLeft;
            fanGone = new bool[aircraft.engineRunning.Length];
            airborne = new float[aircraft.frame.gear.Count];
            coming.Clear();
            quiet.Clear();
            knock = knockAgain = 0f;
            foreach (var source in sources)
                if (!source.loop) source.Stop();
            scrape.volume = dirt.volume = 0f;
        }

        static int Torn(Aircraft aircraft, out bool cabin)
        {
            int count = 0;
            cabin = false;
            foreach (var joint in aircraft.frame.joints)
            {
                if (!joint.torn || joint.name.Contains("gear") || joint.name.Contains("Gear")) continue;
                count++;
                cabin |= joint.name.StartsWith("fuselage");
            }
            return count;
        }

        /// <param name="fire">how much fire is within earshot, 0 to 1</param>
        /// <param name="spray">the same for fuel pouring out</param>
        public void Update(Aircraft aircraft, float fire, float spray, Vector3 ear, float timeScale, float dt)
        {
            if (aircraft != heard) Listen(aircraft);
            clock += dt;
            bool live = timeScale > 0f;
            float pitch = Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(timeScale));       // slow motion drags everything down
            slow = pitch;
            foreach (var one in tuned) one.Key.pitch = one.Value * slow;
            float near = Mathf.Clamp01(60f / Mathf.Max(Vector3.Distance(ear, aircraft.centre), 30f));

            for (int i = coming.Count - 1; i >= 0; i--)
            {
                Queued next = coming[i];
                if (clock < next.when) continue;
                coming.RemoveAt(i);
                Play(next.name == "debris_rain" ? rain : blasts, next.name, next.volume, next.pitch);
            }

            Loops(aircraft, fire, spray, near, pitch, live, dt);
            if (!live) return;              // paused: what the aircraft last reported is still sitting there
            Breaking(aircraft, ear, near);
            Striking(aircraft, near, dt * timeScale);
            Engines(aircraft, near);
        }

        void Loops(Aircraft aircraft, float fire, float spray, float near, float pitch, bool live, float dt)
        {
            float spool = 0f;
            bool running = false;
            for (int e = 0; e < aircraft.engineRunning.Length; e++)
            {
                if (!aircraft.engineRunning[e]) continue;
                running = true;
                spool += aircraft.spool[e] / aircraft.engineRunning.Length;
            }
            bool heli = aircraft.frame.helicopter;

            engines.volume = live && running && !heli ? (0.22f + spool * 0.4f) * near : 0f;
            engines.pitch = (0.8f + spool * 0.4f) * pitch;
            rotor.volume = live && heli ? Mathf.Clamp01(aircraft.rotorSpeed * 1.2f) * (0.25f + aircraft.bladesLeft * 0.07f + aircraft.throttle * 0.2f) * near : 0f;
            rotor.pitch = Mathf.Lerp(0.55f, 1f, aircraft.rotorSpeed) * pitch;
            wind.volume = live ? Mathf.Clamp01(aircraft.airspeed / 160f) * 0.35f : 0f;
            wind.pitch = (0.85f + Mathf.Clamp01(aircraft.airspeed / 260f) * 0.35f) * pitch;
            flames.volume = live ? fire * 0.8f : 0f;
            flames.pitch = pitch;
            leak.volume = live ? spray * 0.45f : 0f;
            leak.pitch = pitch;

            // structure dragging: comes in at once, dies away over a moment
            float hard = Mathf.Clamp01(aircraft.grindHard / 5f), soft = Mathf.Clamp01(aircraft.grindSoft / 8f);
            Drag(scrape, live ? hard * 0.75f * near : 0f, hard, pitch, live, dt);
            Drag(dirt, live ? soft * 0.9f * near : 0f, soft, pitch, live, dt);
        }

        static void Drag(AudioSource source, float wanted, float level, float pitch, bool live, float dt)
        {
            source.volume = live ? Mathf.MoveTowards(source.volume, wanted, dt * (wanted > source.volume ? 8f : 2.5f)) : 0f;
            source.pitch = (0.85f + level * 0.25f) * pitch;
        }

        void Breaking(Aircraft aircraft, Vector3 ear, float near)
        {
            // whole sections parting
            int now = Torn(aircraft, out _);
            bool engineOff = aircraft.losses.Count > lost;
            if ((now > torn || engineOff) && Ready("metal_tear", 0.25f))
            {
                Play(tears, "metal_tear", near, Between(0.85f, 1.1f));
            }
            torn = now;
            lost = aircraft.losses.Count;

            // single members snapping, and skin peeling away in the wind
            int snapped = aircraft.broken.Length + aircraft.peels.Count * 8;
            if (snapped >= 12 && Ready("spar_snap", 0.7f))
            {
                Play(snaps, "spar_snap", Mathf.Clamp(snapped / 40f, 0.3f, 0.7f) * near, Between(0.85f, 1.1f));
            }
            if (aircraft.bursts.Count > 2 && Ready("debris_rain", 3.5f)) Later("debris_rain", 0.35f, near * 0.7f);

            if (aircraft.treeHits.Count > 0)
            {
                float loudest = 0f;
                foreach (var hit in aircraft.treeHits)
                    loudest = Mathf.Max(loudest, Mathf.Clamp(hit.speed / 50f, 0.2f, 1f) * Mathf.Clamp01(60f / Mathf.Max(Vector3.Distance(ear, (Vector3)hit.at), 30f)));
                if (Ready("tree_hit", 0.2f)) Play(hits, "tree_hit", loudest);
            }
        }

        void Striking(Aircraft aircraft, float near, float dt)
        {
            // the hardest anything but the wheels has just met the ground
            float hardest = 0f;
            for (int i = 0; i < aircraft.slam.Length; i++)
            {
                float slam = aircraft.slam[i];
                if (slam <= hardest || aircraft.frame.part[i] == Part.Gear) continue;
                float off = math.distance((float3)aircraft.pos[i], aircraft.centre);
                hardest = Mathf.Max(hardest, slam * Mathf.Clamp01(45f / (off + 1f)));
            }
            // not over and over through a long slide: again soon only if clearly harder than the last
            if (hardest > 9f && (clock >= knockAgain || hardest > knock * 1.6f + 4f))
            {
                knock = hardest;
                knockAgain = clock + 0.8f;
                Play(thuds, "crash_impact", Mathf.Clamp01(hardest / 35f) * near, Between(0.85f, 1.12f));
            }

            // tyres: a leg that has been off the ground and now touches
            for (int l = 0; l < airborne.Length; l++)
            {
                float down = 0f;
                bool touching = false;
                foreach (int w in aircraft.frame.gear[l].wheels)
                {
                    touching |= aircraft.slam[w] > 0f;
                    down = Mathf.Max(down, aircraft.slam[w]);
                }
                if (!touching)
                {
                    airborne[l] += dt;
                    continue;
                }
                if (airborne[l] > 0.6f && aircraft.airspeed > 25f && aircraft.gearUp < 0.1f && aircraft.brokenCount < 200 && Ready("tyre_touchdown", 0.12f))
                    Play(hits, "tyre_touchdown", Mathf.Clamp(0.4f + down / 5f, 0.4f, 1f) * near);
                airborne[l] = 0f;
            }
        }

        void Engines(Aircraft aircraft, float near)
        {
            for (int e = 0; e < fanGone.Length; e++)
            {
                if (aircraft.FanGone(e) && !fanGone[e])
                {
                    fanGone[e] = true;
                    Play(hits, "engine_blade_failure", near);
                }
            }
            if (aircraft.bladesLeft < blades && Ready("rotor_strike", 0.35f)) Play(hits, "rotor_strike", near);
            blades = aircraft.bladesLeft;
        }
    }
}
