using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace PlaneCrash
{
    /// <summary>Where a flight begins.</summary>
    public enum StartAt { Runway, Approach, Cruise }

    /// <summary>What the start menu says about each aircraft. The bars are a rough comparison, not measurements.</summary>
    public struct PlaneInfo
    {
        public string name, maker, blurb;
        public float speed, size, strength, handling;
        public int engines;

        public static readonly PlaneType[] Order = { PlaneType.Airliner, PlaneType.Dc9, PlaneType.Dc8, PlaneType.Dc10, PlaneType.Comet, PlaneType.Helicopter };

        public static PlaneInfo Of(PlaneType type)
        {
            switch (type)
            {
                case PlaneType.Dc10: return new PlaneInfo
                {
                    name = "DC-10", engines = 3, maker = "McDonnell Douglas  ·  Wide-body trijet  ·  1971",
                    blurb = "Three engines, one up in the tail. Heavy and steady, and tuned against real flight figures. Lose the tail engine and the hydraulics can go with it.",
                    speed = 0.82f, size = 1f, strength = 0.8f, handling = 0.55f
                };
                case PlaneType.Dc8: return new PlaneInfo
                {
                    name = "DC-8", engines = 4, maker = "Douglas  ·  Long-range quadjet  ·  1959",
                    blurb = "NASA's DC-8-72 flying laboratory: a stretched 1950s airframe re-engined with four big CFM56 turbofans.",
                    speed = 0.78f, size = 0.86f, strength = 0.75f, handling = 0.6f
                };
                case PlaneType.Comet: return new PlaneInfo
                {
                    name = "Comet", engines = 4, maker = "de Havilland  ·  The first jet airliner  ·  1949",
                    blurb = "Bare metal, square windows and four engines buried in the wing roots. Fragile: hold the nose too high on the take-off run and it will not leave the ground.",
                    speed = 0.64f, size = 0.5f, strength = 0.3f, handling = 0.42f
                };
                case PlaneType.Dc9: return new PlaneInfo
                {
                    name = "DC-9", engines = 2, maker = "McDonnell Douglas  ·  Short-haul twinjet  ·  1965",
                    blurb = "The short DC-9-10, with two engines at the back and a T-tail. Nimble in the air; the short tail arm needs a firm pull to rotate.",
                    speed = 0.68f, size = 0.42f, strength = 0.65f, handling = 0.72f
                };
                case PlaneType.Helicopter: return new PlaneInfo
                {
                    name = "Helicopter", engines = 1, maker = "Light utility  ·  Four-blade rotor",
                    blurb = "A glazed cabin under a four-blade rotor. Let go of the keys and it levels out, stops and hovers. Lose the tail rotor and it starts to spin.",
                    speed = 0.25f, size = 0.12f, strength = 0.4f, handling = 0.5f
                };
                default: return new PlaneInfo
                {
                    name = "Airliner", engines = 2, maker = "Modern narrow-body  ·  Twinjet",
                    blurb = "A modern twin with fly-by-wire that holds whatever attitude you leave it in. The gentlest way to start.",
                    speed = 0.72f, size = 0.48f, strength = 0.6f, handling = 0.92f
                };
            }
        }
    }

    /// <summary>
    /// The pictures of each aircraft on the start menu cards, shipped in Resources/UI/Planes. They are photographs
    /// of the aircraft standing on the runway; launch a build with "-portraits &lt;folder&gt;" to retake them
    /// (see ShotTour) and copy the files into that folder.
    /// </summary>
    public static class Hangar
    {
        public const int Width = 512, Height = 300;
        static readonly Dictionary<PlaneType, Texture2D> loaded = new Dictionary<PlaneType, Texture2D>();

        public static Texture2D Picture(PlaneType type)
        {
            if (!loaded.TryGetValue(type, out var t) || t == null) loaded[type] = t = Resources.Load<Texture2D>("UI/Planes/" + type);
            return t;
        }
    }

    /// <summary>
    /// The start menu: the chosen aircraft waits on the runway behind it while the camera circles. Pick an
    /// aircraft from the cards along the bottom, choose where to start, and fly.
    /// </summary>
    public class Lobby
    {
        class Card
        {
            public PlaneType type;
            public Button button;
            public VisualElement picture, frame;
            public Label name, loading;
        }

        public VisualElement Root { get; }
        public PlaneType Chosen { get; private set; }
        public StartAt Start { get; private set; }

        readonly Action<PlaneType> choose;
        readonly Action<StartAt> fly;
        readonly List<Card> cards = new List<Card>();
        readonly VisualElement[] statFills = new VisualElement[4];
        readonly Label[] statValues = new Label[4];
        Label title, maker, blurb, engines, flyHint;
        VisualElement details;

        static readonly string[] StartNames = { "Runway", "Final approach", "In flight" };

        public Lobby(VisualElement parent, PlaneType chosen, StartAt start, Action<PlaneType> choose, Action<StartAt> fly)
        {
            this.choose = choose;
            this.fly = fly;
            Chosen = chosen;
            Start = start;

            Root = new VisualElement();
            Root.Fill();
            parent.Add(Root);

            // shading over the world so the words read: dark on the left, along the bottom and round the edges
            var shade = Ui.Box(Root);
            shade.Fill();
            shade.Picture(Ui.FadeLeft);
            var under = Ui.Box(Root);
            under.Fill();
            under.style.top = Length.Percent(45f);
            under.style.backgroundImage = new StyleBackground(Ui.FadeUp);
            under.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            var edges = Ui.Box(Root);
            edges.Fill();
            edges.Picture(Ui.Vignette);

            BuildBrand();
            BuildDetails();
            BuildBottom();
            foreach (var c in cards)
            {
                var picture = Hangar.Picture(c.type);
                if (picture != null)
                {
                    c.picture.style.backgroundImage = new StyleBackground(picture);
                    c.loading.Show(false);
                }
            }
            Refresh();
        }

        void BuildBrand()
        {
            var brand = Ui.Box(Root, true);
            brand.style.position = Position.Absolute;
            brand.style.left = 64f;
            brand.style.top = 44f;
            var mark = Ui.Box(brand);
            mark.style.width = 26f;
            mark.style.height = 26f;
            mark.style.backgroundColor = Ui.Accent;
            mark.Round(7f);
            mark.style.rotate = new Rotate(45f);
            mark.style.scale = new Scale(new Vector3(0.72f, 0.72f, 1f));
            var words = Ui.Box(brand);
            words.style.marginLeft = 12f;
            var name = Ui.Text(words, "PLANE CRASH", 17f, Ui.Ink, Ui.Face.Strong);
            name.style.letterSpacing = 5f;
            Ui.Caption(words, "Flight & crash sandbox", Ui.Faint, 9.5f).style.marginTop = 1f;
        }

        void BuildDetails()
        {
            details = Ui.Box(Root);
            details.style.position = Position.Absolute;
            details.style.left = 64f;
            details.style.top = 150f;
            details.style.width = 470f;

            Ui.Caption(details, "Choose your aircraft", Ui.Accent, 11f);
            title = Ui.Text(details, "", 78f, Ui.Ink, Ui.Face.Strong);
            title.style.letterSpacing = -2f;
            title.style.marginTop = 2f;
            title.style.marginLeft = -3f;
            maker = Ui.Text(details, "", 14f, Ui.Dim, Ui.Face.Regular);
            maker.style.marginTop = -2f;
            blurb = Ui.Text(details, "", 15f, Ui.Ink.Alpha(0.82f), Ui.Face.Regular);
            blurb.style.whiteSpace = WhiteSpace.Normal;
            blurb.style.marginTop = 18f;
            blurb.style.maxWidth = 440f;

            var stats = Ui.Box(details);
            stats.style.marginTop = 24f;
            string[] names = { "Speed", "Size", "Strength", "Handling" };
            for (int i = 0; i < 4; i++)
            {
                var row = Ui.Box(stats, true);
                row.style.marginTop = i == 0 ? 0f : 10f;
                Ui.Caption(row, names[i]).style.width = 96f;
                var track = Ui.Bar(row, 5f, out statFills[i], Ui.Accent);
                track.style.width = 250f;
                statFills[i].Ease(0.45f);
                statValues[i] = Ui.Number(row, "", 12f, Ui.Dim);
                statValues[i].style.marginLeft = 12f;
            }

            var chips = Ui.Box(details, true);
            chips.style.marginTop = 22f;
            engines = Chip(chips, "");
        }

        static Label Chip(VisualElement parent, string words)
        {
            var chip = Ui.Caption(parent, words, Ui.Ink, 10.5f);
            chip.style.backgroundColor = new Color(1f, 1f, 1f, 0.07f);
            chip.Border(1f, Ui.Edge);
            chip.Round(20f);
            chip.Pad(12f, 6f);
            chip.style.marginRight = 8f;
            return chip;
        }

        void BuildBottom()
        {
            var bottom = Ui.Box(Root, true);
            bottom.style.position = Position.Absolute;
            bottom.style.left = 64f;
            bottom.style.right = 64f;
            bottom.style.bottom = 44f;
            bottom.style.alignItems = Align.FlexEnd;

            var strip = Ui.Box(bottom, true);
            strip.style.flexGrow = 1f;
            strip.style.flexShrink = 1f;
            strip.style.alignItems = Align.FlexEnd;
            foreach (PlaneType type in PlaneInfo.Order) cards.Add(MakeCard(strip, type));

            Ui.Gap(bottom, 24f);

            var setup = Ui.Card(bottom, 16f);
            setup.style.width = 330f;
            setup.style.flexShrink = 0f;
            setup.Pad(18f, 16f);
            Ui.Caption(setup, "Start");
            var seg = Ui.Segmented(setup, StartNames, (int)Start, i => Start = (StartAt)i);
            seg.style.marginTop = 8f;

            var sound = Ui.Box(setup, true);
            sound.style.marginTop = 14f;
            Ui.Caption(sound, "Volume").style.width = 72f;
            Ui.Slide(sound, AudioListener.volume, v => AudioListener.volume = v);

            var go = Ui.Press(setup, "", () => fly(Start), Ui.Look.Primary);
            go.style.marginTop = 16f;
            go.style.height = 54f;
            go.style.flexDirection = FlexDirection.Row;
            go.style.justifyContent = Justify.Center;
            go.style.alignItems = Align.Center;
            go.Round(12f);
            var words = Ui.Text(go, "FLY", 19f, new Color(0.06f, 0.04f, 0.02f), Ui.Face.Strong);
            words.style.letterSpacing = 6f;
            var enter = Ui.Text(go, "ENTER", 10f, new Color(0.06f, 0.04f, 0.02f, 0.55f), Ui.Face.Mono);
            enter.style.marginLeft = 14f;
            enter.Border(1f, new Color(0f, 0f, 0f, 0.25f));
            enter.Round(4f);
            enter.Pad(5f, 1f);

            flyHint = Ui.Text(setup, "", 11.5f, Ui.Faint, Ui.Face.Regular);
            flyHint.style.marginTop = 10f;
            flyHint.style.unityTextAlign = TextAnchor.MiddleCenter;
        }

        Card MakeCard(VisualElement strip, PlaneType type)
        {
            var c = new Card { type = type };
            c.button = new Button(() => Pick(type)) { text = "", focusable = false };
            var b = c.button;
            b.style.flexGrow = 1f;
            b.style.flexShrink = 1f;
            b.style.flexBasis = 0f;
            b.style.maxWidth = 210f;
            b.style.minWidth = 110f;
            b.style.marginLeft = 0f;
            b.style.marginRight = 12f;
            b.style.marginTop = b.style.marginBottom = 0f;
            b.Pad(0f, 0f);
            b.style.backgroundColor = Ui.Glass;
            b.Border(1f, Ui.Edge);
            b.Round(14f);
            b.style.overflow = Overflow.Hidden;
            b.Ease(0.18f);
            strip.Add(b);

            c.picture = Ui.Box(b);
            c.picture.style.height = 0f;
            c.picture.style.paddingTop = Length.Percent(58.6f);          // keeps the 512 x 300 shape at any width
            c.picture.style.backgroundColor = new Color(0.075f, 0.095f, 0.125f);
            c.picture.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            c.loading = Ui.Caption(c.picture, PlaneInfo.Of(type).name, Ui.Faint, 9f);
            c.loading.style.position = Position.Absolute;
            c.loading.style.left = 0f;
            c.loading.style.right = 0f;
            c.loading.style.top = Length.Percent(42f);
            c.loading.style.unityTextAlign = TextAnchor.MiddleCenter;

            var foot = Ui.Box(b, true);
            foot.Pad(12f, 9f);
            c.name = Ui.Text(foot, PlaneInfo.Of(type).name, 13.5f, Ui.Ink, Ui.Face.Strong);
            c.name.style.flexGrow = 1f;

            // the lit outline sits on top, so the picture cannot cover it
            c.frame = Ui.Box(b);
            c.frame.Fill();
            c.frame.Round(14f);
            c.frame.Border(2f, Color.clear);
            c.frame.Ease(0.18f);

            b.RegisterCallback<PointerEnterEvent>(_ => { if (c.type != Chosen) b.style.translate = new Translate(0f, -4f); });
            b.RegisterCallback<PointerLeaveEvent>(_ => { if (c.type != Chosen) b.style.translate = new Translate(0f, 0f); });
            return c;
        }

        public void Pick(PlaneType type)
        {
            if (type == Chosen) return;
            Chosen = type;
            Refresh();
            choose(type);
        }

        /// <summary>Left and right step through the cards.</summary>
        public void Step(int by)
        {
            int at = Array.IndexOf(PlaneInfo.Order, Chosen);
            at = (at + by + PlaneInfo.Order.Length) % PlaneInfo.Order.Length;
            Pick(PlaneInfo.Order[at]);
        }

        public void Go() => fly(Start);

        void Refresh()
        {
            var info = PlaneInfo.Of(Chosen);
            title.text = info.name;
            maker.text = info.maker;
            blurb.text = info.blurb;
            float[] values = { info.speed, info.size, info.strength, info.handling };
            for (int i = 0; i < 4; i++)
            {
                statFills[i].style.width = Length.Percent(values[i] * 100f);
                statValues[i].text = Mathf.RoundToInt(values[i] * 10f).ToString();
            }
            int count = info.engines;
            engines.text = Chosen == PlaneType.Helicopter ? "1 TURBINE" : count + (count == 1 ? " ENGINE" : " ENGINES");
            flyHint.text = "←  →  to choose      Enter to fly";

            foreach (var c in cards)
            {
                bool on = c.type == Chosen;
                c.frame.Border(2f, on ? Ui.Accent : Color.clear);
                c.button.style.translate = new Translate(0f, on ? -8f : 0f);
                c.button.style.backgroundColor = on ? Ui.Deep : Ui.Glass;
                c.name.style.color = on ? Ui.Accent : Ui.Ink;
            }

            // the words slide in again for each new aircraft
            details.style.transitionDuration = new List<TimeValue> { new TimeValue(0f) };
            details.style.opacity = 0f;
            details.style.translate = new Translate(-14f, 0f);
            details.schedule.Execute(() =>
            {
                details.Ease(0.35f);
                details.style.opacity = 1f;
                details.style.translate = new Translate(0f, 0f);
            }).StartingIn(16);
        }
    }
}
