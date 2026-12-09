using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace PlaneCrash
{
    /// <summary>
    /// Engines, wind and rotor, and the noise of coming apart. The recordings are in Resources/Sounds; this listens to
    /// what the aircraft and the effects report and plays them to match. Everything but the wind of your own flight
    /// sits in the world: it comes from where it happens, is panned that way, and dies away with distance, so a fire
    /// is heard only when you are near it. A recording may have takes (name, name_2, name_3 ...) and one is picked.
    /// </summary>
    public class Sound
    {
        class Queued
        {
            public float when, volume, pitch;
            public string name;
            public Vector3 at;
        }

        readonly Dictionary<string, List<AudioClip>> clips = new Dictionary<string, List<AudioClip>>();
        readonly Dictionary<string, int> lastTake = new Dictionary<string, int>();
        /// <summary>How many times each one-off has been played, for the tests.</summary>
        public readonly Dictionary<string, int> played = new Dictionary<string, int>();

        readonly List<AudioSource> sources = new List<AudioSource>();
        readonly List<GameObject> emitters = new List<GameObject>();
        readonly AudioSource engines, wind, rotor, flames, blaze, scrape, dirt, leak, rain, bell;    // loops
        readonly AudioSource[] voices = new AudioSource[14];                              // one-offs take these in turn
        int nextVoice;
        // each voice keeps the pitch it was last given, dragged down with the rest in slow motion
        readonly Dictionary<AudioSource, float> tuned = new Dictionary<AudioSource, float>();
        float slow = 1f;
        readonly List<Queued> coming = new List<Queued>();
        // its own dice: the shared ones decide things in the crash, and sound must not change what happens
        readonly System.Random dice = new System.Random(3);
        readonly Dictionary<string, float> quiet = new Dictionary<string, float>();  // not again before this time

        Vector3 ear;                                                // where the listener was last heard from

        // what the aircraft was like a moment ago, to hear what changes
        Aircraft heard;
        int torn, lost, blades;
        bool lostEngine;
        bool[] fanGone, wasRunning;
        float[] airborne;
        float clock, knock, knockAgain;
        float engineLevel, enginePitch = 0.8f, rotorLevel;

        static readonly string[] Names =
        {
            "explosion_big", "explosion_small", "crash_impact", "fire_loop", "fire_big_loop", "jet_loop", "wind_loop", "heli_rotor_loop",
            "gear_clunk", "metal_scrape_loop", "dirt_slide_loop", "metal_tear", "spar_snap", "debris_rain", "window_break",
            "tree_hit", "tyre_touchdown", "engine_blade_failure", "engine_surge", "rotor_strike", "fuel_leak_loop", "rain_loop", "alarm_bell_loop", "gpws_pull_up", "gpws_terrain", "gpws_sink_rate", "gpws_too_low_gear", "gpws_too_low_terrain", "gpws_dont_sink", "gpws_bank", "gpws_stall", "gpws_fire"
        };

        /// <summary>The recordings that could not be loaded.</summary>
        public static List<string> Missing()
        {
            var missing = new List<string>();
            foreach (string name in Names)
                if (Resources.Load<AudioClip>("Sounds/" + name) == null) missing.Add(name);
            return missing;
        }

        /// <summary>The number of recordings, takes included, that load.</summary>
        public static int Takes()
        {
            int count = 0;
            foreach (string name in Names)
                for (int take = 1; take < 12; take++)
                {
                    if (Resources.Load<AudioClip>("Sounds/" + (take == 1 ? name : name + "_" + take)) == null) break;
                    count++;
                }
            return count;
        }

        /// <summary>
        /// How much of a sound survives the distance: all of it inside <paramref name="near"/>, thinning the way real sound
        /// does beyond that, and none at all from <paramref name="far"/> on.
        /// </summary>
        public static float Fall(float distance, float near, float far)
        {
            if (distance <= near) return 1f;
            if (distance >= far) return 0f;
            float t = Mathf.Clamp01((distance - far * 0.55f) / (far * 0.45f));
            return near / distance * (1f - t * t * (3f - 2f * t));
        }

        float Heard(Vector3 at, float near, float far) => Fall(Vector3.Distance(ear, at), near, far);

        public Sound(GameObject host)
        {
            foreach (string name in Names)
            {
                var takes = new List<AudioClip>();
                for (int take = 1; take < 12; take++)
                {
                    var clip = Resources.Load<AudioClip>("Sounds/" + (take == 1 ? name : name + "_" + take));
                    if (clip == null) break;
                    takes.Add(clip);
                }
                if (takes.Count > 0) clips[name] = takes;
                else Debug.LogWarning("Sound missing: Resources/Sounds/" + name);
            }
            engines = Loop(host, "jet_loop");
            wind = Loop(host, "wind_loop", false);
            rotor = Loop(host, "heli_rotor_loop");
            flames = Loop(host, "fire_loop");
            blaze = Loop(host, "fire_big_loop");
            scrape = Loop(host, "metal_scrape_loop");
            dirt = Loop(host, "dirt_slide_loop");
            leak = Loop(host, "fuel_leak_loop");
            rain = Loop(host, "rain_loop", false);
            bell = Loop(host, "alarm_bell_loop", false);
            for (int i = 0; i < voices.Length; i++) voices[i] = Emitter(host, "one-off " + i, false, true);
        }

        /// <summary>A speaker that can be moved about: placed in the world, or flat in the player's ears.</summary>
        AudioSource Emitter(GameObject host, string label, bool loop, bool placed)
        {
            var spot = new GameObject("sound " + label);
            spot.transform.SetParent(host.transform, false);
            emitters.Add(spot);
            var s = spot.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.loop = loop;
            s.dopplerLevel = 0f;
            if (placed)
            {
                // panned from where it is, but how loud is decided in here (Fall), not by the engine's own rolloff
                s.spatialBlend = 1f;
                s.spread = 40f;
                s.minDistance = 1f;
                s.maxDistance = 20000f;
                s.rolloffMode = AudioRolloffMode.Custom;
                s.SetCustomCurve(AudioSourceCurveType.CustomRolloff, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 1f)));
            }
            else s.spatialBlend = 0f;
            sources.Add(s);
            return s;
        }

        AudioSource Loop(GameObject host, string name, bool placed = true)
        {
            var s = Emitter(host, name, true, placed);
            s.clip = clips.TryGetValue(name, out var takes) ? takes[0] : null;
            s.volume = 0f;
            if (s.clip != null) s.Play();
            return s;
        }

        float Between(float a, float b) => a + (float)dice.NextDouble() * (b - a);

        AudioSource Voice()
        {
            for (int i = 0; i < voices.Length; i++)
            {
                var voice = voices[(nextVoice + i) % voices.Length];
                if (voice.isPlaying) continue;
                nextVoice = (nextVoice + i + 1) % voices.Length;
                return voice;
            }
            var oldest = voices[nextVoice];
            nextVoice = (nextVoice + 1) % voices.Length;
            return oldest;
        }

        /// <summary>One of the takes of a recording, never the same one twice running.</summary>
        AudioClip Take(string name)
        {
            var takes = clips[name];
            int pick = dice.Next(takes.Count);
            if (takes.Count > 1 && lastTake.TryGetValue(name, out int last) && pick == last) pick = (pick + 1 + dice.Next(takes.Count - 1)) % takes.Count;
            lastTake[name] = pick;
            return takes[pick];
        }

        void Play(string name, float volume, Vector3 at, float tune = 1f)
        {
            if (volume < 0.02f || !clips.ContainsKey(name)) return;
            var voice = Voice();
            voice.transform.position = at;
            voice.clip = Take(name);
            voice.volume = Mathf.Clamp01(volume);
            tuned[voice] = tune;
            voice.pitch = tune * slow;
            voice.Play();
            played.TryGetValue(name, out int times);
            played[name] = times + 1;
        }

        /// <summary>True if this one has not been heard for a while, and if so starts the wait again.</summary>
        bool Ready(string name, float wait)
        {
            if (quiet.TryGetValue(name, out float until) && clock < until) return false;
            quiet[name] = clock + wait;
            return true;
        }

        void Later(string name, float wait, float volume, Vector3 at, float pitch = 1f) =>
            coming.Add(new Queued { name = name, when = clock + wait, volume = volume, pitch = pitch, at = at });

        /// <summary>Rain on the ground and over the roof, 0 to 1. Everything else stays as it is.</summary>
        public void Weather(float rainAmount, float dt)
        {
            if (rain == null) return;
            rain.volume = Mathf.MoveTowards(rain.volume, Mathf.Clamp01(rainAmount) * 0.55f, dt * 0.4f);
            rain.pitch = 0.95f + rainAmount * 0.1f;
        }

        /// <summary>A rumble of thunder from somewhere over there.</summary>
        public void Thunder(Vector3 listener)
        {
            if (!clips.ContainsKey("explosion_big")) return;
            Vector3 away = Quaternion.Euler(0f, Between(0f, 360f), 0f) * Vector3.forward * 400f;
            Play("explosion_big", Between(0.22f, 0.4f), listener + away, Between(0.42f, 0.6f));
        }

        float callGap, callHold;
        string lastCall;

        /// <summary>The cockpit warnings: the ground-proximity voice and the fire bell. All of it is in your ears, not out in the world.</summary>
        void Cockpit(Aircraft a, float fire, bool live, float dt)
        {
            callGap -= dt;
            bool crashed = a.altitude < 0.5f && a.airspeed < 20f;
            bool flying = live && a.airspeed > 45f && !a.frame.helicopter && !crashed;
            float alt = a.altitude, sink = -a.verticalSpeed;
            string call = null;
            if (flying && !(Torn(a) > 3))
            {
                if (alt < 300f && sink > 14f + alt * 0.12f && alt > 12f) call = sink > 25f ? "gpws_pull_up" : "gpws_sink_rate";
                else if (alt < 120f && alt > 12f && sink > 5f) call = "gpws_terrain";
                else if (alt < 90f && alt > 12f && !a.gearDown && a.airspeed < 100f) call = "gpws_too_low_gear";
                else if (alt < 150f && alt > 12f && sink > 2f && a.airspeed < 130f && a.gearDown) call = "gpws_dont_sink";
            }
            if (call != null && callGap <= 0f && clips.ContainsKey(call))
            {
                Play(call, 0.9f, ear, 1f);
                callGap = call == "gpws_pull_up" ? 1.1f : 2.2f;
                lastCall = call;
            }
            // the fire bell rings while anything within earshot of the cockpit is burning, until the fire is out
            bell.volume = Mathf.MoveTowards(bell.volume, live && fire > 0.08f && !crashed ? 0.5f : 0f, dt * 2f);
        }

        public void Gear()
        {
            Vector3 at = heard != null ? (Vector3)(float3)heard.centre : ear;
            Play("gear_clunk", 0.8f * Heard(at, 40f, 300f), at);
        }

        /// <summary>Heard a moment after it is seen, as the sound travels.</summary>
        /// <param name="at">where it went off</param>
        /// <param name="distance">how far that is from the listener</param>
        /// <param name="own">a recording to use in place of an explosion, or "" for none</param>
        public void Blast(Vector3 at, float distance, float size, bool onGround = false, string own = null)
        {
            float travel = Mathf.Min(distance / 340f, 2.5f);
            if (own != null)
            {
                if (own.Length > 0 && Ready("boom " + own, 1.5f)) Later(own, travel, Fall(distance, 50f, 500f), at, Between(0.9f, 1.1f));
                return;
            }
            // a bigger blast is louder and carries further
            float volume = Mathf.Clamp01(0.35f + size * 0.4f) * Fall(distance, 50f + size * 40f, 500f + size * 900f);
            Later(size >= 0.8f ? "explosion_big" : "explosion_small", travel, volume, at, Between(0.9f, 1.1f));
            if (onGround && size >= 0.4f && Ready("debris_rain", 3.5f)) Later("debris_rain", travel + 0.9f, volume * 0.8f, at);
        }

        public void Dispose()
        {
            foreach (var spot in emitters)
                if (spot != null) Object.Destroy(spot);
            emitters.Clear();
            sources.Clear();
        }

        /// <summary>A fresh aircraft: forget the last one and cut off its noise.</summary>
        void Listen(Aircraft aircraft)
        {
            heard = aircraft;
            torn = Torn(aircraft);
            lost = aircraft.losses.Count;
            blades = aircraft.bladesLeft;
            fanGone = new bool[aircraft.engineRunning.Length];
            wasRunning = (bool[])aircraft.engineRunning.Clone();
            airborne = new float[aircraft.frame.gear.Count];
            coming.Clear();
            quiet.Clear();
            knock = knockAgain = 0f;
            engineLevel = rotorLevel = 0f;
            enginePitch = 0.8f;
            foreach (var voice in voices) voice.Stop();
            scrape.volume = dirt.volume = 0f;
        }

        static int Torn(Aircraft aircraft)
        {
            int count = 0;
            foreach (var joint in aircraft.frame.joints)
            {
                if (!joint.torn || joint.name.Contains("gear") || joint.name.Contains("Gear")) continue;
                count++;
            }
            return count;
        }

        /// <param name="fire">how much fire is within earshot, 0 to 1, and <paramref name="fireAt"/> where it is</param>
        /// <param name="spray">the same for fuel pouring out</param>
        public void Update(Aircraft aircraft, float fire, Vector3 fireAt, float spray, Vector3 sprayAt, Vector3 listener, float timeScale, float dt)
        {
            ear = listener;
            if (aircraft != heard) Listen(aircraft);
            Cockpit(aircraft, fire, timeScale > 0f, dt);
            clock += dt;
            bool live = timeScale > 0f;
            float pitch = Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(timeScale));       // slow motion drags everything down
            slow = pitch;
            foreach (var one in tuned) one.Key.pitch = one.Value * slow;
            Vector3 centre = (float3)aircraft.centre;

            for (int i = coming.Count - 1; i >= 0 && live; i--)
            {
                Queued next = coming[i];
                if (clock < next.when) continue;
                coming.RemoveAt(i);
                Play(next.name, next.volume, next.at, next.pitch);
            }

            Loops(aircraft, centre, fire, fireAt, spray, sprayAt, pitch, live, dt);
            if (!live) return;              // paused: what the aircraft last reported is still sitting there
            float body = Heard(centre, 45f, 450f);
            Breaking(aircraft, centre, body);
            Striking(aircraft, dt * timeScale);
            Engines(aircraft, centre);
        }

        void Loops(Aircraft aircraft, Vector3 centre, float fire, Vector3 fireAt, float spray, Vector3 sprayAt, float pitch, bool live, float dt)
        {
            // the engines still going, and how hard they are working. Losing one makes the rest no quieter or lower.
            float spool = 0f;
            int going = 0;
            for (int e = 0; e < aircraft.engineRunning.Length; e++)
            {
                if (!aircraft.engineRunning[e]) continue;
                going++;
                spool += aircraft.spool[e];
            }
            bool running = going > 0;
            if (running) spool /= going;
            bool heli = aircraft.frame.helicopter;
            float share = aircraft.engineRunning.Length > 0 ? 0.6f + 0.4f * going / aircraft.engineRunning.Length : 1f;

            // everything eases in and out, and a dying engine winds down instead of being cut
            float wantEngine = live && running && !heli ? (0.22f + spool * 0.4f) * share : 0f;
            engineLevel = Ease(engineLevel, wantEngine, dt, 1.5f, 0.45f);
            enginePitch = Mathf.MoveTowards(enginePitch, running ? 0.8f + spool * 0.4f : 0.45f, dt * 0.6f);
            engines.transform.position = centre;
            engines.volume = engineLevel * Heard(centre, 50f, 700f);
            engines.pitch = enginePitch * pitch;
            rotor.transform.position = centre;
            float wantRotor = live && heli ? Mathf.Clamp01(aircraft.rotorSpeed * 1.2f) * (0.25f + aircraft.bladesLeft * 0.07f + aircraft.throttle * 0.2f) : 0f;
            rotorLevel = Ease(rotorLevel, wantRotor, dt, 2f, 0.7f);
            rotor.volume = rotorLevel * Heard(centre, 35f, 500f);
            rotor.pitch = Mathf.Lerp(0.55f, 1f, aircraft.rotorSpeed) * pitch;
            wind.volume = Ease(wind.volume, live ? Mathf.Clamp01(aircraft.airspeed / 160f) * 0.35f : 0f, dt, 2f, 1f);       // the wind of your own flight: in your ears
            wind.pitch = (0.85f + Mathf.Clamp01(aircraft.airspeed / 260f) * 0.35f) * pitch;
            // a small fire crackles; a big one adds the roar. Both sit where the flames are
            flames.transform.position = blaze.transform.position = fireAt;
            flames.volume = Ease(flames.volume, live ? fire * 0.8f : 0f, dt, 3f, 1.2f);
            flames.pitch = pitch;
            blaze.volume = Ease(blaze.volume, live ? Mathf.Clamp01((fire - 0.35f) * 1.4f) * 0.85f : 0f, dt, 3f, 1.2f);
            blaze.pitch = pitch;
            leak.transform.position = sprayAt;
            leak.volume = Ease(leak.volume, live ? spray * 0.45f : 0f, dt, 3f, 1.2f);
            leak.pitch = pitch;

            // structure dragging: comes in at once, dies away over a moment
            float hard = Mathf.Clamp01(aircraft.grindHard / 5f), soft = Mathf.Clamp01(aircraft.grindSoft / 8f);
            float body = Heard(centre, 45f, 350f);
            scrape.transform.position = dirt.transform.position = centre;
            Drag(scrape, live ? hard * 0.75f * body : 0f, hard, pitch, live, dt);
            Drag(dirt, live ? soft * 0.9f * body : 0f, soft, pitch, live, dt);
        }

        static float Ease(float now, float want, float dt, float up, float down) =>
            Mathf.MoveTowards(now, want, dt * (want > now ? up : down));

        static void Drag(AudioSource source, float wanted, float level, float pitch, bool live, float dt)
        {
            source.volume = live ? Mathf.MoveTowards(source.volume, wanted, dt * (wanted > source.volume ? 8f : 2.5f)) : 0f;
            source.pitch = (0.85f + level * 0.25f) * pitch;
        }

        void Breaking(Aircraft aircraft, Vector3 centre, float body)
        {
            // whole sections parting
            int now = Torn(aircraft);
            lostEngine = aircraft.losses.Count > lost;
            if ((now > torn || lostEngine) && Ready("metal_tear", 0.25f))
                Play("metal_tear", body, centre, Between(0.85f, 1.1f));
            torn = now;
            lost = aircraft.losses.Count;

            // single members snapping, and skin peeling away in the wind
            int snapped = aircraft.broken.Length + aircraft.peels.Count * 8;
            if (snapped >= 12 && Ready("spar_snap", 0.7f))
                Play("spar_snap", Mathf.Clamp(snapped / 40f, 0.3f, 0.7f) * Heard(centre, 45f, 300f), centre, Between(0.85f, 1.1f));
            if (aircraft.bursts.Count > 2 && Ready("debris_rain", 3.5f)) Later("debris_rain", 0.35f, body * 0.7f, centre);

            if (aircraft.treeHits.Count > 0)
            {
                float loudest = 0f;
                Vector3 where = centre;
                foreach (var hit in aircraft.treeHits)
                {
                    Vector3 at = (Vector3)hit.at;
                    float one = Mathf.Clamp(hit.speed / 50f, 0.2f, 1f) * Heard(at, 40f, 400f);
                    if (one <= loudest) continue;
                    loudest = one;
                    where = at;
                }
                if (Ready("tree_hit", 0.2f)) Play("tree_hit", loudest, where, Between(0.9f, 1.1f));
            }
        }

        void Striking(Aircraft aircraft, float dt)
        {
            // the hardest anything but the wheels has just met the ground
            float hardest = 0f;
            int where = -1;
            for (int i = 0; i < aircraft.slam.Length; i++)
            {
                float slam = aircraft.slam[i];
                if (slam <= hardest || aircraft.frame.part[i] == Part.Gear) continue;
                float off = math.distance((float3)aircraft.pos[i], aircraft.centre);
                float felt = slam * Mathf.Clamp01(45f / (off + 1f));
                if (felt <= hardest) continue;
                hardest = felt;
                where = i;
            }
            // not over and over through a long slide: again soon only if clearly harder than the last
            if (where >= 0 && hardest > 9f && (clock >= knockAgain || hardest > knock * 1.6f + 4f))
            {
                knock = hardest;
                knockAgain = clock + 0.8f;
                Vector3 at = (float3)aircraft.pos[where];
                Play("crash_impact", Mathf.Clamp01(hardest / 35f) * Heard(at, 40f, 500f), at, Between(0.85f, 1.12f));
            }

            // tyres: a leg that has been off the ground and now touches
            for (int l = 0; l < airborne.Length; l++)
            {
                float down = 0f;
                int wheel = -1;
                foreach (int w in aircraft.frame.gear[l].wheels)
                {
                    if (aircraft.slam[w] <= 0f) continue;
                    if (aircraft.slam[w] > down || wheel < 0) wheel = w;
                    down = Mathf.Max(down, aircraft.slam[w]);
                }
                if (wheel < 0)
                {
                    airborne[l] += dt;
                    continue;
                }
                if (airborne[l] > 0.6f && aircraft.airspeed > 25f && aircraft.gearUp < 0.1f && aircraft.brokenCount < 200 && Ready("tyre_touchdown", 0.12f))
                {
                    Vector3 at = (float3)aircraft.pos[wheel];
                    Play("tyre_touchdown", Mathf.Clamp(0.4f + down / 5f, 0.4f, 1f) * Heard(at, 35f, 350f), at, Between(0.92f, 1.08f));
                }
                airborne[l] = 0f;
            }
        }

        void Engines(Aircraft aircraft, Vector3 centre)
        {
            float near = Heard(centre, 40f, 450f);
            for (int e = 0; e < fanGone.Length; e++)
            {
                if (aircraft.FanGone(e) && !fanGone[e])
                {
                    fanGone[e] = true;
                    Play("engine_blade_failure", near, centre);
                }
                wasRunning[e] = aircraft.engineRunning[e];
            }
            if (aircraft.bladesLeft < blades && Ready("rotor_strike", 0.35f)) Play("rotor_strike", near, centre);
            blades = aircraft.bladesLeft;
        }
    }
}
