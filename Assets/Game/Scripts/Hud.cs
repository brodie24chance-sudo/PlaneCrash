using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.UIElements;

namespace PlaneCrash
{
    /// <summary>Everything drawn over the game: instruments, engine gauges, warnings and the menus.</summary>
    public class Hud : IDisposable
    {
        class EngineColumn
        {
            public Label name, egt, flow, shake, state;
            public Dial n1;
            public VisualElement egtFill, chip;
            public float shownN1, shownEgt;
        }

        public bool MenuOpen { get; private set; }
        public bool FailuresOpen { get; private set; }
        public bool Selecting { get; private set; }
        public int Selected { get; private set; } = -1;
        float3 selectedRest;

        readonly Game game;
        readonly GameObject holder;
        readonly PanelSettings settings;
        readonly VisualElement root;

        VisualElement help, menu, failures, alarms, gearRow, flapRow, throttleFill, engineRow, options;
        Label speed, altitude, climb, heading, load, throttle, spoilers, airframe, notice, picked, pickedState, hint;
        Button selectButton, freezeButton, slowButton, planeButton;
        readonly List<EngineColumn> engines = new List<EngineColumn>();
        readonly List<VisualElement> lamps = new List<VisualElement>();
        readonly List<Label> notches = new List<Label>();
        Aircraft built;
        string optionsShown, alarmsShown;
        float helpTimer = 20f, optionsWait;

        public Hud(Game game)
        {
            this.game = game;
            settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UI/Theme");
            settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            Rescale();

            holder = new GameObject("Hud");
            holder.SetActive(false);
            var document = holder.AddComponent<UIDocument>();
            document.panelSettings = settings;
            holder.SetActive(true);
            root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            root.style.flexGrow = 1f;

            BuildInstruments();
            BuildEngines();
            BuildTop();
            BuildHelp();
            BuildFailures();
            BuildMenu();
        }

        /// <summary>
        /// The layout is drawn for a screen 900 high and grows or shrinks with the window. In a short
        /// window the text stops shrinking early, as long as 700 units of height still fit the panels.
        /// </summary>
        void Rescale()
        {
            float scale = Mathf.Max(Screen.height / 900f, Mathf.Min(0.72f, Screen.height / 700f));
            if (Mathf.Abs(settings.scale - scale) > 0.001f) settings.scale = scale;
        }

        public void Dispose()
        {
            UnityEngine.Object.Destroy(holder);
            UnityEngine.Object.Destroy(settings);
        }

        /// <summary>True when the mouse is over a panel, so it should not also turn the camera.</summary>
        public bool Over(Vector2 screen)
        {
            if (root.panel == null) return false;
            Vector2 at = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(screen.x, Screen.height - screen.y));
            VisualElement hit = root.panel.Pick(at);
            return hit != null && hit != root && root.Contains(hit);       // the empty screen itself does not count
        }

        // ------------------------------------------------------------ opening and closing
        public void ToggleMenu()
        {
            MenuOpen = !MenuOpen;
            menu.Show(MenuOpen);
        }

        public void ToggleFailures()
        {
            FailuresOpen = !FailuresOpen;
            failures.Show(FailuresOpen);
            SetSelecting(FailuresOpen);
        }

        /// <summary>Escape backs out of whatever is open, one step at a time.</summary>
        public void Back()
        {
            if (MenuOpen) ToggleMenu();
            else if (FailuresOpen) ToggleFailures();
            else ToggleMenu();
        }

        public void ToggleHelp()
        {
            helpTimer = 0f;
            help.Show(help.style.display == DisplayStyle.None);
        }

        void SetSelecting(bool on)
        {
            Selecting = on;
            selectButton.text = on ? "Select mode: ON" : "Select mode: OFF";
            selectButton.style.color = on ? Ui.Accent : Ui.Ink;
            if (!on) Choose(-1, 0);
        }

        public void Choose(int key, float3 rest)
        {
            Selected = key;
            selectedRest = rest;
            optionsShown = null;
            optionsWait = 0f;
        }

        // ------------------------------------------------------------ building
        static VisualElement Corner(VisualElement parent, float left, float right, float top, float bottom)
        {
            var e = Ui.Card(parent);
            e.style.position = Position.Absolute;
            if (left >= 0) e.style.left = left;
            if (right >= 0) e.style.right = right;
            if (top >= 0) e.style.top = top;
            if (bottom >= 0) e.style.bottom = bottom;
            return e;
        }

        static Label Reading(VisualElement parent, string caption, float size, float width)
        {
            var box = Ui.Box(parent);
            box.style.width = width;
            Ui.Text(box, caption, 11f, Ui.Dim, true);
            return Ui.Text(box, "0", size, Ui.Ink, true);
        }

        static VisualElement Bar(VisualElement parent, float height, out VisualElement fill)
        {
            var track = Ui.Box(parent);
            track.style.height = height;
            track.style.backgroundColor = new Color(1f, 1f, 1f, 0.1f);
            track.Round(height * 0.5f);
            fill = Ui.Box(track);
            fill.style.height = height;
            fill.style.backgroundColor = Ui.Accent;
            fill.Round(height * 0.5f);
            return track;
        }

        void BuildInstruments()
        {
            var card = Corner(root, 18f, -1f, -1f, 18f);
            card.style.width = 344f;

            var main = Ui.Box(card, true);
            speed = Reading(main, "AIRSPEED  KT", 40f, 160f);
            altitude = Reading(main, "ALTITUDE  FT", 40f, 150f);

            var minor = Ui.Box(card, true);
            minor.style.marginTop = 4f;
            climb = Reading(minor, "CLIMB  FT/MIN", 21f, 130f);
            heading = Reading(minor, "HEADING", 21f, 100f);
            load = Reading(minor, "G", 21f, 80f);

            var power = Ui.Box(card, true);
            power.style.marginTop = 10f;
            powerName = Ui.Text(power, "THROTTLE", 11f, Ui.Dim, true);
            powerName.style.width = 78f;
            Bar(power, 8f, out throttleFill).style.flexGrow = 1f;
            throttle = Ui.Text(power, "0%", 14f, Ui.Ink, true);
            throttle.style.width = 46f;
            throttle.style.unityTextAlign = TextAnchor.MiddleRight;

            flapRow = Ui.Box(card, true);
            flapRow.style.marginTop = 8f;
            Ui.Text(flapRow, "FLAPS", 11f, Ui.Dim, true).style.width = 78f;
            for (int i = 0; i < 4; i++)
            {
                var notch = Ui.Text(flapRow, i.ToString(), 13f, Ui.Dim, true);
                notch.style.width = 36f;
                notch.style.unityTextAlign = TextAnchor.MiddleCenter;
                notch.style.marginRight = 3f;
                notch.Round(5f);
                notches.Add(notch);
            }
            spoilers = Ui.Text(flapRow, "SPOILERS", 11f, Ui.Warn, true);
            spoilers.style.marginLeft = 8f;

            gearRow = Ui.Box(card, true);
            gearRow.style.marginTop = 8f;

            rotorRow = Ui.Box(card, true);
            rotorRow.style.marginTop = 8f;
            Ui.Text(rotorRow, "ROTOR", 11f, Ui.Dim, true).style.width = 78f;
            Bar(rotorRow, 8f, out rotorFill).style.flexGrow = 1f;
            rotorText = Ui.Text(rotorRow, "100%", 14f, Ui.Ink, true);
            rotorText.style.width = 46f;
            rotorText.style.unityTextAlign = TextAnchor.MiddleRight;
        }

        Label powerName, rotorText;
        VisualElement rotorRow, rotorFill;

        void BuildEngines()
        {
            var card = Corner(root, -1f, 18f, -1f, 18f);
            engineRow = Ui.Box(card, true);
            engineRow.style.alignItems = Align.FlexStart;
            airframe = Ui.Text(card, "", 13f, Ui.Good, true);
            airframe.style.marginTop = 8f;
            airframe.style.unityTextAlign = TextAnchor.MiddleCenter;
        }

        /// <summary>The gauges and gear lamps depend on the aircraft, so they are rebuilt with each new one.</summary>
        void Fit(Aircraft a)
        {
            built = a;
            Choose(-1, 0);
            engineRow.Clear();
            engines.Clear();
            int count = a.engineRunning.Length;
            float wide = count > 3 ? 98f : 112f;
            var found = new EngineColumn[count];
            foreach (int e in a.frame.gaugeOrder)
            {
                var column = new EngineColumn();
                var box = Ui.Box(engineRow);
                box.style.width = wide;
                box.style.alignItems = Align.Center;
                column.name = Ui.Text(box, a.frame.engineNames[e], 12f, Ui.Dim, true);
                column.n1 = new Dial(box, 100f, "N1 %");
                var egtLine = Ui.Box(box, true);
                Ui.Text(egtLine, "EGT", 11f, Ui.Dim, true).style.marginRight = 5f;
                column.egt = Ui.Text(egtLine, "", 13f, Ui.Ink, true);
                var track = Bar(box, 5f, out column.egtFill);
                track.style.width = 84f;
                track.style.marginTop = 2f;
                column.flow = Ui.Text(box, "", 11f, Ui.Dim);
                column.flow.style.marginTop = 4f;
                column.shake = Ui.Text(box, "", 11f, Ui.Dim);
                column.state = Ui.Text(box, "", 12f, Ui.Good, true);
                column.state.style.marginTop = 4f;
                column.state.Pad(8f, 2f);
                column.state.Round(5f);
                column.shownN1 = 22f;
                column.shownEgt = 420f;
                found[e] = column;
            }
            engines.AddRange(found);

            gearRow.Clear();
            lamps.Clear();
            bool heli = a.frame.helicopter;
            powerName.text = heli ? "COLLECTIVE" : "THROTTLE";
            flapRow.Show(!heli);
            rotorRow.Show(heli);
            Help(heli);
            Ui.Text(gearRow, heli ? "SKIDS" : "GEAR", 11f, Ui.Dim, true).style.width = 78f;
            for (int l = 0; l < a.frame.gear.Count; l++)
            {
                var lamp = Ui.Text(gearRow, heli ? (l == 0 ? "L" : "R") : l == 0 ? "NOSE" : l == 1 ? "L" : l == 2 ? "R" : "CTR", 11f, Ui.Ink, true);
                lamp.style.width = 46f;
                lamp.style.marginRight = 4f;
                lamp.style.unityTextAlign = TextAnchor.MiddleCenter;
                lamp.Pad(0f, 3f);
                lamp.Round(5f);
                lamps.Add(lamp);
            }

            for (int i = 0; i < 4; i++) notches[i].text = a.frame.flapNames[i];
            planeButton.text = "Fly the " + Airframe.CallName(Airframe.Next(a.frame.type));
        }

        void BuildTop()
        {
            var stack = Ui.Box(root);
            stack.style.position = Position.Absolute;
            stack.style.top = 64f;
            stack.style.left = stack.style.right = 0f;
            stack.style.alignItems = Align.Center;
            notice = Ui.Text(stack, "", 24f, Ui.Ink, true);
            alarms = Ui.Box(stack);
            alarms.style.alignItems = Align.Center;

            var keys = Ui.Box(root, true);
            keys.style.position = Position.Absolute;
            keys.style.top = 14f;
            keys.style.right = 18f;
            Ui.Press(keys, "Failures  (Tab)", ToggleFailures).style.marginRight = 8f;
            Ui.Press(keys, "Menu  (Esc)", ToggleMenu);

            hint = Ui.Text(root, "H  controls", 13f, new Color(1f, 1f, 1f, 0.7f), true);
            hint.style.position = Position.Absolute;
            hint.style.left = 20f;
            hint.style.top = 16f;
        }

        void BuildHelp()
        {
            help = Corner(root, 18f, -1f, 44f, -1f);
            help.style.width = 330f;
            Help(false);
        }

        /// <summary>The list of keys, which is its own thing for the helicopter.</summary>
        void Help(bool heli)
        {
            help.Clear();
            string[,] lines = heli ? new[,]
            {
                { "Shift / Ctrl", "climb / descend" }, { "W / S", "fly forward / back" }, { "A / D", "sideways, bank" }, { "Q / E", "turn" },
                { "let go", "it levels, stops and hovers" }, { "C", "camera" }, { "Mouse drag, wheel", "look, zoom" },
                { "Tab", "failures menu" }, { "Esc", "menu" }, { "P / T", "freeze / slow motion" },
                { "B / K / J", "break up, lose engine / blade" }, { "N", "other aircraft" }, { "R", "new aircraft" },
                { "Backspace", "repair the ground" }, { "I", "see inside" }, { "H", "hide this" }
            } : new[,]
            {
                { "W / S", "nose down / up" }, { "A / D", "roll" }, { "Q / E", "rudder" }, { "Shift / Ctrl", "throttle" },
                { "G", "landing gear" }, { "F / V", "flaps down / up" }, { "X", "spoilers" }, { "Space", "wheel brakes" },
                { "C", "camera" }, { "Mouse drag, wheel", "look, zoom" }, { "Tab", "failures menu" }, { "Esc", "menu" },
                { "P / T", "freeze / slow motion" }, { "B / K / J", "break up, lose engine / blade" }, { "N", "other plane" },
                { "R", "new aircraft" }, { "Backspace", "repair the ground" }, { "I", "see inside the plane" }, { "H", "hide this" }
            };
            for (int i = 0; i < lines.GetLength(0); i++)
            {
                var row = Ui.Box(help, true);
                Ui.Text(row, lines[i, 0], 13f, Ui.Accent, true).style.width = 136f;
                Ui.Text(row, lines[i, 1], 13f, Ui.Ink);
            }
        }

        void BuildMenu()
        {
            menu = new VisualElement();
            menu.style.position = Position.Absolute;
            menu.style.left = menu.style.right = menu.style.top = menu.style.bottom = 0f;
            menu.style.backgroundColor = new Color(0.01f, 0.02f, 0.04f, 0.62f);
            menu.style.alignItems = Align.Center;
            menu.style.justifyContent = Justify.Center;
            root.Add(menu);

            var card = Ui.Card(menu);
            card.style.width = 340f;
            card.Pad(22f, 20f);
            var title = Ui.Text(card, "PAUSED", 28f, Ui.Ink, true);
            title.style.unityTextAlign = TextAnchor.MiddleCenter;
            title.style.marginBottom = 14f;

            Ui.Press(card, "Resume", ToggleMenu, Ui.Accent);
            Ui.Press(card, "Restart flight", () => { game.Restart(); ToggleMenu(); });
            planeButton = Ui.Press(card, "Fly the DC-10", () => { game.NextPlane(); ToggleMenu(); });
            Ui.Press(card, "Failures", () => { ToggleMenu(); if (!FailuresOpen) ToggleFailures(); });
            slowButton = Ui.Press(card, "Slow motion: off", () => game.SlowMotion = !game.SlowMotion);
            Ui.Press(card, "Repair the ground", () => game.RepairGround());
            Ui.Press(card, "Controls", () => { ToggleMenu(); helpTimer = 0f; help.Show(true); });

            var sound = Ui.Box(card, true);
            sound.style.marginTop = sound.style.marginBottom = 8f;
            Ui.Text(sound, "Volume", 14f, Ui.Dim, true).style.width = 80f;
            var slider = new Slider(0f, 1f) { value = AudioListener.volume, focusable = false };
            slider.style.flexGrow = 1f;
            slider.RegisterValueChangedCallback(change => AudioListener.volume = change.newValue);
            sound.Add(slider);

            Ui.Press(card, "Quit", () => game.Quit(), Ui.Bad);
            menu.Show(false);
        }

        void BuildFailures()
        {
            failures = Corner(root, -1f, 18f, 60f, -1f);
            failures.style.width = 300f;
            var head = Ui.Box(failures, true);
            Ui.Text(head, "FAILURES", 18f, Ui.Ink, true).style.flexGrow = 1f;
            Ui.Press(head, "Close", ToggleFailures);

            var modes = Ui.Box(failures, true);
            selectButton = Half(modes, "Select mode: ON", () => SetSelecting(!Selecting), Ui.Accent);
            freezeButton = Half(modes, "Freeze time: off", () => game.Frozen = !game.Frozen);

            picked = Ui.Text(failures, "", 17f, Ui.Warn, true);
            picked.style.marginTop = 10f;
            pickedState = Ui.Text(failures, "", 12f, Ui.Dim);
            pickedState.style.whiteSpace = WhiteSpace.Normal;
            options = Ui.Box(failures);
            options.style.marginTop = 4f;

            var all = Ui.Text(failures, "WHOLE AIRCRAFT", 11f, Ui.Dim, true);
            all.style.marginTop = 12f;
            var first = Ui.Box(failures, true);
            Half(first, "Hydraulics fail", () => game.Aircraft.LoseHydraulics());
            Half(first, "Engines flame out", () =>
            {
                for (int e = 0; e < game.Aircraft.engineRunning.Length; e++) game.Aircraft.Flameout(e);
            });
            var second = Ui.Box(failures, true);
            Half(second, "Break up", () => game.BreakUp(), Ui.Bad);
            Half(second, "New aircraft", () => game.Restart(), Ui.Good);
            failures.Show(false);
        }

        /// <summary>Two of these share a row, which keeps the failures panel clear of the engine gauges.</summary>
        static Button Half(VisualElement row, string words, Action click, Color? tint = null)
        {
            var button = Ui.Press(row, words, click, tint);
            button.style.flexGrow = 1f;
            button.style.flexBasis = 0f;
            button.style.fontSize = 13f;
            button.Pad(3f, 8f);
            if (row.childCount > 1) button.style.marginLeft = 6f;
            return button;
        }

        // ------------------------------------------------------------ every frame
        public void Update(float dt)
        {
            Rescale();
            Aircraft a = game.Aircraft;
            if (a != built) Fit(a);

            // the older jets show indicated airspeed, so their numbers match the real ones
            speed.text = (a.airspeed * a.frame.iasScale * 1.944f).ToString("0");
            speed.style.color = a.Stalling ? Ui.Bad : Ui.Ink;
            altitude.text = (Mathf.Max(a.altitude, 0) * 3.281f).ToString("#,0");
            bool diving = a.altitude < 90f && a.verticalSpeed < -8f;
            altitude.style.color = diving ? Ui.Bad : Ui.Ink;
            climb.text = (a.verticalSpeed * 196.85f).ToString("+#,0;-#,0;0");
            heading.text = ((a.heading * Mathf.Rad2Deg + 360f) % 360f).ToString("000");
            load.text = a.gLoad.ToString("0.0");
            load.style.color = Mathf.Abs(a.gLoad) > 2.5f ? Ui.Warn : Ui.Ink;
            throttle.text = (a.throttle * 100f).ToString("0") + "%";
            throttleFill.style.width = Length.Percent(a.throttle * 100f);
            if (a.frame.helicopter)
            {
                rotorText.text = (a.rotorSpeed * 100f).ToString("0") + "%";
                rotorFill.style.width = Length.Percent(Mathf.Clamp01(a.rotorSpeed) * 100f);
                rotorFill.style.backgroundColor = a.bladesLeft < 4 || a.rotorSpeed < 0.8f ? Ui.Bad : Ui.Accent;
            }

            for (int i = 0; i < notches.Count; i++)
            {
                bool set = i == a.flapSetting;
                notches[i].style.color = set ? Color.black : Ui.Dim;
                notches[i].style.backgroundColor = set ? Ui.Accent : new Color(1f, 1f, 1f, 0.07f);
            }
            spoilers.style.visibility = a.speedBrake || a.spoilers > 0.05f ? Visibility.Visible : Visibility.Hidden;

            for (int l = 0; l < lamps.Count; l++)
            {
                float up = a.LegPosition(l);
                bool damaged = !a.legAttached[l] || a.GearBuckled(l), moving = up > 0.001f && up < 0.999f, down = up <= 0.001f;
                lamps[l].style.backgroundColor = damaged ? Ui.Bad : a.GearJammed(l) || moving ? Ui.Warn : down ? Ui.Good : new Color(1f, 1f, 1f, 0.07f);
                lamps[l].style.color = damaged || a.GearJammed(l) || moving || down ? Color.black : Ui.Dim;
            }

            for (int e = 0; e < engines.Count; e++) Engine(a, e, dt);
            airframe.text = a.brokenCount == 0 ? "AIRFRAME INTACT" : "AIRFRAME  " + a.brokenCount + " FAILURES";
            airframe.style.color = a.brokenCount == 0 ? Ui.Good : Ui.Bad;

            Warnings(a, diving);

            notice.text = game.Frozen && !MenuOpen ? "TIME FROZEN" : game.SlowMotion ? "SLOW MOTION"
                : a.brokenCount > 60 && a.airspeed < 8f ? "Press R for a new aircraft" : "";
            notice.Show(notice.text.Length > 0);

            slowButton.text = "Slow motion: " + (game.SlowMotion ? "on" : "off");
            freezeButton.text = "Freeze time: " + (game.Frozen ? "on" : "off");

            if (helpTimer > 0f)
            {
                helpTimer -= Mathf.Min(Time.unscaledDeltaTime, 0.05f);   // the loading hitch must not use it up
                if (helpTimer <= 0f) help.Show(false);
            }
            if (FailuresOpen && helpTimer > 0f)       // only the start-up help gets out of the way
            {
                helpTimer = 0f;
                help.Show(false);
            }
            hint.Show(help.style.display == DisplayStyle.None);

            if (FailuresOpen) Options(a);
        }

        void Engine(Aircraft a, int e, float dt)
        {
            EngineColumn column = engines[e];
            bool lost = a.EngineGone(e), running = a.engineRunning[e];
            EngineSpec spec = a.frame.engines[e];
            float hurt = 0f, licking = 0f;
            for (int i = spec.start; i < spec.start + spec.count; i++)
            {
                hurt += a.damage[i];
                licking += a.aflame[i];
            }
            bool alight = !lost && (a.EngineBurning(e) && running || licking / spec.count > 0.2f);

            bool broken = a.FanGone(e), surging = a.Surging(e);
            float n1 = lost ? 0f : running ? 22f + 80f * a.spool[e] : Mathf.Min(a.airspeed * 0.12f, broken ? 9f : 28f);
            float egt = lost ? 0f : running ? 420f + 480f * a.spool[e] : 60f;
            if (alight) egt += 320f;
            if (surging)
            {
                n1 *= UnityEngine.Random.Range(0.55f, 1f);          // the needle jumps with every bang
                egt += 330f;
            }
            column.shownN1 = Mathf.Lerp(column.shownN1, n1, Mathf.Clamp01(dt * 3f));
            column.shownEgt = Mathf.Lerp(column.shownEgt, egt, Mathf.Clamp01(dt * 0.9f));

            Color tone = lost || !running ? Ui.Dim : column.shownN1 > 99f ? Ui.Warn : Ui.Good;
            column.n1.Set(column.shownN1 / 115f, 104f / 115f, tone);
            column.n1.reading.text = lost ? "--" : column.shownN1.ToString("0.0");
            column.egt.text = lost ? "--" : column.shownEgt.ToString("0") + "°";
            Color heat = column.shownEgt > 950f ? Ui.Bad : column.shownEgt > 880f ? Ui.Warn : Ui.Good;
            column.egt.style.color = lost ? Ui.Dim : column.shownEgt > 950f ? Ui.Bad : Ui.Ink;
            column.egtFill.style.width = Length.Percent(Mathf.Clamp01(column.shownEgt / 1100f) * 100f);
            column.egtFill.style.backgroundColor = heat;

            // tonnes of fuel an hour: a big fan burns far more than a small one
            float flow = !running || lost ? 0f : a.frame.flowIdle + a.frame.flowRange * a.spool[e];
            column.flow.text = "FF " + flow.ToString("0.0") + " t/h";
            float vibration = lost ? 0f : 0.4f + hurt / spec.count * 25f + (alight ? 2.4f : 0f) + (running ? a.spool[e] * 0.6f : 0f)
                + (broken && !lost ? 3.8f : 0f) + (surging ? 2.5f : 0f);
            column.shake.text = "VIB " + Mathf.Min(vibration, 5f).ToString("0.0");
            column.shake.style.color = vibration > 2.5f ? Ui.Bad : vibration > 1.5f ? Ui.Warn : Ui.Dim;

            string state = lost ? "GONE" : alight ? "FIRE" : broken ? "BROKEN" : surging ? "SURGE" : !running ? "FAILED"
                : a.InletGone(e) ? "NO INLET" : "RUNNING";
            column.state.text = state;
            bool bad = state != "RUNNING";
            column.state.style.color = bad ? Color.black : Ui.Good;
            column.state.style.backgroundColor = bad ? Ui.Bad : new Color(Ui.Good.r, Ui.Good.g, Ui.Good.b, 0.14f);
        }

        void Warnings(Aircraft a, bool diving)
        {
            var wanted = new List<string>();
            if (a.Stalling) wanted.Add("STALL");
            if (a.frame.helicopter)
            {
                if (!a.RotorAttached) wanted.Add("ROTOR GONE");
                else if (a.bladesLeft < 4) wanted.Add("ROTOR BLADE LOST");
                if (a.tailRotorLost && a.RotorAttached && a.bladesLeft == 4) wanted.Add("TAIL ROTOR LOST: hold Ctrl and put it down");
                if (!a.engineRunning[0] && !a.grounded) wanted.Add("ENGINE OUT: autorotating, steer for open ground");
                if (a.hydraulicsLost) wanted.Add("HYDRAULICS LOST: it no longer steadies itself");
            }
            if (diving && a.LegPosition(0) > 0.5f) wanted.Add("PULL UP");
            for (int e = 0; e < engines.Count; e++)
                if (engines[e].state.text == "FIRE")
                {
                    string who = engines[e].name.text;       // "ENGINE 1", or just "LEFT" on the DC-10
                    wanted.Add((who.StartsWith("ENGINE") ? who : who + " ENGINE") + " FIRE");
                }
            if (a.hydraulicsLost && !a.frame.helicopter) wanted.Add("HYDRAULICS LOST: turn with Q / E, climb or sink with the throttle");
            if (a.frame.slats && a.flapSetting > 0 && a.altitude > 5f)
            {
                if (a.EngineGone(0)) wanted.Add("LEFT OUTBOARD SLATS RETRACTED: keep your speed up");
                if (a.EngineGone(1)) wanted.Add("RIGHT OUTBOARD SLATS RETRACTED: keep your speed up");
            }

            string all = string.Join("|", wanted);
            if (all == alarmsShown) return;
            alarmsShown = all;
            alarms.Clear();
            foreach (string words in wanted)
            {
                var alarm = Ui.Text(alarms, words, 18f, Color.white, true);
                alarm.style.backgroundColor = new Color(0.72f, 0.08f, 0.06f, 0.85f);
                alarm.style.marginTop = 6f;
                alarm.Pad(14f, 5f);
                alarm.Round(7f);
            }
        }

        void Options(Aircraft a)
        {
            // a few times a second is plenty, and a button must not be replaced while it is being clicked
            optionsWait -= Time.unscaledDeltaTime;
            if (optionsWait > 0f) return;
            optionsWait = 0.25f;

            var list = Selected < 0 ? new List<Failure>() : FailureList.For(Selected, selectedRest, a, game.View, game.Effects);
            picked.text = Selected < 0 ? (Selecting ? "Click a part of the plane" : "Turn select mode on") : Parts.Title(Selected, a.frame);
            string state = Selected < 0 ? "Right-drag still turns the camera."
                : a.SurfaceGone(Selected) ? "Torn off." : a.SurfaceJammed(Selected) ? "Jammed." : list.Count == 0 ? "Nothing left to break here." : "";
            pickedState.text = state;
            pickedState.Show(state.Length > 0);

            string labels = Selected.ToString();
            foreach (Failure failure in list) labels += "|" + failure.label;
            if (labels == optionsShown) return;
            optionsShown = labels;
            options.Clear();
            VisualElement row = null;
            for (int i = 0; i < list.Count; i++)
            {
                Action apply = list[i].apply;
                Action press = () => { apply(); optionsWait = 0f; optionsShown = null; };
                if (list.Count <= 3) Ui.Press(options, list[i].label, press, Ui.Warn);
                else
                {
                    // two to a row when there is a lot to choose from
                    if (i % 2 == 0) row = Ui.Box(options, true);
                    Half(row, list[i].label, press, Ui.Warn);
                }
            }
        }
    }
}
