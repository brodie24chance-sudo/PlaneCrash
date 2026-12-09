using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;

namespace PlaneCrash
{
    /// <summary>
    /// A check of the menus and starts in a built game: launched with "-shots &lt;folder&gt;", it walks through the
    /// start menu, each kind of start, the pause and failures menus, photographs each and logs how every aircraft
    /// holds up on the approach, then quits. Does nothing in a normal launch.
    /// </summary>
    public class ShotTour : MonoBehaviour
    {
        Game game;
        Hud hud;
        string folder;
        readonly StringBuilder log = new StringBuilder();

        public static void StartIfAsked(Game game, Hud hud)
        {
            string[] args = System.Environment.GetCommandLineArgs();
            int p = System.Array.IndexOf(args, "-portraits");
            if (p >= 0 && p + 1 < args.Length)
            {
                game.gameObject.AddComponent<ShotTour>().StartCoroutine(Portraits(game, hud, args[p + 1]));
                return;
            }
            int i = System.Array.IndexOf(args, "-shots");
            if (i < 0 || i + 1 >= args.Length) return;
            var tour = game.gameObject.AddComponent<ShotTour>();
            tour.game = game;
            tour.hud = hud;
            tour.folder = args[i + 1];
            Directory.CreateDirectory(tour.folder);
            tour.StartCoroutine(tour.Run());
        }

        /// <summary>
        /// Photographs each aircraft standing on the runway from the front quarter, with the panels hidden, for the
        /// start menu cards.
        /// </summary>
        static IEnumerator Portraits(Game game, Hud hud, string folder)
        {
            Directory.CreateDirectory(folder);
            hud.Hidden(true);
            game.HoldCamera = true;
            foreach (PlaneType type in PlaneInfo.Order)
            {
                game.Preview(type);
                yield return new WaitForSecondsRealtime(2f);         // let it settle on its wheels
                Camera eye = game.Eye;
                // framed on the structure itself: some skin renderers report bounds far bigger than the aircraft
                Aircraft a = game.Aircraft;
                var bounds = new Bounds(a.centre, Vector3.one);
                for (int i = 0; i < a.pos.Length; i++) bounds.Encapsulate((Vector3)(Unity.Mathematics.float3)a.pos[i]);
                eye.fieldOfView = 26f;
                Vector3 from = new Vector3(-0.80f, 0.24f, 0.84f).normalized;
                float reach = bounds.extents.magnitude;
                float distance = reach / Mathf.Tan(eye.fieldOfView * 0.5f * Mathf.Deg2Rad) * 0.66f;
                eye.transform.position = bounds.center + from * distance;
                eye.transform.LookAt(bounds.center + Vector3.down * reach * 0.03f);
                yield return new WaitForSecondsRealtime(0.5f);
                yield return new WaitForEndOfFrame();

                var shot = ScreenCapture.CaptureScreenshotAsTexture();
                var rt = RenderTexture.GetTemporary(Hangar.Width, Hangar.Height, 0);
                float part = shot.height * (float)Hangar.Width / Hangar.Height / shot.width;      // the middle, at the card's shape
                Graphics.Blit(shot, rt, new Vector2(part, 1f), new Vector2((1f - part) * 0.5f, 0f));
                var was = RenderTexture.active;
                RenderTexture.active = rt;
                var image = new Texture2D(Hangar.Width, Hangar.Height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, Hangar.Width, Hangar.Height), 0, 0);
                image.Apply();
                RenderTexture.active = was;
                RenderTexture.ReleaseTemporary(rt);
                File.WriteAllBytes(Path.Combine(folder, type + ".png"), image.EncodeToPNG());
                Destroy(shot);
                Destroy(image);
            }
            Application.Quit();
        }

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));
            yield return null;
            Note("shot " + name);
        }

        void Note(string line)
        {
            log.AppendLine(line);
            File.WriteAllText(Path.Combine(folder, "log.txt"), log.ToString());
        }

        void State(string what)
        {
            Aircraft a = game.Aircraft;
            Note($"  {what}: {a.frame.type} alt={a.altitude:0.0} ias={a.airspeed * a.frame.iasScale * 1.944f:0} vs={a.verticalSpeed:0.0} " +
                 $"pitch={a.pitch * Mathf.Rad2Deg:0.0} bank={a.bank * Mathf.Rad2Deg:0.0} broken={a.brokenCount} z={a.centre.z:0}");
        }

        static WaitForSecondsRealtime Wait(float s) => new WaitForSecondsRealtime(s);

        IEnumerator Run()
        {
            yield return Wait(6f);                  // portraits come in one a frame
            yield return Shot("01_lobby_airliner");
            hud.Lobby.Step(1);
            yield return Wait(2.5f);
            yield return Shot("02_lobby_dc9");
            hud.Lobby.Step(2);
            yield return Wait(2.5f);
            yield return Shot("03_lobby_dc10");
            State("dc10 on runway in lobby");

            game.Fly(StartAt.Runway);
            yield return Wait(3f);
            State("runway start");
            yield return Shot("04_runway_hud_help");
            hud.ToggleHelp();
            yield return Wait(1f);
            yield return Shot("05_runway_hud");

            hud.ToggleMenu();
            yield return Wait(1f);
            yield return Shot("06_pause");
            hud.ToggleMenu();
            hud.ToggleFailures();
            yield return Wait(1f);
            yield return Shot("07_failures");
            hud.ToggleFailures();

            game.Fly(StartAt.Cruise);
            yield return Wait(4f);
            State("cruise");
            game.RipEngine();
            game.Aircraft.LoseHydraulics();
            yield return Wait(2f);
            yield return Shot("08_cruise_warnings");

            // each aircraft on the approach, hands off, to see that the start is flyable
            foreach (PlaneType type in PlaneInfo.Order)
            {
                game.OpenLobby();
                hud.Lobby.Pick(type);
                game.Fly(StartAt.Approach);
                State("approach t=0");
                for (int s = 0; s < 4; s++)
                {
                    yield return Wait(4f);
                    State("approach t=" + (s + 1) * 4);
                }
                if (type == PlaneType.Dc10 || type == PlaneType.Helicopter) yield return Shot("09_approach_" + type);
            }

            game.OpenLobby();
            hud.Lobby.Pick(PlaneType.Helicopter);
            yield return Wait(2.5f);
            yield return Shot("10_lobby_heli");
            game.Fly(StartAt.Runway);
            yield return Wait(3f);
            State("heli runway");
            yield return Shot("11_heli_runway");

            Note("DONE");
            Application.Quit();
        }
    }
}
