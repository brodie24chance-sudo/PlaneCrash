using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Random = UnityEngine.Random;

namespace PlaneCrash
{
    /// <summary>
    /// The whole game in one object: sets up the world, flies the airliner, handles input,
    /// the cameras and the instruments. Drop it into an empty scene and press Play.
    /// </summary>
    public class Game : MonoBehaviour
    {
        enum View { Chase, Cockpit, Wing, FlyBy }

        const float SpawnHeight = 520f, SpawnZ = -4200f, CruiseSpeed = 130f;

        GroundField ground;
        Aircraft aircraft;
        PlaneView plane;
        TerrainView terrain;
        Scenery scenery;
        Effects effects;
        Sound sound;
        Camera eye;

        View view;
        float orbitYaw, orbitPitch = 12f, orbitDistance = 52f, followHeading, shake, timeScale = 1f, flutter;
        bool slowMotion, paused, help = true;
        Vector3 flyByPoint;
        float helpTimer = 20f;

        Atmosphere atmosphere;
        Scorch scorch;
        GUIStyle text, big;

        public Aircraft Aircraft => aircraft;

        // Built in OnEnable and torn down in OnDisable, so a script change during Play restarts cleanly.
        void OnEnable()
        {
            Application.targetFrameRate = 120;
            Application.runInBackground = true;
            ground = GroundField.Create();
            World();
            terrain = new TerrainView(ground);
            scenery = new Scenery(ground);
            sound = new Sound(gameObject);
            scorch = new Scorch();
            Spawn();
        }

        void World()
        {
            eye = new GameObject("Camera").AddComponent<Camera>();
            eye.tag = "MainCamera";
            eye.nearClipPlane = 0.4f;
            eye.farClipPlane = 16000f;
            eye.fieldOfView = 58f;
            eye.gameObject.AddComponent<AudioListener>();
            atmosphere = new Atmosphere(eye);
        }
        void Spawn()
        {
            plane?.Dispose();
            effects?.Dispose();
            aircraft?.Dispose();
            float height = Mathf.Max(SpawnHeight, GroundField.BaseHeight(0, SpawnZ) + 350f);
            aircraft = new Aircraft(ground, new float3(0, height, SpawnZ), CruiseSpeed, 5.4f);
            plane = new PlaneView(aircraft);
            effects = new Effects(aircraft, ground, scorch);
            view = View.Chase;
            followHeading = 0f;
            orbitYaw = 28f;
            orbitPitch = 11f;
            orbitDistance = 54f;
            slowMotion = false;
            paused = false;
            timeScale = 1f;
        }

        void Update()
        {
            var keys = Keyboard.current;
            var pad = Gamepad.current;
            var input = new PilotInput();

            if (keys != null)
            {
                float Axis(UnityEngine.InputSystem.Controls.KeyControl plus, UnityEngine.InputSystem.Controls.KeyControl minus)
                    => (plus.isPressed ? 1f : 0f) - (minus.isPressed ? 1f : 0f);
                input.pitch = Mathf.Clamp(Axis(keys.sKey, keys.wKey) + Axis(keys.downArrowKey, keys.upArrowKey), -1, 1);
                input.roll = Mathf.Clamp(Axis(keys.dKey, keys.aKey) + Axis(keys.rightArrowKey, keys.leftArrowKey), -1, 1);
                input.yaw = Axis(keys.eKey, keys.qKey);
                input.throttle = (keys.leftShiftKey.isPressed ? 1f : 0f) - (keys.leftCtrlKey.isPressed ? 1f : 0f);
                input.brake = keys.spaceKey.isPressed;

                if (keys.gKey.wasPressedThisFrame) ToggleGear();
                if (keys.fKey.wasPressedThisFrame) aircraft.flapSetting = Mathf.Min(aircraft.flapSetting + 1, 3);
                if (keys.vKey.wasPressedThisFrame) aircraft.flapSetting = Mathf.Max(aircraft.flapSetting - 1, 0);
                if (keys.cKey.wasPressedThisFrame) NextView();
                if (keys.tKey.wasPressedThisFrame) slowMotion = !slowMotion;
                if (keys.pKey.wasPressedThisFrame) paused = !paused;
                if (keys.bKey.wasPressedThisFrame) BreakUp();
                if (keys.hKey.wasPressedThisFrame) { help = !help; helpTimer = 0f; }
                if (keys.rKey.wasPressedThisFrame) Spawn();
                if (keys.backspaceKey.wasPressedThisFrame) { ground.Clear(); terrain.Dispose(); terrain = new TerrainView(ground); scenery.Clear(); scorch.Clear(); }
            }
            if (pad != null)
            {
                Vector2 stick = pad.leftStick.ReadValue();
                if (stick.magnitude > 0.12f)
                {
                    input.roll = stick.x;
                    input.pitch = -stick.y;
                }
                input.yaw += (pad.rightShoulder.isPressed ? 1f : 0f) - (pad.leftShoulder.isPressed ? 1f : 0f);
                input.throttle += pad.rightTrigger.ReadValue() - pad.leftTrigger.ReadValue();
                input.brake |= pad.buttonSouth.isPressed;
                if (pad.dpad.down.wasPressedThisFrame) ToggleGear();
                if (pad.dpad.right.wasPressedThisFrame) aircraft.flapSetting = Mathf.Min(aircraft.flapSetting + 1, 3);
                if (pad.dpad.left.wasPressedThisFrame) aircraft.flapSetting = Mathf.Max(aircraft.flapSetting - 1, 0);
                if (pad.buttonNorth.wasPressedThisFrame) NextView();
                if (pad.buttonWest.wasPressedThisFrame) slowMotion = !slowMotion;
                if (pad.selectButton.wasPressedThisFrame) Spawn();
            }

            float wanted = paused ? 0f : slowMotion ? 0.12f : 1f;
            timeScale = Mathf.MoveTowards(timeScale, wanted, Time.unscaledDeltaTime * 5f);
            float dt = Mathf.Min(Time.deltaTime, 1f / 30f) * timeScale;

            Flutter(dt);
            aircraft.Step(dt, input);
            plane.Update(dt);
            effects.SetTimeScale(timeScale);
            effects.Update(dt, plane.flakes);
            foreach (var boom in effects.booms)
            {
                float away = Vector3.Distance(eye.transform.position, boom.at);
                sound.Blast(away, boom.size);
                atmosphere.Kick(boom.size * 75f / (away + 45f));
            }
            scenery.Hit(aircraft);
        }

        void LateUpdate()
        {
            CameraRig();
            terrain.Update(eye.transform.position);
            scenery.Draw(eye.transform.position);
            effects.Draw();
            sound.Update(aircraft, effects.jolt, effects.Roar(eye.transform.position), Vector3.Distance(eye.transform.position, aircraft.centre), timeScale, Time.deltaTime);
            atmosphere.Update(aircraft.centre, Time.deltaTime);
        }

        void ToggleGear()
        {
            aircraft.gearDown = !aircraft.gearDown;
            sound.Gear();
        }

        void NextView()
        {
            view = (View)(((int)view + 1) % 4);
            if (view == View.FlyBy) SetFlyByPoint();
        }

        void SetFlyByPoint()
        {
            Vector3 v = aircraft.velocity;
            Vector3 side = Vector3.Cross(Vector3.up, v.normalized);
            flyByPoint = (Vector3)aircraft.centre + v * 2.2f + side * 45f;
            flyByPoint.y = Mathf.Max(flyByPoint.y - 8f, GroundField.BaseHeight(flyByPoint.x, flyByPoint.z) + 6f);
        }

        /// <summary>Tears a random joint, for a mid-air break-up on demand.</summary>
        public void BreakUp()
        {
            var joints = aircraft.frame.joints;
            var candidates = new System.Collections.Generic.List<Joint>();
            foreach (var j in joints)
                if (!j.torn && !j.name.StartsWith("Gear")) candidates.Add(j);
            if (candidates.Count == 0) return;
            candidates[Random.Range(0, candidates.Count)].torn = true;
            shake = 1f;
        }

        void Flutter(float dt)
        {
            // far beyond the speed the airframe is built for, something eventually lets go
            if (aircraft.airspeed < 215f || aircraft.altitude < 5f)
            {
                flutter = 0f;
                return;
            }
            flutter += dt * (aircraft.airspeed - 215f) / 60f;
            if (flutter > 1f)
            {
                flutter = 0f;
                BreakUp();
            }
        }

        void CameraRig()
        {
            var mouse = Mouse.current;
            if (mouse != null)
            {
                if (mouse.rightButton.isPressed || mouse.leftButton.isPressed)
                {
                    Vector2 d = mouse.delta.ReadValue();
                    orbitYaw += d.x * 0.25f;
                    orbitPitch = Mathf.Clamp(orbitPitch - d.y * 0.2f, -60f, 85f);
                }
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f) orbitDistance = Mathf.Clamp(orbitDistance * (scroll > 0 ? 0.88f : 1.14f), 8f, 220f);
            }

            float real = Time.unscaledDeltaTime;
            shake = Mathf.Max(shake - real * 1.8f, Mathf.Clamp01(effects.jolt / 70f));
            Vector3 centre = aircraft.centre;
            Vector3 position;
            Quaternion rotation;
            float fov = 58f;

            if (aircraft.airspeed > 25f)
            {
                Vector3 v = aircraft.velocity;
                if (new Vector2(v.x, v.z).magnitude > 20f)
                    followHeading = Mathf.LerpAngle(followHeading, Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg, 1f - Mathf.Exp(-real * 3f));
            }

            if (view == View.Cockpit)
            {
                int tip = aircraft.frame.noseTip;
                position = centre + (Vector3)(aircraft.forward * 18.6f + aircraft.up * 0.9f);
                if (Vector3.Distance((float3)aircraft.pos[tip], centre) < 16f || aircraft.brokenCount > 120)
                    position = (Vector3)(float3)aircraft.pos[tip] + (Vector3)aircraft.up * 1.2f;
                rotation = Quaternion.LookRotation(aircraft.forward, aircraft.up);
                fov = 68f;
            }
            else if (view == View.Wing)
            {
                position = centre + (Vector3)(aircraft.right * -2.6f + aircraft.up * 1.3f + aircraft.forward * 6f);
                rotation = Quaternion.LookRotation((Vector3)(aircraft.right * -0.72f - aircraft.up * 0.12f - aircraft.forward * 0.68f), aircraft.up);
                fov = 66f;
            }
            else if (view == View.FlyBy)
            {
                if (Vector3.Distance(flyByPoint, centre) > 520f && aircraft.airspeed > 30f) SetFlyByPoint();
                position = flyByPoint;
                rotation = Quaternion.LookRotation(centre - position);
                fov = Mathf.Clamp(2600f / Vector3.Distance(position, centre), 14f, 55f);
            }
            else
            {
                Quaternion orbit = Quaternion.Euler(orbitPitch, followHeading + orbitYaw, 0);
                position = centre + orbit * new Vector3(0, 0, -orbitDistance);
                rotation = Quaternion.LookRotation(centre + Vector3.up * 2f - position);
            }

            float floor = GroundField.BaseHeight(position.x, position.z) + 2f;
            if (position.y < floor)
            {
                position.y = floor;
                if (view == View.Chase) rotation = Quaternion.LookRotation(centre + Vector3.up * 2f - position);
            }
            if (shake > 0.01f) position += Random.insideUnitSphere * shake * shake * 0.9f;
            eye.transform.SetPositionAndRotation(position, rotation);
            eye.fieldOfView = Mathf.Lerp(eye.fieldOfView, fov, 1f - Mathf.Exp(-real * 8f));
        }

        void OnGUI()
        {
            if (aircraft == null) return;
            if (text == null)
            {
                text = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold };
                text.normal.textColor = Color.white;
                big = new GUIStyle(text) { fontSize = 26, alignment = TextAnchor.MiddleCenter };
            }
            float scale = Mathf.Max(Screen.height / 900f, 0.75f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            float w = Screen.width / scale, h = Screen.height / scale;

            void Panel(Rect r)
            {
                GUI.color = new Color(0.03f, 0.05f, 0.08f, 0.62f);
                GUI.DrawTexture(r, Texture2D.whiteTexture);
                GUI.color = Color.white;
            }
            void Line(float x, float y, string s, Color c)
            {
                GUI.color = c;
                GUI.Label(new Rect(x, y, 460, 24), s, text);
                GUI.color = Color.white;
            }

            Color good = new Color(0.55f, 1f, 0.6f), warn = new Color(1f, 0.75f, 0.3f), bad = new Color(1f, 0.4f, 0.35f), plain = Color.white;

            Panel(new Rect(16, h - 196, 290, 180));
            float y = h - 188;
            Line(30, y, $"SPEED     {aircraft.airspeed * 1.944f,6:0} kt", plain); y += 24;
            Line(30, y, $"ALTITUDE  {Mathf.Max(aircraft.altitude, 0) * 3.281f,6:0} ft", aircraft.altitude < 90 && aircraft.verticalSpeed < -8 ? bad : plain); y += 24;
            Line(30, y, $"CLIMB     {aircraft.verticalSpeed * 196.85f,6:0} ft/min", plain); y += 24;
            Line(30, y, $"G         {aircraft.gLoad,6:0.0}", Mathf.Abs(aircraft.gLoad) > 2.5f ? warn : plain); y += 24;
            Line(30, y, $"THROTTLE  {aircraft.throttle * 100,6:0} %", plain); y += 24;
            Line(30, y, $"FLAPS     {aircraft.flapSetting,6}", plain); y += 24;
            Line(30, y, $"HEADING   {(aircraft.heading * Mathf.Rad2Deg + 360) % 360,6:000}", plain);

            Panel(new Rect(w - 266, h - 132, 250, 116));
            bool moving = aircraft.gearUp > 0.001f && aircraft.gearUp < 0.999f;
            bool broken = !(aircraft.legAttached[0] && aircraft.legAttached[1] && aircraft.legAttached[2]);
            Line(w - 252, h - 124, broken ? "GEAR   DAMAGED" : moving ? "GEAR   MOVING" : aircraft.gearUp < 0.5f ? "GEAR   DOWN" : "GEAR   UP",
                broken ? bad : moving ? warn : aircraft.gearUp < 0.5f ? good : plain);
            Line(w - 252, h - 96, aircraft.engineRunning[0] ? "ENGINE L   RUNNING" : "ENGINE L   FAILED", aircraft.engineRunning[0] ? good : bad);
            Line(w - 252, h - 72, aircraft.engineRunning[1] ? "ENGINE R   RUNNING" : "ENGINE R   FAILED", aircraft.engineRunning[1] ? good : bad);
            Line(w - 252, h - 46, aircraft.brokenCount == 0 ? "AIRFRAME   INTACT" : $"AIRFRAME   {aircraft.brokenCount} FAILURES", aircraft.brokenCount == 0 ? good : bad);

            if (slowMotion) GUI.Label(new Rect(0, 24, w, 40), "SLOW MOTION", big);
            if (paused) GUI.Label(new Rect(0, 56, w, 40), "PAUSED", big);
            if (aircraft.brokenCount > 60 && aircraft.airspeed < 8f) GUI.Label(new Rect(0, h * 0.2f, w, 40), "Press R for a new aircraft", big);

            if (helpTimer > 0f && Event.current.type == EventType.Repaint)
            {
                helpTimer -= Mathf.Min(Time.unscaledDeltaTime, 0.05f);   // the loading hitch must not use it up
                if (helpTimer <= 0f) help = false;
            }
            if (help)
            {
                string[] lines =
                {
                    "W / S    nose down / up", "A / D    roll", "Q / E    rudder", "Shift / Ctrl   throttle",
                    "G    landing gear", "F / V    flaps down / up", "Space    wheel brakes", "C    camera",
                    "Mouse drag, wheel   look, zoom", "T    slow motion", "B    break up in mid-air",
                    "R    new aircraft", "Backspace    repair the ground", "P pause     H hide this"
                };
                Panel(new Rect(16, 16, 320, 20 + lines.Length * 22));
                for (int i = 0; i < lines.Length; i++) Line(30, 24 + i * 22, lines[i], plain);
            }
            else Line(20, 16, "H  controls", new Color(1, 1, 1, 0.7f));
        }

        void OnDisable()
        {
            plane?.Dispose();
            effects?.Dispose();
            aircraft?.Dispose();
            terrain?.Dispose();
            scenery?.Dispose();
            sound?.Dispose();
            atmosphere?.Dispose();
            if (eye != null) Destroy(eye.gameObject);
            ground.Dispose();
            plane = null;
            effects = null;
            aircraft = null;
        }
    }
}
