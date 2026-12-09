using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.UIElements;

namespace PlaneCrash
{
    /// <summary>Everything drawn over the game: the start menu, instruments, engine gauges, warnings and the menus.</summary>
    public class Hud : IDisposable
    {
        class EngineColumn
        {
            public Label name, egt, flow, shake, state;
            public Dial n1;
            public VisualElement egtFill;
            public float shownN1, shownEgt;
        }

        public bool MenuOpen { get; private set; }
        public bool FailuresOpen { get; private set; }
        public bool LobbyOpen { get; private set; }
        public bool Selecting { get; private set; }
        public int Selected { get; private set; } = -1;
        public Lobby Lobby { get; private set; }
        float3 selectedRest;

        readonly Game game;
        readonly GameObject holder;
        readonly PanelSettings settings;
        readonly VisualElement root;

        VisualElement hint, flight, help, menu, failures, alarms, gearRow, flapRow, throttleFill, engineRow, options, rotorRow, rotorFill;
        Label speed, altitude, climb, climbArrow, load, throttle, spoilers, airframe, notice, picked, pickedState, planeName;
        Label powerName, rotorText, menuTitle, menuStatus;
        Horizon horizon;
        HeadingTape compass;
        Button selectButton, freezeButton, slowButton, weatherButton, clockButton, cycleButton;
        readonly List<EngineColumn> engines = new List<EngineColumn>();
        readonly List<Label> lamps = new List<Label>();
        readonly List<Label> notches = new List<Label>();
        Aircraft built;
        string optionsShown, alarmsShown;
        float helpTimer = 20f, optionsWait, pulse;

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
            root.Typeface(Ui.Face.Regular);


            flight = Ui.Box(root);
            flight.Fill();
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
        public void OpenLobby(PlaneType type, StartAt start)
        {
            if (MenuOpen) ToggleMenu();
            if (FailuresOpen) ToggleFailures();
            Lobby?.Root.RemoveFromHierarchy();
            Lobby = new Lobby(root, type, start, t => game.Preview(t), s => game.Fly(s));
            LobbyOpen = true;
            flight.Show(false);
            Lobby.Root.style.opacity = 0f;
            Lobby.Root.schedule.Execute(() => { Lobby.Root.Ease(0.5f); Lobby.Root.style.opacity = 1f; }).StartingIn(16);
        }

        public void CloseLobby()
        {
            if (!LobbyOpen) return;
            LobbyOpen = false;
            Lobby.Root.RemoveFromHierarchy();
            Lobby = null;
            flight.Show(true);
            helpTimer = 12f;
            help.Show(true);
        }

        public void ToggleMenu()
        {
            if (LobbyOpen) return;
            MenuOpen = !MenuOpen;
            menu.Show(MenuOpen);
            flight.Show(!MenuOpen);          // the menu has the screen to itself
            if (MenuOpen)
            {
                menu.style.opacity = 0f;
                menu.schedule.Execute(() => menu.style.opacity = 1f).StartingIn(16);
                Aircraft a = game.Aircraft;
                menuTitle.text = PlaneInfo.Of(a.frame.type).name;
            }
        }

        public void ToggleFailures()
        {
            if (LobbyOpen) return;
            FailuresOpen = !FailuresOpen;
            failures.Show(FailuresOpen);
            SetSelecting(FailuresOpen);
        }

        /// <summary>Escape backs out of whatever is open, one step at a time.</summary>
        public void Back()
        {
            if (LobbyOpen) return;
            if (MenuOpen) ToggleMenu();
            else if (FailuresOpen) ToggleFailures();
            else ToggleMenu();
        }

        /// <summary>Hides every panel, for taking pictures of the aircraft.</summary>
        public void Hidden(bool hidden) => root.Show(!hidden);

        public void ToggleHelp()
        {
            helpTimer = 0f;
            help.Show(!help.Shown());
        }

        void SetSelecting(bool on)
        {
            Selecting = on;
            selectButton.text = on ? "Select parts: ON" : "Select parts: OFF";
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

        /// <summary>A labelled number on one side of the horizon: big reading, small units, a second line under it.</summary>
        static Label Readout(VisualElement parent, string caption, string units, bool right, out Label small, out Label smallCaption, string smallName)
        {
            var box = Ui.Box(parent);
            box.style.width = 92f;
            box.style.alignItems = right ? Align.FlexStart : Align.FlexEnd;
            box.style.paddingLeft = right ? 10f : 0f;
            box.style.paddingRight = right ? 0f : 10f;
            Ui.Caption(box, caption, null, 9f);
            var big = Ui.Number(box, "0", 25f);
            big.style.marginTop = 1f;
            var unit = Ui.Caption(box, units, Ui.Faint, 8.5f);
            unit.style.marginTop = -2f;
            var line = Ui.Box(box, true);
            line.style.marginTop = 7f;
            smallCaption = Ui.Caption(line, smallName, Ui.Dim, 8.5f);
            smallCaption.style.marginRight = 5f;
            small = Ui.Number(line, "0", 12f, Ui.Data);
            return big;
        }

        static Label RowName(VisualElement row, string words)
        {
            var label = Ui.Caption(row, words, null, 9f);
            label.style.width = 74f;
            return label;
        }

        void BuildInstruments()
        {
            var card = Corner(flight, 18f, -1f, -1f, 18f);
            card.style.width = 340f;
            card.Pad(13f, 11f);

            var top = Ui.Box(card, true);
            top.style.justifyContent = Justify.Center;
            speed = Readout(top, "Airspeed", "knots", false, out load, out _, "G");
            horizon = new Horizon(top, 128f);
            altitude = Readout(top, "Altitude", "feet", true, out climb, out climbArrow, "V/S");

            var tapeRow = Ui.Box(card, true);
            tapeRow.style.justifyContent = Justify.Center;
            tapeRow.style.marginTop = 6f;
            compass = new HeadingTape(tapeRow, 300f);

            var rule = Ui.Box(card);
            rule.style.height = 1f;
            rule.style.backgroundColor = Ui.Line;
            rule.style.marginTop = 6f;
            rule.style.marginBottom = 8f;

            var power = Ui.Box(card, true);
            powerName = RowName(power, "Thrust");
            Ui.Bar(power, 5f, out throttleFill, Ui.Accent).style.flexGrow = 1f;
            throttle = Ui.Number(power, "0%", 11f);
            throttle.style.width = 40f;
            throttle.style.unityTextAlign = TextAnchor.MiddleRight;

            flapRow = Ui.Box(card, true);
            flapRow.style.marginTop = 7f;
            RowName(flapRow, "Flaps");
            for (int i = 0; i < 4; i++)
            {
                var notch = Ui.Text(flapRow, i.ToString(), 10f, Ui.Dim, Ui.Face.Mono);
                notch.style.width = 30f;
                notch.style.unityTextAlign = TextAnchor.MiddleCenter;
                notch.style.marginRight = 3f;
                notch.Pad(0f, 2f);
                notch.Round(6f);
                notch.Ease(0.15f);
                notches.Add(notch);
            }
            Ui.Grow(flapRow);
            spoilers = Ui.Caption(flapRow, "Spoilers", Color.black, 8.5f);
            spoilers.style.backgroundColor = Ui.Warn;
            spoilers.Pad(7f, 3f);
            spoilers.Round(6f);

            gearRow = Ui.Box(card, true);
            gearRow.style.marginTop = 7f;

            rotorRow = Ui.Box(card, true);
            rotorRow.style.marginTop = 7f;
            RowName(rotorRow, "Rotor");
            Ui.Bar(rotorRow, 5f, out rotorFill).style.flexGrow = 1f;
            rotorText = Ui.Number(rotorRow, "100%", 11f);
            rotorText.style.width = 40f;
            rotorText.style.unityTextAlign = TextAnchor.MiddleRight;
        }

        void BuildEngines()
        {
            var card = Corner(flight, -1f, 22f, -1f, 22f);
            card.Pad(16f, 14f);
            var head = Ui.Box(card, true);
            head.style.marginBottom = 8f;
            Ui.Caption(head, "Engines").style.flexGrow = 1f;
            airframe = Ui.Caption(head, "", Ui.Good, 9.5f);
            airframe.Pad(8f, 3f);
            airframe.Round(6f);
            engineRow = Ui.Box(card, true);
            engineRow.style.alignItems = Align.FlexStart;
        }

        /// <summary>The gauges and gear lamps depend on the aircraft, so they are rebuilt with each new one.</summary>
        void Fit(Aircraft a)
        {
            built = a;
            Choose(-1, 0);
            engineRow.Clear();
            engines.Clear();
            int count = a.engineRunning.Length;
            float wide = count > 3 ? 100f : 114f;
            var found = new EngineColumn[count];
            foreach (int e in a.frame.gaugeOrder)
            {
                var column = new EngineColumn();
                var box = Ui.Box(engineRow);
                box.style.width = wide;
                box.style.alignItems = Align.Center;
                if (engineRow.childCount > 1)
                {
                    box.style.borderLeftWidth = 1f;
                    box.style.borderLeftColor = Ui.Line;
                }
                column.name = Ui.Caption(box, a.frame.engineNames[e], Ui.Ink, 10f);
                column.n1 = new Dial(box, 92f, "N1 %");
                var egtLine = Ui.Box(box, true);
                egtLine.style.marginTop = 2f;
                Ui.Caption(egtLine, "EGT", Ui.Dim, 9f).style.marginRight = 6f;
                column.egt = Ui.Number(egtLine, "", 12f);
                var track = Ui.Bar(box, 4f, out column.egtFill);
                track.style.width = 76f;
                track.style.marginTop = 4f;
                var numbers = Ui.Box(box, true);
                numbers.style.marginTop = 6f;
                column.flow = Ui.Text(numbers, "", 10f, Ui.Dim, Ui.Face.MonoLight);
                column.flow.style.marginRight = 6f;
                column.shake = Ui.Text(numbers, "", 10f, Ui.Dim, Ui.Face.MonoLight);
                column.state = Ui.Caption(box, "", Ui.Good, 9.5f);
                column.state.style.marginTop = 8f;
                column.state.Pad(9f, 3f);
                column.state.Round(6f);
                column.shownN1 = 22f;
                column.shownEgt = 420f;
                found[e] = column;
            }
            engines.AddRange(found);

            gearRow.Clear();
            lamps.Clear();
            bool heli = a.frame.helicopter;
            powerName.text = heli ? "COLLECTIVE" : "THRUST";
            flapRow.Show(!heli);
            rotorRow.Show(heli);
            Help(heli);
            RowName(gearRow, heli ? "Skids" : "Gear");
            for (int l = 0; l < a.frame.gear.Count; l++)
            {
                var lamp = Ui.Caption(gearRow, heli ? (l == 0 ? "L" : "R") : l == 0 ? "Nose" : l == 1 ? "L" : l == 2 ? "R" : "Ctr", Ui.Ink, 8.5f);
                lamp.style.width = 40f;
                lamp.style.marginRight = 3f;
                lamp.style.unityTextAlign = TextAnchor.MiddleCenter;
                lamp.Pad(0f, 3f);
                lamp.Round(6f);
                lamp.Ease(0.2f);
                lamps.Add(lamp);
            }

            for (int i = 0; i < 4; i++) notches[i].text = a.frame.flapNames[i];
            planeName.text = PlaneInfo.Of(a.frame.type).name;
        }

        void BuildTop()
        {
            var chip = Ui.Box(flight, true);
            chip.style.position = Position.Absolute;
            chip.style.left = 24f;
            chip.style.top = 20f;
            var mark = Ui.Box(chip);
            mark.style.width = mark.style.height = 12f;
            mark.style.backgroundColor = Ui.Accent;
            mark.Round(3f);
            mark.style.rotate = new Rotate(45f);
            planeName = Ui.Text(chip, "", 15f, Ui.Ink, Ui.Face.Strong);
            planeName.style.marginLeft = 12f;
            planeName.style.letterSpacing = 1.5f;
            hint = Ui.Box(chip, true);
            hint.style.marginLeft = 18f;
            Ui.Key(hint, "H");
            Ui.Text(hint, "Controls", 12f, Ui.Faint, Ui.Face.Regular).style.marginLeft = 7f;

            var stack = Ui.Box(flight);
            stack.style.position = Position.Absolute;
            stack.style.top = 70f;
            stack.style.left = stack.style.right = 0f;
            stack.style.alignItems = Align.Center;
            notice = Ui.Caption(stack, "", Ui.Ink, 13f);
            notice.style.backgroundColor = Ui.Glass;
            notice.Border(1f, Ui.Edge);
            notice.Round(20f);
            notice.Pad(16f, 7f);
            alarms = Ui.Box(stack);
            alarms.style.alignItems = Align.Center;

            var keys = Ui.Box(flight, true);
            keys.style.position = Position.Absolute;
            keys.style.top = 16f;
            keys.style.right = 22f;
            KeyButton(keys, "Failures", "TAB", ToggleFailures).style.marginRight = 8f;
            KeyButton(keys, "Menu", "ESC", ToggleMenu);
        }

        /// <summary>A glass button with its keyboard key beside the words.</summary>
        static Button KeyButton(VisualElement parent, string words, string key, Action click)
        {
            var b = Ui.Press(parent, "", click);
            b.style.flexDirection = FlexDirection.Row;
            b.style.alignItems = Align.Center;
            b.style.backgroundColor = Ui.Glass;
            b.Pad(12f, 7f);
            Ui.Text(b, words, 13f, Ui.Ink, Ui.Face.Strong).style.marginRight = 9f;
            Ui.Key(b, key);
            return b;
        }

        void BuildHelp()
        {
            help = Corner(flight, 22f, -1f, 58f, -1f);
            help.style.width = 320f;
            Help(false);
        }

        /// <summary>The list of keys, which is its own thing for the helicopter.</summary>
        void Help(bool heli)
        {
            help.Clear();
            help.Lift();
            var head = Ui.Box(help, true);
            head.style.marginBottom = 8f;
            Ui.Caption(head, "Controls", Ui.Accent).style.flexGrow = 1f;
            Ui.Key(head, "H");
            Ui.Text(head, "hide", 11f, Ui.Faint, Ui.Face.Regular).style.marginLeft = 6f;
            string[,] lines = heli ? new[,]
            {
                { "Shift / Ctrl", "climb / descend" }, { "W / S", "fly forward / back" }, { "A / D", "sideways, bank" }, { "Q / E", "turn" },
                { "let go", "it levels, stops and hovers" }, { "C", "camera" }, { "Mouse", "drag to look, wheel to zoom" },
                { "Tab", "failures" }, { "Esc", "menu, change aircraft" }, { "P / T", "freeze / slow motion" },
                { "B / K / J", "break up, lose engine / blade" }, { "R", "restart" },
                { "Backspace", "repair the ground" }, { "I", "see inside" }
            } : new[,]
            {
                { "W / S", "nose down / up" }, { "A / D", "roll" }, { "Q / E", "rudder" }, { "Shift / Ctrl", "throttle" },
                { "G", "landing gear" }, { "F / V", "flaps down / up" }, { "X", "spoilers" }, { "Space", "wheel brakes" },
                { "C", "camera" }, { "Mouse", "drag to look, wheel to zoom" }, { "Tab", "failures" }, { "Esc", "menu, change aircraft" },
                { "P / T", "freeze / slow motion" }, { "B / K / J", "break up, lose engine / blade" },
                { "R", "restart" }, { "Backspace", "repair the ground" }, { "I", "see inside the plane" }
            };
            for (int i = 0; i < lines.GetLength(0); i++)
            {
                var row = Ui.Box(help, true);
                row.style.marginTop = 3f;
                var keys = Ui.Text(row, lines[i, 0], 11.5f, Ui.Data, Ui.Face.Mono);
                keys.style.width = 118f;
                Ui.Text(row, lines[i, 1], 12.5f, Ui.Ink.Alpha(0.85f), Ui.Face.Regular);
            }
        }

        void BuildMenu()
        {
            menu = new VisualElement();
            menu.Fill();
            menu.style.backgroundColor = new Color(0.01f, 0.015f, 0.025f, 0.35f);
            menu.Ease(0.25f);
            root.Add(menu);
            var shade = Ui.Box(menu);
            shade.Fill();
            shade.Picture(Ui.FadeLeft);
            var edges = Ui.Box(menu);
            edges.Fill();
            edges.Picture(Ui.Vignette);

            var column = Ui.Box(menu);
            column.pickingMode = PickingMode.Position;
            column.style.position = Position.Absolute;
            column.style.left = 80f;
            column.style.top = 0f;
            column.style.bottom = 0f;
            column.style.width = 400f;
            column.style.justifyContent = Justify.Center;

            Ui.Caption(column, "Paused", Ui.Accent, 11f);
            menuTitle = Ui.Text(column, "", 56f, Ui.Ink, Ui.Face.Strong);
            menuTitle.style.letterSpacing = -1.5f;
            menuTitle.style.marginLeft = -2f;
            menuStatus = Ui.Text(column, "", 13f, Ui.Dim, Ui.Face.Regular);
            menuStatus.style.marginBottom = 26f;

            Ui.MenuItem(column, "Resume", ToggleMenu, "ESC");
            Ui.MenuItem(column, "Restart flight", () => { game.Restart(); ToggleMenu(); }, "R");
            Ui.MenuItem(column, "Change aircraft", () => game.OpenLobby());
            Ui.MenuItem(column, "Failures", () => { ToggleMenu(); if (!FailuresOpen) ToggleFailures(); }, "TAB");
            Ui.MenuItem(column, "Repair the ground", () => game.RepairGround(), "⌫");
            Ui.MenuItem(column, "Controls", () => { ToggleMenu(); helpTimer = 0f; help.Show(true); }, "H");

            var settingsBox = Ui.Box(column);
            settingsBox.style.marginTop = 22f;
            settingsBox.style.marginBottom = 18f;
            settingsBox.style.paddingTop = 18f;
            settingsBox.style.borderTopWidth = 1f;
            settingsBox.style.borderTopColor = Ui.Line;
            var sound = Ui.Box(settingsBox, true);
            Ui.Caption(sound, "Volume").style.width = 110f;
            Ui.Slide(sound, AudioListener.volume, v => AudioListener.volume = v);
            var slow = Ui.Box(settingsBox, true);
            slow.style.marginTop = 12f;
            Ui.Caption(slow, "Slow motion").style.width = 110f;
            slowButton = Ui.Press(slow, "Off", () => game.SlowMotion = !game.SlowMotion);
            slowButton.style.width = 80f;
            slowButton.Pad(10f, 5f);
            slowButton.style.fontSize = 12f;

            var world = Ui.Box(settingsBox, true);
            world.style.marginTop = 12f;
            Ui.Caption(world, "Weather").style.width = 110f;
            weatherButton = Ui.Press(world, "Clear", () => game.Sky.NextWeather());
            weatherButton.style.width = 110f;
            weatherButton.Pad(10f, 5f);
            weatherButton.style.fontSize = 12f;
            var clock = Ui.Box(settingsBox, true);
            clock.style.marginTop = 12f;
            Ui.Caption(clock, "Time of day").style.width = 110f;
            clockButton = Ui.Press(clock, "15:30", () => game.Sky.NextTime());
            clockButton.style.width = 110f;
            clockButton.Pad(10f, 5f);
            clockButton.style.fontSize = 12f;
            var cycle = Ui.Box(settingsBox, true);
            cycle.style.marginTop = 12f;
            Ui.Caption(cycle, "Clock runs").style.width = 110f;
            cycleButton = Ui.Press(cycle, "Off", () => game.Sky.Cycle = !game.Sky.Cycle);
            cycleButton.style.width = 110f;
            cycleButton.Pad(10f, 5f);
            cycleButton.style.fontSize = 12f;

            Ui.MenuItem(column, "Quit to desktop", () => game.Quit(), null, true);
            menu.Show(false);
        }

        void BuildFailures()
        {
            failures = Corner(flight, -1f, 22f, 66f, -1f);
            failures.style.width = 320f;
            failures.Pad(16f, 14f);
            var head = Ui.Box(failures, true);
            var titles = Ui.Box(head);
            titles.style.flexGrow = 1f;
            Ui.Caption(titles, "Failures", Ui.Accent);
            Ui.Text(titles, "Break something", 17f, Ui.Ink, Ui.Face.Strong).style.marginTop = 2f;
            var close = Ui.Press(head, "✕", ToggleFailures, Ui.Look.Ghost);
            close.Pad(10f, 4f);

            var modes = Ui.Box(failures, true);
            modes.style.marginTop = 10f;
            selectButton = Half(modes, "Select parts: ON", () => SetSelecting(!Selecting));
            freezeButton = Half(modes, "Freeze time: off", () => game.Frozen = !game.Frozen);

            var pickBox = Ui.Box(failures);
            pickBox.style.marginTop = 12f;
            pickBox.style.backgroundColor = new Color(0f, 0f, 0f, 0.25f);
            pickBox.Border(1f, Ui.Line);
            pickBox.Round(10f);
            pickBox.Pad(12f, 10f);
            Ui.Caption(pickBox, "Selected part", Ui.Dim, 9.5f);
            picked = Ui.Text(pickBox, "", 15f, Ui.Warn, Ui.Face.Strong);
            picked.style.marginTop = 3f;
            pickedState = Ui.Text(pickBox, "", 12f, Ui.Dim, Ui.Face.Regular);
            pickedState.style.whiteSpace = WhiteSpace.Normal;
            pickedState.style.marginTop = 2f;
            options = Ui.Box(pickBox);
            options.style.marginTop = 6f;

            var all = Ui.Caption(failures, "Whole aircraft", Ui.Dim, 9.5f);
            all.style.marginTop = 14f;
            all.style.marginBottom = 2f;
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
            button.style.fontSize = 12f;
            button.Pad(4f, 8f);
            if (row.childCount > 1) button.style.marginLeft = 6f;
            return button;
        }

        // ------------------------------------------------------------ every frame
        public void Update(float dt)
        {
            Rescale();
            if (LobbyOpen) return;

            Aircraft a = game.Aircraft;
            if (a != built) Fit(a);
            pulse += Time.unscaledDeltaTime;

            // the older jets show indicated airspeed, so their numbers match the real ones
            speed.text = (a.airspeed * a.frame.iasScale * 1.944f).ToString("0");
            speed.style.color = a.Stalling ? Ui.Bad : Ui.Ink;
            altitude.text = (Mathf.Max(a.altitude, 0) * 3.281f).ToString("#,0");
            bool diving = a.altitude < 90f && a.verticalSpeed < -8f;
            altitude.style.color = diving ? Ui.Bad : Ui.Ink;
            float fpm = a.verticalSpeed * 196.85f;
            climb.text = Mathf.Abs(fpm).ToString("#,0");
            climbArrow.text = fpm > 50f ? "V/S ▲" : fpm < -50f ? "V/S ▼" : "V/S";
            climb.style.color = fpm < -1500f ? Ui.Warn : Ui.Data;
            load.text = a.gLoad.ToString("0.0");
            load.style.color = Mathf.Abs(a.gLoad) > 2.5f ? Ui.Warn : Ui.Data;
            horizon.Set(a.pitch * Mathf.Rad2Deg, a.bank * Mathf.Rad2Deg);
            compass.Set(a.heading * Mathf.Rad2Deg);

            throttle.text = (a.throttle * 100f).ToString("0") + "%";
            throttleFill.style.width = Length.Percent(a.throttle * 100f);
            if (a.frame.helicopter)
            {
                rotorText.text = (a.rotorSpeed * 100f).ToString("0") + "%";
                rotorFill.style.width = Length.Percent(Mathf.Clamp01(a.rotorSpeed) * 100f);
                rotorFill.style.backgroundColor = a.bladesLeft < 4 || a.rotorSpeed < 0.8f ? Ui.Bad : Ui.Data;
            }

            for (int i = 0; i < notches.Count; i++)
            {
                bool set = i == a.flapSetting;
                notches[i].style.color = set ? new Color(0.02f, 0.06f, 0.07f) : Ui.Dim;
                notches[i].style.backgroundColor = set ? Ui.Data : new Color(1f, 1f, 1f, 0.06f);
            }
            spoilers.style.visibility = a.speedBrake || a.spoilers > 0.05f ? Visibility.Visible : Visibility.Hidden;

            for (int l = 0; l < lamps.Count; l++)
            {
                float up = a.LegPosition(l);
                bool damaged = !a.legAttached[l] || a.GearBuckled(l), moving = up > 0.001f && up < 0.999f, down = up <= 0.001f;
                lamps[l].style.backgroundColor = damaged ? Ui.Bad : a.GearJammed(l) || moving ? Ui.Warn : down ? Ui.Good.Alpha(0.9f) : new Color(1f, 1f, 1f, 0.06f);
                lamps[l].style.color = damaged || a.GearJammed(l) || moving || down ? new Color(0.03f, 0.05f, 0.04f) : Ui.Dim;
            }

            for (int e = 0; e < engines.Count; e++) Engine(a, e, dt);
            airframe.text = a.brokenCount == 0 ? "AIRFRAME INTACT" : "AIRFRAME  " + a.brokenCount + " FAILURES";
            airframe.style.color = a.brokenCount == 0 ? Ui.Good : Color.black;
            airframe.style.backgroundColor = a.brokenCount == 0 ? Ui.Good.Alpha(0.12f) : Ui.Bad;

            Warnings(a, diving);
            // the warnings breathe, so they catch the eye without flashing
            float glow = 0.88f + 0.12f * Mathf.Sin(pulse * 6f);
            alarms.style.opacity = glow;

            notice.text = game.Frozen && !MenuOpen ? "TIME FROZEN" : game.SlowMotion ? "SLOW MOTION"
                : a.brokenCount > 60 && a.airspeed < 8f ? "PRESS R FOR A NEW AIRCRAFT" : "";
            notice.Show(notice.text.Length > 0);

            weatherButton.text = game.Sky.Now.ToString();
            int hh = (int)game.Sky.Hour, mm = (int)((game.Sky.Hour - hh) * 60f);
            clockButton.text = hh.ToString("00") + ":" + mm.ToString("00");
            cycleButton.text = game.Sky.Cycle ? "On" : "Off";
            slowButton.text = game.SlowMotion ? "On" : "Off";
            slowButton.style.color = game.SlowMotion ? Ui.Accent : Ui.Ink;
            freezeButton.text = "Freeze time: " + (game.Frozen ? "on" : "off");
            if (MenuOpen)
            {
                int running = 0;
                for (int e = 0; e < a.engineRunning.Length; e++) if (a.engineRunning[e] && !a.EngineGone(e)) running++;
                menuStatus.text = (a.brokenCount == 0 ? "Airframe intact" : a.brokenCount + " structural failures") + "   ·   "
                    + running + " of " + a.engineRunning.Length + (a.engineRunning.Length == 1 ? " engine" : " engines") + " running   ·   "
                    + (Mathf.Max(a.altitude, 0) * 3.281f).ToString("#,0") + " ft";
            }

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
            hint.Show(!help.Shown());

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

            Color tone = lost || !running ? Ui.Dim : column.shownN1 > 99f ? Ui.Warn : Ui.Data;
            column.n1.Set(column.shownN1 / 115f, 104f / 115f, tone);
            column.n1.reading.text = lost ? "--" : column.shownN1.ToString("0.0");
            column.egt.text = lost ? "--" : column.shownEgt.ToString("0") + "°";
            Color heat = column.shownEgt > 950f ? Ui.Bad : column.shownEgt > 880f ? Ui.Warn : Ui.Data;
            column.egt.style.color = lost ? Ui.Dim : column.shownEgt > 950f ? Ui.Bad : Ui.Ink;
            column.egtFill.style.width = Length.Percent(Mathf.Clamp01(column.shownEgt / 1100f) * 100f);
            column.egtFill.style.backgroundColor = heat;

            // tonnes of fuel an hour: a big fan burns far more than a small one
            float flow = !running || lost ? 0f : a.frame.flowIdle + a.frame.flowRange * a.spool[e];
            column.flow.text = "FF " + flow.ToString("0.0");
            float vibration = lost ? 0f : 0.4f + hurt / spec.count * 25f + (alight ? 2.4f : 0f) + (running ? a.spool[e] * 0.6f : 0f)
                + (broken && !lost ? 3.8f : 0f) + (surging ? 2.5f : 0f);
            column.shake.text = "VIB " + Mathf.Min(vibration, 5f).ToString("0.0");
            column.shake.style.color = vibration > 2.5f ? Ui.Bad : vibration > 1.5f ? Ui.Warn : Ui.Dim;

            string state = lost ? "GONE" : alight ? "FIRE" : broken ? "BROKEN" : surging ? "SURGE" : !running ? "FAILED"
                : a.InletGone(e) ? "NO INLET" : "RUNNING";
            column.state.text = state;
            bool bad = state != "RUNNING";
            column.state.style.color = bad ? Color.black : Ui.Good;
            column.state.style.backgroundColor = bad ? Ui.Bad : Ui.Good.Alpha(0.12f);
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
                    wanted.Add((who.StartsWith("ENG") ? who : who + " ENGINE") + " FIRE");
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
                // a master warning: a red bar with the headline bold and any advice after it
                int colon = words.IndexOf(':');
                var alarm = Ui.Box(alarms, true);
                alarm.style.backgroundColor = new Color(0.66f, 0.06f, 0.09f, 0.96f);
                alarm.Border(1f, new Color(1f, 0.45f, 0.45f, 0.7f));
                alarm.Round(10f);
                alarm.Pad(16f, 7f);
                alarm.style.marginTop = 8f;
                alarm.Lift(0.6f);
                var dot = Ui.Box(alarm);
                dot.style.width = dot.style.height = 8f;
                dot.style.backgroundColor = Color.white;
                dot.Round(4f);
                dot.style.marginRight = 10f;
                var head = Ui.Caption(alarm, colon < 0 ? words : words.Substring(0, colon), Color.white, 14f);
                if (colon >= 0)
                {
                    var advice = Ui.Text(alarm, words.Substring(colon + 1).Trim(), 13f, new Color(1f, 0.88f, 0.88f), Ui.Face.Regular);
                    advice.style.marginLeft = 10f;
                }
            }
        }

        void Options(Aircraft a)
        {
            // a few times a second is plenty, and a button must not be replaced while it is being clicked
            optionsWait -= Time.unscaledDeltaTime;
            if (optionsWait > 0f) return;
            optionsWait = 0.25f;

            var list = Selected < 0 ? new List<Failure>() : FailureList.For(Selected, selectedRest, a, game.View, game.Effects);
            picked.text = Selected < 0 ? (Selecting ? "Click a part of the aircraft" : "Turn part selection on") : Parts.Title(Selected, a.frame);
            picked.style.color = Selected < 0 ? Ui.Dim : Ui.Warn;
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
