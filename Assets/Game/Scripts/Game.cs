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
        enum CameraView { Chase, Cockpit, Wing, FlyBy }

        PlaneType type = PlaneType.Airliner;

        const float SpawnHeight = 520f, SpawnZ = -4200f, CruiseSpeed = 130f, HeliZ = -1250f;
        // lined up at the south end of the runway, nose north; the approach is a 3 degree slope to a point 300 m in
        const float RunwayZ = -1400f, ApproachZ = -4600f, TouchdownZ = -1200f, ApproachSpeed = 76f;

        StartAt startAt = StartAt.Runway;
        float lobbyYaw = 150f;

        GroundField ground;
        Aircraft aircraft;
        PlaneView plane;
        TerrainView terrain;
        Scenery scenery;
        Forest forest;
        RunwayScars runwayScars;
        Effects effects;
        Sound sound;
        Camera eye;

        CameraView view;
        float orbitYaw, orbitPitch = 12f, orbitDistance = 52f, followHeading, shake, timeScale = 1f, flutter;
        bool slowMotion, paused, dragging, pressing;
        Vector3 flyByPoint;
        Hud hud;
        Material chosenGlow, hoverGlow;
        int hover = -1;
        Vector2 pressAt;

        Atmosphere atmosphere;
        Night night;
        Rocks rocks;
        Scorch scorch;
        GrassView grass;

        Dummies dummies;
        DummyView dummyView;
        bool seeInside;

        public Aircraft Aircraft => aircraft;
        public GroundField Ground => ground;
        public Camera Eye => eye;
        /// <summary>For the picture taking: the camera is left where it is put.</summary>
        public bool HoldCamera { get; set; }
        public Dummies Dummies => dummies;
        public PlaneView View => plane;
        public Effects Effects => effects;
        public Atmosphere Sky => atmosphere;
        public bool SlowMotion { get => slowMotion; set => slowMotion = value; }
        public bool Frozen { get => paused; set => paused = value; }

        // Built in OnEnable and torn down in OnDisable, so a script change during Play restarts cleanly.
        void OnEnable()
        {
            Application.targetFrameRate = 120;
            Application.runInBackground = true;
            ground = GroundField.Create();
            World();
            terrain = new TerrainView(ground);
            forest = new Forest();
            scenery = new Scenery(forest);
            rocks = new Rocks();
            runwayScars = new RunwayScars();
            sound = new Sound(gameObject);
            scorch = new Scorch();
            grass = new GrassView(ground, scorch);
            dummyView = new DummyView();
            Shader.SetGlobalFloat("_SeeInside", seeInside ? 1f : 0f);
            Spawn(StartAt.Runway);
            hud = new Hud(this);
            hud.OpenLobby(type, startAt);
            ShotTour.StartIfAsked(this, hud);
            var shine = Shader.Find("PlaneCrash/Highlight");
            chosenGlow = new Material(shine);
            chosenGlow.SetColor("_Color", new Color(1f, 0.5f, 0f, 0.8f));
            hoverGlow = new Material(shine);
            hoverGlow.SetColor("_Color", new Color(0.25f, 0.8f, 1f, 0.45f));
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
            night = new Night();
        }
        void Spawn() => Spawn(startAt);

        void Spawn(StartAt at)
        {
            plane?.Dispose();
            effects?.Dispose();
            dummies?.Dispose();
            aircraft?.Dispose();
            Aircraft.NextType = type;
            float nose = Airframe.StartPitch(type);
            if (type == PlaneType.Helicopter)
            {
                // on the runway with the rotor turning, or hovering: low near the threshold, or high
                float z = at == StartAt.Runway ? HeliZ : -1900f;
                float lift = at == StartAt.Runway ? 0.02f : at == StartAt.Approach ? 45f : 220f;
                aircraft = new Aircraft(ground, new float3(0, GroundField.BaseHeight(0, z) + lift, z), 0f, 0f);
            }
            else if (at == StartAt.Runway)
            {
                // standing still at the end of the runway: engines at idle, take-off flap, brakes held
                aircraft = new Aircraft(ground, new float3(0, GroundField.BaseHeight(0, RunwayZ) + 0.02f, RunwayZ), 0f, 0f, true);
                aircraft.throttle = 0f;
                for (int e = 0; e < aircraft.spool.Length; e++) aircraft.spool[e] = 0f;
                aircraft.flapSetting = 1;
                aircraft.flaps = 1f / 3f;
            }
            else if (at == StartAt.Approach)
            {
                float height = GroundField.BaseHeight(0, TouchdownZ) + (TouchdownZ - ApproachZ) * Mathf.Tan(3f * Mathf.Deg2Rad);
                aircraft = new Aircraft(ground, new float3(0, height, ApproachZ), ApproachSpeed, nose + 1.5f, true);
                aircraft.flapSetting = 2;
                aircraft.flaps = 2f / 3f;
            }
            else
            {
                float height = Mathf.Max(SpawnHeight, GroundField.BaseHeight(0, SpawnZ) + 350f);
                aircraft = new Aircraft(ground, new float3(0, height, SpawnZ), CruiseSpeed, nose);
            }
            aircraft.forest = forest;
            plane = new PlaneView(aircraft);
            dummies = new Dummies(aircraft, ground);
            effects = new Effects(aircraft, ground, scorch);
            view = CameraView.Chase;
            followHeading = 0f;
            orbitYaw = 28f;
            orbitPitch = 11f;
            orbitDistance = aircraft.frame.chaseDistance;
            slowMotion = false;
            paused = false;
            timeScale = 1f;
        }

        void Update()
        {
            var keys = Keyboard.current;
            var pad = Gamepad.current;
            var input = new PilotInput();

            if (hud.LobbyOpen)
            {
                LobbyInput(keys, pad, ref input);
                keys = null;            // nothing else flies the aircraft while the menu is up
                pad = null;
            }
            if (keys != null)
            {
                if (keys.escapeKey.wasPressedThisFrame) hud.Back();
                if (keys.tabKey.wasPressedThisFrame && !hud.MenuOpen) hud.ToggleFailures();
            }
            if (pad != null)
            {
                if (pad.startButton.wasPressedThisFrame) hud.ToggleMenu();
                if (pad.leftStickButton.wasPressedThisFrame && !hud.MenuOpen) hud.ToggleFailures();
            }

            // with the menu up the keys must not fly the aircraft
            if (keys != null && !hud.MenuOpen)
            {
                float Axis(UnityEngine.InputSystem.Controls.KeyControl plus, UnityEngine.InputSystem.Controls.KeyControl minus)
                    => (plus.isPressed ? 1f : 0f) - (minus.isPressed ? 1f : 0f);
                input.pitch = Mathf.Clamp(Axis(keys.sKey, keys.wKey) + Axis(keys.downArrowKey, keys.upArrowKey), -1, 1);
                input.roll = Mathf.Clamp(Axis(keys.dKey, keys.aKey) + Axis(keys.rightArrowKey, keys.leftArrowKey), -1, 1);
                input.yaw = Axis(keys.eKey, keys.qKey);
                input.throttle = (keys.leftShiftKey.isPressed ? 1f : 0f) - (keys.leftCtrlKey.isPressed ? 1f : 0f);
                input.brake = keys.spaceKey.isPressed;

                if (keys.gKey.wasPressedThisFrame && !aircraft.frame.helicopter) ToggleGear();
                if (keys.fKey.wasPressedThisFrame) aircraft.flapSetting = Mathf.Min(aircraft.flapSetting + 1, 3);
                if (keys.vKey.wasPressedThisFrame) aircraft.flapSetting = Mathf.Max(aircraft.flapSetting - 1, 0);
                if (keys.cKey.wasPressedThisFrame) NextView();
                if (keys.tKey.wasPressedThisFrame) slowMotion = !slowMotion;
                if (keys.yKey.wasPressedThisFrame) atmosphere.NextWeather();
                if (keys.uKey.wasPressedThisFrame) atmosphere.NextTime();
                if (keys.pKey.wasPressedThisFrame) paused = !paused;
                if (keys.bKey.wasPressedThisFrame) BreakUp();
                if (keys.kKey.wasPressedThisFrame) RipEngine();
                if (keys.jKey.wasPressedThisFrame) ThrowBlade();
                if (keys.hKey.wasPressedThisFrame) hud.ToggleHelp();
                if (keys.iKey.wasPressedThisFrame) SeeInside();
                if (keys.rKey.wasPressedThisFrame) Spawn();
                if (keys.nKey.wasPressedThisFrame) NextPlane();
                if (keys.xKey.wasPressedThisFrame) aircraft.speedBrake = !aircraft.speedBrake;
                if (keys.backspaceKey.wasPressedThisFrame) RepairGround();
            }
            if (pad != null && !hud.MenuOpen)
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
                if (pad.dpad.down.wasPressedThisFrame && !aircraft.frame.helicopter) ToggleGear();
                if (pad.dpad.right.wasPressedThisFrame) aircraft.flapSetting = Mathf.Min(aircraft.flapSetting + 1, 3);
                if (pad.dpad.left.wasPressedThisFrame) aircraft.flapSetting = Mathf.Max(aircraft.flapSetting - 1, 0);
                if (pad.buttonNorth.wasPressedThisFrame) NextView();
                if (pad.buttonWest.wasPressedThisFrame) slowMotion = !slowMotion;
                if (pad.selectButton.wasPressedThisFrame) Spawn();
                if (pad.dpad.up.wasPressedThisFrame) aircraft.speedBrake = !aircraft.speedBrake;
            }

            float wanted = paused || hud.MenuOpen ? 0f : slowMotion ? 0.12f : 1f;
            timeScale = Mathf.MoveTowards(timeScale, wanted, Time.unscaledDeltaTime * 5f);
            float dt = Mathf.Min(Time.deltaTime, 1f / 30f) * timeScale;

            Flutter(dt);
            aircraft.Step(dt, input);
            dummies.Step(dt);
            runwayScars.Add(aircraft);
            plane.Update(dt);
            effects.SetTimeScale(timeScale);
            effects.Update(dt, plane.flakes);
            foreach (var boom in effects.booms)
            {
                float away = Vector3.Distance(eye.transform.position, boom.at);
                sound.Blast(boom.at, away, boom.size, boom.at.y - GroundField.BaseHeight(boom.at.x, boom.at.z) < 15f, boom.sound);
                atmosphere.Kick(boom.size * 75f / (away + 45f));
            }
            effects.booms.Clear();
            hud.Update(Time.unscaledDeltaTime);
        }

        void LateUpdate()
        {
            if (!HoldCamera) CameraRig();
            Pointing();
            terrain.Update(eye.transform.position);
            scenery.Draw(eye.transform.position);
            rocks.Draw(eye.transform.position);
            grass.Draw(eye.transform.position);
            effects.Draw();
            dummyView.Draw(dummies, eye.transform.position);
            Vector3 ear = eye.transform.position;
            float roar = effects.Roar(ear, out Vector3 flameAt);
            float hiss = effects.Hiss(ear, out Vector3 fuelAt);
            sound.Update(aircraft, roar, flameAt, hiss, fuelAt, ear, timeScale, Time.deltaTime);
            atmosphere.Update(aircraft.centre, Time.deltaTime);
            night.Update(aircraft, atmosphere.Night);
            sound.Weather(atmosphere.Rain, Time.deltaTime);
            if (atmosphere.ThunderIn >= 0f && (atmosphere.ThunderIn -= Time.deltaTime) < 0f) { atmosphere.ThunderIn = -1f; sound.Thunder(ear); }
        }

        /// <summary>Swaps to the next aircraft, starting where the last flight started.</summary>
        public void NextPlane()
        {
            type = Airframe.Next(type);
            Spawn();
        }

        public void Restart() => Spawn();

        /// <summary>The start menu: arrows choose, Enter flies. The aircraft on show sits on its brakes.</summary>
        void LobbyInput(Keyboard keys, Gamepad pad, ref PilotInput input)
        {
            input.brake = true;
            input.throttle = -1f;
            var lobby = hud.Lobby;
            if (keys != null)
            {
                if (keys.leftArrowKey.wasPressedThisFrame || keys.aKey.wasPressedThisFrame) lobby.Step(-1);
                if (keys.rightArrowKey.wasPressedThisFrame || keys.dKey.wasPressedThisFrame) lobby.Step(1);
                if (keys.enterKey.wasPressedThisFrame || keys.numpadEnterKey.wasPressedThisFrame || keys.spaceKey.wasPressedThisFrame) lobby.Go();
            }
            if (pad != null)
            {
                if (pad.dpad.left.wasPressedThisFrame) lobby.Step(-1);
                if (pad.dpad.right.wasPressedThisFrame) lobby.Step(1);
                if (pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame) lobby.Go();
            }
        }

        /// <summary>Shows another aircraft on the runway behind the start menu.</summary>
        public void Preview(PlaneType chosen)
        {
            type = chosen;
            Spawn(StartAt.Runway);
        }

        /// <summary>Leaves the start menu. A runway start keeps the aircraft already sitting there.</summary>
        public void Fly(StartAt at)
        {
            startAt = at;
            if (at != StartAt.Runway || aircraft.brokenCount > 0 || aircraft.frame.type != type) Spawn(at);
            hud.CloseLobby();
            view = CameraView.Chase;
            orbitYaw = at == StartAt.Runway ? 22f : 28f;
            orbitPitch = at == StartAt.Runway ? 8f : 11f;
        }

        /// <summary>Back to the start menu, to pick another aircraft.</summary>
        public void OpenLobby()
        {
            Spawn(StartAt.Runway);
            hud.OpenLobby(type, startAt);
        }

        /// <summary>For the editor tools: straight into the air with no menu.</summary>
        public void SkipLobby()
        {
            if (hud.LobbyOpen) Fly(StartAt.Cruise);
        }

        /// <summary>Turns the aircraft's skin see-through, to watch the dummies in their seats.</summary>
        public void SeeInside()
        {
            seeInside = !seeInside;
            Shader.SetGlobalFloat("_SeeInside", seeInside ? 1f : 0f);
        }

        public void RepairGround()
        {
            ground.Clear();
            terrain.Dispose();
            terrain = new TerrainView(ground);
            forest.Clear();
            runwayScars.Clear();
            scorch.Clear();
            grass.Clear();
        }

        public void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        /// <summary>Select mode: light up the part under the mouse, and pick it with a click that is not a drag.</summary>
        void Pointing()
        {
            hover = -1;
            var mouse = Mouse.current;
            if (mouse != null && hud.Selecting && !hud.MenuOpen && !hud.LobbyOpen)
            {
                Vector2 at = mouse.position.ReadValue();
                bool free = !hud.Over(at);
                int key = -1;
                float3 rest = 0;
                if (free && plane.Pick(eye.ScreenPointToRay(at), out key, out rest)) hover = key;
                if (mouse.leftButton.wasPressedThisFrame) { pressAt = at; pressing = free; }
                if (mouse.leftButton.wasReleasedThisFrame && pressing)
                {
                    pressing = false;
                    if ((at - pressAt).magnitude < 6f) hud.Choose(key, rest);
                }
            }
            if (!hud.FailuresOpen || hud.LobbyOpen) return;
            plane.Highlight(hud.Selected, chosenGlow, eye, 0);
            if (hover != hud.Selected) plane.Highlight(hover, hoverGlow, eye, 1);
        }

        void ToggleGear()
        {
            aircraft.gearDown = !aircraft.gearDown;
            sound.Gear();
        }

        void NextView()
        {
            view = (CameraView)(((int)view + 1) % 4);
            if (view == CameraView.FlyBy) SetFlyByPoint();
        }

        void SetFlyByPoint()
        {
            Vector3 v = aircraft.velocity;
            Vector3 side = Vector3.Cross(Vector3.up, v.normalized);
            float off = aircraft.frame.helicopter ? 18f : 45f;
            if (v.sqrMagnitude < 4f) side = Vector3.right;
            flyByPoint = (Vector3)aircraft.centre + v * 2.2f + side * off;
            flyByPoint.y = Mathf.Max(flyByPoint.y - 8f, GroundField.BaseHeight(flyByPoint.x, flyByPoint.z) + 6f);
        }

        /// <summary>Tears a random joint, for a mid-air break-up on demand.</summary>
        public void BreakUp()
        {
            var joints = aircraft.frame.joints;
            var candidates = new System.Collections.Generic.List<Joint>();
            foreach (var j in joints)
                if (!j.torn && !j.armoured && !j.name.StartsWith("Gear")) candidates.Add(j);
            if (candidates.Count == 0) return;
            candidates[Random.Range(0, candidates.Count)].torn = true;
            shake = 1f;
        }

        /// <summary>Lets the next engine still on the wing go.</summary>
        public void RipEngine()
        {
            for (int e = 0; e < aircraft.engineRunning.Length; e++)
            {
                if (aircraft.EngineGone(e)) continue;
                aircraft.TearEngine(e);
                shake = 1f;
                return;
            }
        }

        /// <summary>Breaks a fan blade out of the next engine that still has them all.</summary>
        public void ThrowBlade()
        {
            if (aircraft.frame.helicopter)
            {
                aircraft.LoseBlade();
                shake = 1f;
                return;
            }
            for (int e = 0; e < aircraft.engineRunning.Length; e++)
            {
                if (!aircraft.ThrowBlade(e)) continue;
                shake = 1f;
                return;
            }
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
            if (hud.LobbyOpen)
            {
                LobbyCamera(mouse);
                return;
            }
            if (mouse != null && !hud.MenuOpen)
            {
                bool over = hud.Over(mouse.position.ReadValue());
                if (mouse.rightButton.wasPressedThisFrame || mouse.leftButton.wasPressedThisFrame) dragging = !over;
                if (dragging && (mouse.rightButton.isPressed || mouse.leftButton.isPressed))
                {
                    Vector2 d = mouse.delta.ReadValue();
                    orbitYaw += d.x * 0.25f;
                    orbitPitch = Mathf.Clamp(orbitPitch - d.y * 0.2f, -60f, 85f);
                }
                float scroll = mouse.scroll.ReadValue().y;
                if (!over && Mathf.Abs(scroll) > 0.01f) orbitDistance = Mathf.Clamp(orbitDistance * (scroll > 0 ? 0.88f : 1.14f), 8f, 220f);
            }

            float real = Time.unscaledDeltaTime;
            shake = Mathf.Max(shake - real * 1.8f, Mathf.Clamp01(effects.jolt / 70f));
            Vector3 centre = aircraft.centre;
            Vector3 position;
            Quaternion rotation;
            float fov = 58f;

            bool heli = aircraft.frame.helicopter;
            eye.nearClipPlane = heli && view == CameraView.Cockpit ? 0.08f : 0.4f;
            // behind its nose while it is whole; a spinning or broken one must not whirl the camera round
            if (heli && aircraft.brokenCount == 0 && !aircraft.tailRotorLost && aircraft.airspeed < 25f)
                followHeading = Mathf.LerpAngle(followHeading, aircraft.heading * Mathf.Rad2Deg, 1f - Mathf.Exp(-real * 2.5f));
            if (aircraft.airspeed > 25f)
            {
                Vector3 v = aircraft.velocity;
                if (new Vector2(v.x, v.z).magnitude > 20f)
                    followHeading = Mathf.LerpAngle(followHeading, Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg, 1f - Mathf.Exp(-real * 3f));
            }

            if (view == CameraView.Cockpit)
            {
                int tip = aircraft.frame.noseTip;
                position = centre + (Vector3)(aircraft.forward * aircraft.frame.cockpitForward + aircraft.up * aircraft.frame.cockpitUp
                    + aircraft.right * aircraft.frame.cockpitRight);
                if (Vector3.Distance((float3)aircraft.pos[tip], centre) < aircraft.frame.cockpitMin || aircraft.brokenCount > 120)
                    position = (Vector3)(float3)aircraft.pos[tip] + (Vector3)aircraft.up * 1.2f;
                rotation = Quaternion.LookRotation(aircraft.forward, aircraft.up);
                fov = 68f;
            }
            else if (view == CameraView.Wing && heli)
            {
                // out along the boom, looking back at the cabin under the turning rotor
                position = centre + (Vector3)(aircraft.right * -3.6f + aircraft.up * 0.9f + aircraft.forward * -5.2f);
                rotation = Quaternion.LookRotation(centre + (Vector3)(aircraft.up * 0.6f + aircraft.forward * 1.5f) - position, aircraft.up);
                fov = 62f;
            }
            else if (view == CameraView.Wing)
            {
                position = centre + (Vector3)(aircraft.right * -2.6f + aircraft.up * 1.3f + aircraft.forward * 6f);
                rotation = Quaternion.LookRotation((Vector3)(aircraft.right * -0.72f - aircraft.up * 0.12f - aircraft.forward * 0.68f), aircraft.up);
                fov = 66f;
            }
            else if (view == CameraView.FlyBy)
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
                rotation = Quaternion.LookRotation(centre + Vector3.up * (heli ? 0.8f : 2f) - position);
            }

            float floor = GroundField.BaseHeight(position.x, position.z) + (heli ? (view == CameraView.Cockpit ? 0.2f : 0.8f) : 2f);
            if (position.y < floor)
            {
                position.y = floor;
                if (view == CameraView.Chase) rotation = Quaternion.LookRotation(centre + Vector3.up * 2f - position);
            }
            if (shake > 0.01f) position += Random.insideUnitSphere * shake * shake * 0.9f;
            eye.transform.SetPositionAndRotation(position, rotation);
            eye.fieldOfView = Mathf.Lerp(eye.fieldOfView, fov, 1f - Mathf.Exp(-real * 8f));
        }

        /// <summary>
        /// Behind the start menu the camera circles the aircraft slowly, low and wide, with the aircraft set to the
        /// right of the frame so the menu on the left does not cover it. Dragging turns it faster.
        /// </summary>
        void LobbyCamera(Mouse mouse)
        {
            float real = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            lobbyYaw += real * 4f;
            if (mouse != null)
            {
                bool over = hud.Over(mouse.position.ReadValue());
                if (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame) dragging = !over;
                if (dragging && (mouse.leftButton.isPressed || mouse.rightButton.isPressed)) lobbyYaw += mouse.delta.ReadValue().x * 0.25f;
            }
            Vector3 centre = aircraft.centre;
            bool heli = aircraft.frame.helicopter;
            float distance = aircraft.frame.chaseDistance * (heli ? 1.15f : 0.95f);
            Quaternion orbit = Quaternion.Euler(heli ? 10f : 7f, lobbyYaw, 0f);
            Vector3 position = centre + orbit * new Vector3(0f, 0f, -distance);
            float floor = GroundField.BaseHeight(position.x, position.z) + 1.5f;
            position.y = Mathf.Max(position.y, floor);
            Quaternion look = Quaternion.LookRotation(centre - position);
            Vector3 aim = centre - look * Vector3.right * distance * 0.2f + Vector3.up * distance * 0.03f;
            eye.transform.SetPositionAndRotation(position, Quaternion.LookRotation(aim - position));
            eye.fieldOfView = Mathf.Lerp(eye.fieldOfView, 44f, 1f - Mathf.Exp(-real * 4f));
        }

        void OnDisable()
        {
            hud?.Dispose();
            hud = null;
            Destroy(chosenGlow);
            Destroy(hoverGlow);
            plane?.Dispose();
            effects?.Dispose();
            dummies?.Dispose();
            dummyView?.Dispose();
            Shader.SetGlobalFloat("_SeeInside", 0f);
            aircraft?.Dispose();
            terrain?.Dispose();
            runwayScars?.Dispose();
            scenery?.Dispose();
            grass?.Dispose();
            sound?.Dispose();
            atmosphere?.Dispose();
            night?.Dispose();
            rocks?.Dispose();
            if (eye != null) Destroy(eye.gameObject);
            ground.Dispose();
            plane = null;
            effects = null;
            aircraft = null;
        }
    }
}
