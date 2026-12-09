using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEditor;
using UnityEngine.Rendering;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace PlaneCrash.EditorTools
{
    /// <summary>
    /// Stages the same few crashes with the same camera every time and photographs them, so a change to the
    /// effects can be compared before and after. Needs Play mode. Writes log.txt, ending in DONE.
    /// </summary>
    public static class VfxShots
    {
        class Scene
        {
            public string name;
            public float3 at, velocity;
            public float noseDown;
            public float[] times;
            public Vector3 eye;          // camera offset from the aircraft
            public bool engineFire;
            public float from, to;       // when to time frames, for Measure
            public Vector3 look;         // where the camera aims, from the aircraft
            public bool onGround;        // at.y is height above the ground there
            public bool atTail;          // aim at the tail section, wherever it has ended up
        }

        static readonly Scene[] Scenes =
        {
            new Scene { name = "fire",  at = new float3(900, 500, -700), velocity = new float3(0, 0, 120), times = new[] { 3f, 7f }, eye = new Vector3(34, 6, -22), engineFire = true, from = 4f, to = 7f },
            new Scene { name = "slide", at = new float3(-120, 8, -700),  velocity = new float3(0, -9, 95), times = new[] { 1.2f, 3f, 8f }, eye = new Vector3(41, 11, 24), from = 1f, to = 4f },
            new Scene { name = "dive",  at = new float3(-120, 60, -700), velocity = new float3(0, -95, 95), noseDown = 42, times = new[] { 1.3f, 1.8f, 2.5f, 9f }, eye = new Vector3(64, 17, 38), from = 1f, to = 3.5f },
            new Scene { name = "apron", at = new float3(100, 25, -300),  velocity = new float3(0, -22, 80), times = new[] { 7f }, eye = new Vector3(30, 22, 30), from = 4f, to = 8f },
            new Scene { name = "trees", at = new float3(320, 12, -330), velocity = new float3(0, -5, 80), times = new[] { 1.5f, 6f }, eye = new Vector3(38, 16, -30), from = 0.5f, to = 3.5f },
            new Scene { name = "trail", at = new float3(900, 500, -700), velocity = new float3(0, 0, 120), times = new[] { 6f }, eye = new Vector3(190, 12, -120), look = new Vector3(0, 0, -120), engineFire = true, from = 4f, to = 6f },
            new Scene { name = "cruise", at = new float3(900, 500, -700), velocity = new float3(0, 0, 120), times = new[] { 3f }, eye = new Vector3(34, 6, -22), from = 1f, to = 3f },
            // parked, to look at the ground itself: mown airfield grass, open meadow, then woodland
            new Scene { name = "lawn",   at = new float3(-110, 4.5f, -700), onGround = true, times = new[] { 3f }, eye = new Vector3(15, -1.8f, -17), look = new Vector3(0, -1, 0), from = 1f, to = 3f },
            new Scene { name = "meadow", at = new float3(-232, 4.5f, 240),  onGround = true, times = new[] { 3f }, eye = new Vector3(15, -1.2f, -17), look = new Vector3(0, -1, 0), from = 1f, to = 3f },
            new Scene { name = "field",  at = new float3(-420, 6f, -600),   onGround = true, times = new[] { 3f }, eye = new Vector3(24, 3f, -20), from = 1f, to = 3f },
            // a belly landing that stays in one piece: the trail it leaves, seen from ahead looking back
            new Scene { name = "belly", at = new float3(-120, 6, -950), velocity = new float3(0, -4, 78), times = new[] { 2.5f, 6f, 20f, 40f }, eye = new Vector3(17, 24, 38), look = new Vector3(0, -3, -22), from = 1f, to = 5f },
            // the same landing, looking back down the gouge from just above it
            new Scene { name = "gouge", at = new float3(-120, 6, -950), velocity = new float3(0, -4, 78), times = new[] { 25f }, eye = new Vector3(8, 7, -30), look = new Vector3(0, -3, -52), from = 1f, to = 5f },
            // and close alongside once it has stopped, to see the state of the paint
            new Scene { name = "muddy", at = new float3(-120, 6, -950), velocity = new float3(0, -4, 78), times = new[] { 25f }, eye = new Vector3(-17, 3, -19), look = new Vector3(0, -1, -6), from = 1f, to = 5f },
            // where the tail section ends up after a rough arrival and after a dive
            new Scene { name = "tailrough", at = new float3(-120, 14, -800), velocity = new float3(0, -13, 90), noseDown = 8, times = new[] { 10f }, eye = new Vector3(24, 10, -16), atTail = true, from = 1f, to = 4f },
            new Scene { name = "taildive",  at = new float3(-120, 60, -700), velocity = new float3(0, -95, 95), noseDown = 42, times = new[] { 11f }, eye = new Vector3(24, 13, -16), atTail = true, from = 1f, to = 4f },
        };

        public static int Seed = 7;
        static Game game;
        static string folder;
        static string[] wanted;
        static int scene, shot, wait, stage;
        static float start;
        static readonly StringBuilder log = new StringBuilder();

        static object Field(object of, string name)
            => of.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance).GetValue(of);

        static bool timing;
        static float scaleWas;
        static int vsyncWas, frameSeen;
        static readonly string[] Timed = { "Main Thread", "GPU Frame Time", "PC.Effects", "PC.Hull", "PC.Shrapnel", "PC.EffectsDraw", "PC.Trees", "PC.Brush", "PC.Grass" };
        static ProfilerRecorder[] recorders;
        static List<double>[] samples;

        /// <summary>
        /// Times the same scenes as Run in ordinary game frames, with the render scale raised so the GPU
        /// draws about as many pixels as at 1920x1080. Writes average and worst-5% milliseconds.
        /// </summary>
        public static string Measure(string into, params string[] only)
        {
            if (!EditorApplication.isPlaying) return "not playing";
            var pipeline = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            var size = Handles.GetMainGameViewSize();
            scaleWas = pipeline.renderScale;
            vsyncWas = QualitySettings.vSyncCount;
            pipeline.renderScale = Mathf.Clamp(Mathf.Sqrt(1920f * 1080f / (size.x * size.y)), 1f, 2f);
            QualitySettings.vSyncCount = 0;
            recorders = new ProfilerRecorder[Timed.Length];
            samples = new List<double>[Timed.Length];
            for (int i = 0; i < Timed.Length; i++)
            {
                var kind = i == 0 ? ProfilerCategory.Internal : i == 1 ? ProfilerCategory.Render : ProfilerCategory.Scripts;
                recorders[i] = ProfilerRecorder.StartNew(kind, Timed[i], 1, ProfilerRecorderOptions.Default | ProfilerRecorderOptions.SumAllSamplesInFrame);
                samples[i] = new List<double>();
            }
            Run(into, only);
            timing = true;
            Note("view " + size.x + "x" + size.y + " render scale " + pipeline.renderScale.ToString("0.00"));
            return "timing";
        }

        static void Sample()
        {
            if (Time.frameCount == frameSeen) return;
            frameSeen = Time.frameCount;
            for (int i = 0; i < Timed.Length; i++) samples[i].Add(recorders[i].LastValue / 1e6);
        }

        static void Summarise(Scene s)
        {
            var effects = (Effects)Field(game, "effects");
            var volumes = (Volumes)Field(effects, "volumes");
            var line = new StringBuilder(s.name + ": " + samples[0].Count + " frames");
            for (int i = 0; i < Timed.Length; i++)
            {
                var list = samples[i];
                if (list.Count == 0) continue;
                list.Sort();
                double sum = 0;
                foreach (double v in list) sum += v;
                line.Append(" | ").Append(Timed[i]).Append(' ').Append((sum / list.Count).ToString("0.00"))
                    .Append('/').Append(list[(int)((list.Count - 1) * 0.95f)].ToString("0.00"));
                list.Clear();
            }
            line.Append(" | volumes ").Append(volumes.shown).Append(" of ").Append(volumes.asked);
            Note(line.ToString());
        }

        public static string Run(string into, params string[] only)
        {
            if (!EditorApplication.isPlaying) return "not playing";
            timing = false;
            game = Object.FindFirstObjectByType<Game>();
            game.SkipLobby();
            folder = into;
            wanted = only;
            Directory.CreateDirectory(folder);
            log.Clear();
            File.WriteAllText(folder + "/log.txt", "start\n");
            scene = -1;
            stage = 0;
            wait = 0;
            EditorApplication.update += Pump;
            return "queued";
        }

        static void Note(string line)
        {
            log.AppendLine(line);
            File.WriteAllText(folder + "/log.txt", log.ToString());
        }

        static void Finish()
        {
            var cam = GameObject.Find("ShotCam");
            if (cam != null) Object.DestroyImmediate(cam);
            EditorApplication.update -= Pump;
            if (timing)
            {
                ((UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline).renderScale = scaleWas;
                QualitySettings.vSyncCount = vsyncWas;
                foreach (var r in recorders) r.Dispose();
                timing = false;
            }
            Note("DONE");
        }

        static void Pump()
        {
            if (!EditorApplication.isPlaying) { EditorApplication.update -= Pump; return; }
            if (!timing) EditorApplication.QueuePlayerLoopUpdate();
            try
            {
                if (wait > 0) { wait--; return; }
                if (stage == 0)
                {
                    do scene++;
                    while (scene < Scenes.Length && wanted.Length > 0 && System.Array.IndexOf(wanted, Scenes[scene].name) < 0);
                    if (scene >= Scenes.Length) { Finish(); return; }
                    shot = 0;
                    UnityEngine.Random.InitState(Seed);
                    game.RepairGround();
                    game.Restart();
                    stage = 1;
                    wait = 5;
                }
                else if (stage == 1)
                {
                    Place(Scenes[scene]);
                    start = Time.time;
                    stage = 2;
                }
                else if (timing)
                {
                    Scene s = Scenes[scene];
                    if (Time.time - start >= s.to)
                    {
                        Summarise(s);
                        stage = 0;
                    }
                    else if (Time.time - start >= s.from) Sample();
                }
                else if (Time.time - start >= Scenes[scene].times[shot])
                {
                    Shoot(Scenes[scene]);
                    shot++;
                    wait = 4;
                    if (shot >= Scenes[scene].times.Length) stage = 0;
                }
            }
            catch (System.Exception ex)
            {
                Note("ERROR " + ex);
                Finish();
            }
        }

        static void Place(Scene s)
        {
            Aircraft a = game.Aircraft;
            float3 mid = a.centre;
            quaternion turn = quaternion.RotateX(math.radians(s.noseDown));
            float3 at = s.at;
            if (s.onGround) at.y += GroundField.BaseHeight(at.x, at.z);
            for (int i = 0; i < a.pos.Length; i++)
            {
                double3 p = (double3)at +(double3)math.mul(turn, (float3)(a.pos[i] - (double3)mid));
                a.pos[i] = p;
                a.prev[i] = p;
                a.vel[i] = s.velocity;
            }
            if (s.engineFire)
            {
                var effects = (Effects)Field(game, "effects");
                EngineSpec spec = a.frame.engines[a.frame.engines.Count > 1 ? 1 : 0];
                effects.SetAlight(spec.back, 1.3f);
                effects.SetAlight(spec.start + spec.count / 2, 1f);
                a.BurnEngine(a.frame.engines.Count > 1 ? 1 : 0, 60f);
            }
        }

        static void Shoot(Scene s)
        {
            Aircraft a = game.Aircraft;
            object hud = Field(game, "hud");
            hud.GetType().GetField("helpTimer", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(hud, 0f);
            ((VisualElement)Field(hud, "help")).style.display = DisplayStyle.None;

            var go = GameObject.Find("ShotCam");
            if (go == null)
            {
                Camera main = Camera.main;
                go = new GameObject("ShotCam");
                var made = go.AddComponent<Camera>();
                made.CopyFrom(main);
                made.depth = main.depth + 5;
                go.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = true;
            }
            go.GetComponent<Camera>().fieldOfView = 55f;
            Vector3 centre = a.centre;
            if (s.atTail)
            {
                double3 sum = 0;
                int count = 0;
                for (int i = 0; i < a.pos.Length; i++)
                    if (a.frame.reinforced[i]) { sum += a.pos[i]; count++; }
                centre = (Vector3)(float3)(sum / count);
            }
            go.transform.position = centre + s.eye;
            go.transform.LookAt(centre + s.look);
            string file = s.name + shot;
            ScreenCapture.CaptureScreenshot(folder + "/" + file + ".png");

            var effects = (Effects)Field(game, "effects");
            var line = new StringBuilder(file + " broken=" + a.brokenCount + " particles:");
            foreach (var system in (List<ParticleSystem>)Field(effects, "systems"))
                line.Append(' ').Append(system.name).Append('=').Append(system.particleCount);
            line.Append("  fires=").Append(((System.Collections.ICollection)Field(effects, "fires")).Count);
            Note(line.ToString());
        }
    }
}
