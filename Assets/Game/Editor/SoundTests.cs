using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Mathematics;
using UnityEngine;

namespace PlaneCrash.EditorTools
{
    /// <summary>Crashes things with the sound listening, and writes down what it played and how often.</summary>
    public static class SoundTests
    {
        const float Dt = 1f / 60f;
        static StringBuilder log;
        static string path;

        // name_2, name_3 ... are takes of the same recording
        static string Base(string clip)
        {
            int cut = clip.LastIndexOf('_');
            return cut > 0 && int.TryParse(clip.Substring(cut + 1), out _) ? clip.Substring(0, cut) : clip;
        }

        static void Scene(string name, PlaneType type, float x, float z, float height, float speed, float pitch, bool wheels,
            float seconds, Action<Aircraft, Effects, int> during = null, float throttle = 0.4f, bool woods = false, float away = 40f)
        {
            Aircraft.NextType = type;
            var ground = GroundField.Create();
            var a = new Aircraft(ground, new float3(x, GroundField.BaseHeight(x, z) + height, z), speed, pitch, wheels);
            if (woods) a.forest = new Forest();
            var effects = new Effects(a, ground, new Scorch());
            var host = new GameObject("ears");
            var sound = new Sound(host);
            var loudest = new Dictionary<string, float>();
            var flakes = new List<Flake>();
            var input = new PilotInput();
            int booms = 0, grinding = 0;
            float firstGrind = -1f, sinkAtGrind = 0f;
            a.throttle = throttle;
            for (int f = 0; f < (int)(seconds / Dt); f++)
            {
                during?.Invoke(a, effects, f);
                a.Step(Dt, input);
                if (a.grindHard > 0.3f)
                {
                    grinding++;
                    if (firstGrind < 0f) { firstGrind = f * Dt; sinkAtGrind = a.verticalSpeed; }
                }
                effects.Update(Dt, flakes);
                Vector3 ear = (Vector3)a.centre + new Vector3(0f, 10f, -away);
                foreach (var boom in effects.booms)
                {
                    booms++;
                    sound.Blast(boom.at, Vector3.Distance(ear, boom.at), boom.size, boom.at.y - GroundField.BaseHeight(boom.at.x, boom.at.z) < 15f, boom.sound);
                }
                effects.booms.Clear();
                float roar = effects.Roar(ear, out Vector3 flameAt);
                float hiss = effects.Hiss(ear, out Vector3 fuelAt);
                sound.Update(a, roar, flameAt, hiss, fuelAt, ear, 1f, Dt);
                foreach (var source in host.GetComponentsInChildren<AudioSource>())
                {
                    if (source.clip == null || source.volume <= 0f) continue;
                    string clip = Base(source.clip.name);
                    loudest.TryGetValue(clip, out float most);
                    loudest[clip] = math.max(most, source.volume);
                }
            }
            // paused: nothing may go on firing off what was left in the lists
            sound.Gear();
            int before = sound.played.Values.Sum();
            for (int f = 0; f < 180; f++) sound.Update(a, 0f, Vector3.zero, 0f, Vector3.zero, (Vector3)a.centre, 0f, Dt);
            int paused = sound.played.Values.Sum() - before;
            bool silent = host.GetComponentsInChildren<AudioSource>().All(s => s.clip == null || !s.loop || s.volume == 0f);

            log.Append($"{name} (heard from {away:0} m): {seconds:0}s, blasts={booms}, beams broken={a.brokenCount}, while paused: {paused} one-offs, loops silent={silent}\n");
            if (grinding > 0) log.Append($"  paving scrape: {grinding} frames, first at {firstGrind:0.0}s, sinking {-sinkAtGrind:0.0} m/s" + (char)10);
            log.Append("  played: " + string.Join(", ", sound.played.OrderBy(p => p.Key).Select(p => $"{p.Key} x{p.Value}")) + "\n");
            log.Append("  loudest: " + string.Join(", ", loudest.OrderBy(p => p.Key).Select(p => $"{p.Key} {p.Value:0.00}")) + "\n");
            File.WriteAllText(path, log.ToString());
            UnityEngine.Object.DestroyImmediate(host);
            a.Dispose();
            ground.Dispose();
        }

        /// <summary>A fire burns; how much of it is heard from different distances, and from where.</summary>
        static void Distance()
        {
            Aircraft.NextType = PlaneType.Airliner;
            var ground = GroundField.Create();
            var a = new Aircraft(ground, new float3(0f, GroundField.BaseHeight(0f, -1200f) + 600f, -1200f), 130f, 2f, false);
            var effects = new Effects(a, ground, new Scorch());
            var flakes = new List<Flake>();
            var input = new PilotInput();
            effects.SetAlight(0, 1.3f);
            effects.SpillFuel(0);
            for (int f = 0; f < 300; f++)
            {
                a.Step(Dt, input);
                effects.Update(Dt, flakes);
            }
            Vector3 fire = (float3)a.pos[0];
            var line = new StringBuilder("fire and fuel heard from:");
            foreach (float d in new[] { 5f, 20f, 40f, 70f, 100f, 150f, 300f, 800f })
            {
                float roar = effects.Roar(fire + new Vector3(d, 0f, 0f), out Vector3 at);
                float hiss = effects.Hiss(fire + new Vector3(d, 0f, 0f), out _);
                line.Append($"  {d:0} m: fire {roar:0.00} (at {Vector3.Distance(at, fire):0.0} m off), fuel {hiss:0.00};");
            }
            log.Append(line + "\n");
            var blast = new StringBuilder("an explosion (big, size 1.5) heard at:");
            foreach (float d in new[] { 50f, 150f, 400f, 800f, 1500f, 2500f })
                blast.Append($"  {d:0} m: {Mathf.Clamp01(0.35f + 1.5f * 0.4f) * Sound.Fall(d, 50f + 1.5f * 40f, 500f + 1.5f * 900f):0.00};");
            log.Append(blast + "\n");
            File.WriteAllText(path, log.ToString());
            a.Dispose();
            ground.Dispose();
        }

        public static void Run(string file)
        {
            path = file;
            log = new StringBuilder();
            var missing = Sound.Missing();
            log.Append(missing.Count == 0 ? $"all recordings load, {Sound.Takes()} takes in all\n" : "MISSING: " + string.Join(", ", missing) + "\n");

            Distance();
            Scene("dive into the ground", PlaneType.Airliner, 0f, -1200f, 60f, 120f, -45f, false, 14f);
            Scene("the same dive, watched from far off", PlaneType.Airliner, 0f, -1200f, 60f, 120f, -45f, false, 14f, away: 1500f);
            Scene("wheels-down landing", PlaneType.Airliner, 0f, -1250f, 9f, 75f, 3f, true, 14f, throttle: 0f);
            Scene("gentle landing", PlaneType.Airliner, 0f, -1250f, 1.5f, 70f, 3f, true, 10f, throttle: 0f);
            Scene("belly landing on the runway", PlaneType.Airliner, 0f, -1250f, 7f, 80f, 3f, false, 14f, throttle: 0f);
            Scene("belly landing on soil", PlaneType.Airliner, 200f, -800f, 8f, 80f, 2f, false, 14f, throttle: 0f);
            Scene("low through the woods", PlaneType.Airliner, 320f, -900f, 8f, 95f, 0f, false, 12f, woods: true);
            Scene("engine troubles at height", PlaneType.Airliner, 0f, -1200f, 700f, 130f, 2f, false, 14f, (a, e, f) =>
            {
                if (f == 60) a.ThrowBlade(0);
                if (f == 300) a.Surge(1);
                if (f == 600) a.TearEngine(1);
            });
            Scene("hole blown in the cabin", PlaneType.Airliner, 0f, -1200f, 700f, 130f, 2f, false, 10f, (a, e, f) =>
            {
                if (f == 60) e.Hole(a.centre, a.velocity);
            });
            Scene("cabin pulled apart", PlaneType.Airliner, 0f, -1200f, 700f, 130f, 2f, false, 6f, (a, e, f) =>
            {
                if (f != 60) return;
                foreach (var joint in a.frame.joints)
                    if (joint.name.StartsWith("fuselage"))
                    {
                        joint.torn = true;
                        break;
                    }
            });
            Scene("helicopter throws a blade", PlaneType.Helicopter, 0f, -1250f, 30f, 0f, 0f, false, 12f, (a, e, f) =>
            {
                if (f == 120) a.LoseBlade();
            });
        }
    }
}
