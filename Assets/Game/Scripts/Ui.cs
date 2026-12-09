using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace PlaneCrash
{
    /// <summary>
    /// The look of the interface, so every panel and button matches: one palette, two typefaces (Inter for words,
    /// Roboto Mono for numbers so they do not jitter), frosted panels with a soft shadow, and a few button styles.
    /// </summary>
    public static class Ui
    {
        // ------------------------------------------------------------ palette
        public static readonly Color Ink = new Color(0.95f, 0.96f, 0.98f), Dim = new Color(0.62f, 0.67f, 0.74f);
        public static readonly Color Faint = new Color(1f, 1f, 1f, 0.36f), Line = new Color(1f, 1f, 1f, 0.08f);
        public static readonly Color Glass = new Color(0.03f, 0.04f, 0.055f, 0.80f), Edge = new Color(1f, 1f, 1f, 0.09f);
        public static readonly Color Deep = new Color(0.015f, 0.02f, 0.03f, 0.92f);
        public static readonly Color Accent = new Color(1f, 0.55f, 0.22f);             // signal orange: what you act on
        public static readonly Color Data = new Color(0.40f, 0.90f, 0.88f);            // instrument cyan: what you read
        public static readonly Color Good = new Color(0.30f, 0.87f, 0.52f), Warn = new Color(0.99f, 0.76f, 0.18f);
        public static readonly Color Bad = new Color(0.96f, 0.27f, 0.36f);
        public static readonly Color Sky = new Color(0.17f, 0.42f, 0.74f), Earth = new Color(0.47f, 0.31f, 0.17f);

        public static Color Alpha(this Color c, float a) => new Color(c.r, c.g, c.b, a);

        // ------------------------------------------------------------ fonts
        static Font regular, strong, mono, monoLight;
        static Font Regular => regular ??= Resources.Load<Font>("UI/Fonts/Inter-Regular");
        static Font Strong => strong ??= Resources.Load<Font>("UI/Fonts/Inter-SemiBold");
        static Font Mono => mono ??= Resources.Load<Font>("UI/Fonts/RobotoMono-Bold");
        static Font MonoLight => monoLight ??= Resources.Load<Font>("UI/Fonts/RobotoMono-Regular");

        public enum Face { Regular, Strong, Mono, MonoLight }

        public static void Typeface(this VisualElement e, Face face)
        {
            Font f = face == Face.Strong ? Strong : face == Face.Mono ? Mono : face == Face.MonoLight ? MonoLight : Regular;
            if (f != null) e.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromFont(f));
            e.style.unityFontStyleAndWeight = f == null && face != Face.Regular ? FontStyle.Bold : FontStyle.Normal;
        }

        // ------------------------------------------------------------ made-on-the-fly pictures
        static Texture2D shadow, sheen, fadeLeft, fadeDown, vignette;

        /// <summary>A soft shadow around a rounded box, hollow in the middle so a see-through panel stays clear.</summary>
        static Texture2D Shadow
        {
            get
            {
                if (shadow != null) return shadow;
                const int Size = 96, Inset = 32, Radius = 14;
                shadow = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                var pixels = new Color32[Size * Size];
                for (int y = 0; y < Size; y++)
                    for (int x = 0; x < Size; x++)
                    {
                        // distance outside a rounded box that fills the middle
                        float dx = Mathf.Max(Mathf.Abs(x + 0.5f - Size * 0.5f) - (Size * 0.5f - Inset - Radius), 0f);
                        float dy = Mathf.Max(Mathf.Abs(y + 0.5f - Size * 0.5f) - (Size * 0.5f - Inset - Radius), 0f);
                        float d = Mathf.Sqrt(dx * dx + dy * dy) - Radius;
                        float a = d <= 0f ? 0f : Mathf.Pow(1f - Mathf.Clamp01(d / Inset), 2.2f) * 0.55f;
                        pixels[y * Size + x] = new Color32(0, 0, 0, (byte)(a * 255));
                    }
                shadow.SetPixels32(pixels);
                shadow.Apply();
                return shadow;
            }
        }

        static Texture2D Ramp(int width, int height, Func<float, float, float> alpha, Color tint)
        {
            var t = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    pixels[y * width + x] = tint.Alpha(alpha((x + 0.5f) / width, (y + 0.5f) / height));
            t.SetPixels(pixels);
            t.Apply();
            return t;
        }

        /// <summary>A faint light across the top of a panel, as if it were a sheet of glass.</summary>
        static Texture2D Sheen => sheen != null ? sheen : sheen = Ramp(1, 64, (x, y) => Mathf.Pow(Mathf.Clamp01((y - 0.55f) / 0.45f), 1.6f) * 0.07f, Color.white);
        /// <summary>Dark on the left, clear by the middle: keeps menu text readable over the world.</summary>
        public static Texture2D FadeLeft => fadeLeft != null ? fadeLeft : fadeLeft = Ramp(256, 1, (x, y) => Mathf.Pow(1f - Mathf.Clamp01(x / 0.75f), 1.5f) * 0.92f, new Color(0.01f, 0.015f, 0.025f));
        /// <summary>Dark at the bottom, clear at the top.</summary>
        public static Texture2D FadeUp => fadeDown != null ? fadeDown : fadeDown = Ramp(1, 256, (x, y) => Mathf.Pow(1f - Mathf.Clamp01(y / 0.6f), 1.7f) * 0.9f, new Color(0.01f, 0.015f, 0.025f));
        public static Texture2D Vignette => vignette != null ? vignette : vignette = Ramp(128, 128, (x, y) =>
        {
            float dx = x - 0.5f, dy = y - 0.5f;
            return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((Mathf.Sqrt(dx * dx + dy * dy) - 0.3f) / 0.45f)) * 0.75f;
        }, new Color(0.005f, 0.01f, 0.02f));

        public static void Picture(this VisualElement e, Texture2D picture)
        {
            e.style.backgroundImage = new StyleBackground(picture);
            e.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
        }

        // ------------------------------------------------------------ layout helpers
        public static void Round(this VisualElement e, float radius)
        {
            e.style.borderTopLeftRadius = e.style.borderTopRightRadius = radius;
            e.style.borderBottomLeftRadius = e.style.borderBottomRightRadius = radius;
        }

        public static void Border(this VisualElement e, float width, Color colour)
        {
            e.style.borderTopWidth = e.style.borderBottomWidth = e.style.borderLeftWidth = e.style.borderRightWidth = width;
            e.style.borderTopColor = e.style.borderBottomColor = e.style.borderLeftColor = e.style.borderRightColor = colour;
        }

        public static void Pad(this VisualElement e, float across, float down)
        {
            e.style.paddingLeft = e.style.paddingRight = across;
            e.style.paddingTop = e.style.paddingBottom = down;
        }

        public static void Fill(this VisualElement e)
        {
            e.style.position = Position.Absolute;
            e.style.left = e.style.right = e.style.top = e.style.bottom = 0f;
        }

        /// <summary>Changes to size, colour and position ease in rather than snapping.</summary>
        public static void Ease(this VisualElement e, float seconds = 0.14f)
        {
            e.style.transitionProperty = new List<StylePropertyName> { new StylePropertyName("all") };
            e.style.transitionDuration = new List<TimeValue> { new TimeValue(seconds, TimeUnit.Second) };
            e.style.transitionTimingFunction = new List<EasingFunction> { new EasingFunction(EasingMode.EaseOutCubic) };
        }

        public static VisualElement Box(VisualElement parent, bool row = false)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            if (row)
            {
                e.style.flexDirection = FlexDirection.Row;
                e.style.alignItems = Align.Center;
            }
            parent.Add(e);
            return e;
        }

        public static VisualElement Gap(VisualElement parent, float size)
        {
            var e = Box(parent);
            e.style.width = e.style.height = size;
            e.style.flexShrink = 0f;
            return e;
        }

        public static VisualElement Grow(VisualElement parent)
        {
            var e = Box(parent);
            e.style.flexGrow = 1f;
            return e;
        }

        /// <summary>A soft shadow under a panel, drawn as the panel's first child so the content sits above it.</summary>
        public static void Lift(this VisualElement e, float spread = 1f)
        {
            var s = new VisualElement { pickingMode = PickingMode.Ignore, name = "shadow" };
            s.style.position = Position.Absolute;
            float out_ = 32f * spread;
            s.style.left = s.style.right = -out_;
            s.style.top = -out_ + 4f * spread;
            s.style.bottom = -out_ - 8f * spread;
            s.style.backgroundImage = new StyleBackground(Shadow);
            s.style.unitySliceLeft = s.style.unitySliceRight = s.style.unitySliceTop = s.style.unitySliceBottom = 46;
            s.style.unitySliceScale = spread;
            e.Insert(0, s);
        }

        /// <summary>A frosted glass panel that takes the mouse, so clicks on it do not reach the plane.</summary>
        public static VisualElement Card(VisualElement parent, float radius = 14f)
        {
            var e = new VisualElement();
            e.style.backgroundColor = Glass;
            e.style.backgroundImage = new StyleBackground(Sheen);
            e.Round(radius);
            e.Border(1f, Edge);
            e.style.borderTopColor = new Color(1f, 1f, 1f, 0.14f);         // light catches the top edge
            e.Pad(16f, 14f);
            e.Lift();
            parent.Add(e);
            return e;
        }

        public static Label Text(VisualElement parent, string words, float size, Color colour, bool bold = false)
            => Text(parent, words, size, colour, bold ? Face.Strong : Face.Regular);

        public static Label Text(VisualElement parent, string words, float size, Color colour, Face face)
        {
            var label = new Label(words) { pickingMode = PickingMode.Ignore };
            label.style.fontSize = size;
            label.style.color = colour;
            label.Typeface(face);
            label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0f;
            label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0f;
            parent.Add(label);
            return label;
        }

        /// <summary>Small spaced-out capitals, for the name above a reading.</summary>
        public static Label Caption(VisualElement parent, string words, Color? colour = null, float size = 10.5f)
        {
            var label = Text(parent, words.ToUpperInvariant(), size, colour ?? Dim, Face.Strong);
            label.style.letterSpacing = size * 0.14f;
            return label;
        }

        public static Label Number(VisualElement parent, string words, float size, Color? colour = null)
            => Text(parent, words, size, colour ?? Ink, Face.Mono);

        /// <summary>A key on the keyboard, drawn as a little keycap.</summary>
        public static Label Key(VisualElement parent, string key)
        {
            var label = Text(parent, key, 11f, Ink, Face.Mono);
            label.style.backgroundColor = new Color(1f, 1f, 1f, 0.08f);
            label.Border(1f, new Color(1f, 1f, 1f, 0.16f));
            label.style.borderBottomWidth = 2f;
            label.Round(5f);
            label.Pad(6f, 2f);
            label.style.minWidth = 22f;
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            return label;
        }

        // ------------------------------------------------------------ buttons
        public enum Look { Primary, Secondary, Ghost, Danger, Tinted }

        public static Button Press(VisualElement parent, string words, Action click, Color? tint = null)
            => Press(parent, words, click, tint.HasValue ? Look.Tinted : Look.Secondary, tint);

        public static Button Press(VisualElement parent, string words, Action click, Look look, Color? tint = null)
        {
            var button = new Button(click) { text = words, focusable = false };      // or Space would press it again
            Color colour = tint ?? (look == Look.Danger ? Bad : Accent);
            Color rest, over, edge, text = Ink;
            switch (look)
            {
                case Look.Primary:
                    rest = colour; over = Color.Lerp(colour, Color.white, 0.18f); edge = Color.Lerp(colour, Color.white, 0.35f);
                    text = new Color(0.06f, 0.04f, 0.02f);
                    break;
                case Look.Ghost:
                    rest = Color.clear; over = new Color(1f, 1f, 1f, 0.07f); edge = Color.clear;
                    break;
                case Look.Danger:
                case Look.Tinted:
                    rest = colour.Alpha(0.14f); over = colour.Alpha(0.32f); edge = colour.Alpha(0.5f);
                    break;
                default:
                    rest = new Color(1f, 1f, 1f, 0.06f); over = new Color(1f, 1f, 1f, 0.14f); edge = new Color(1f, 1f, 1f, 0.12f);
                    break;
            }
            button.style.backgroundColor = rest;
            button.style.color = text;
            button.style.fontSize = 14f;
            button.Typeface(Face.Strong);
            button.style.marginLeft = button.style.marginRight = 0f;
            button.style.marginTop = button.style.marginBottom = 3f;
            button.Pad(14f, 9f);
            button.Round(9f);
            button.Border(1f, edge);
            button.Ease(0.12f);
            button.RegisterCallback<PointerEnterEvent>(_ => button.style.backgroundColor = over);
            button.RegisterCallback<PointerLeaveEvent>(_ => button.style.backgroundColor = rest);
            button.RegisterCallback<PointerDownEvent>(_ => button.style.scale = new Scale(new Vector3(0.97f, 0.97f, 1f)), TrickleDown.TrickleDown);
            button.RegisterCallback<PointerUpEvent>(_ => button.style.scale = new Scale(Vector3.one));
            button.RegisterCallback<PointerLeaveEvent>(_ => button.style.scale = new Scale(Vector3.one));
            parent.Add(button);
            return button;
        }

        /// <summary>
        /// A big left-aligned menu entry: an orange bar slides in from the left and the words move over when the
        /// mouse is on it. An optional key hint sits on the right.
        /// </summary>
        public static Button MenuItem(VisualElement parent, string words, Action click, string key = null, bool danger = false)
        {
            var button = new Button(click) { text = "", focusable = false };
            button.style.flexDirection = FlexDirection.Row;
            button.style.alignItems = Align.Center;
            button.style.backgroundColor = Color.clear;
            button.Border(0f, Color.clear);
            button.Round(10f);
            button.style.marginLeft = button.style.marginRight = 0f;
            button.style.marginTop = button.style.marginBottom = 1f;
            button.Pad(0f, 0f);
            button.style.height = 46f;
            button.Ease(0.16f);

            var bar = Box(button);
            bar.style.width = 3f;
            bar.style.height = 0f;
            bar.style.backgroundColor = danger ? Bad : Accent;
            bar.Round(2f);
            bar.Ease(0.16f);

            var label = Text(button, words, 17f, danger ? Bad.Alpha(0.85f) : Ink.Alpha(0.86f), Face.Strong);
            label.name = "words";
            label.style.unityTextAlign = TextAnchor.MiddleLeft;
            label.style.marginLeft = 14f;
            label.style.flexGrow = 1f;
            label.Ease(0.16f);

            if (key != null)
            {
                var cap = Key(button, key);
                cap.style.marginRight = 12f;
                cap.style.opacity = 0.6f;
            }

            button.RegisterCallback<PointerEnterEvent>(_ =>
            {
                button.style.backgroundColor = new Color(1f, 1f, 1f, 0.06f);
                bar.style.height = 22f;
                label.style.translate = new Translate(6f, 0f);
                label.style.color = danger ? Bad : Ink;
            });
            button.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                button.style.backgroundColor = Color.clear;
                bar.style.height = 0f;
                label.style.translate = new Translate(0f, 0f);
                label.style.color = danger ? Bad.Alpha(0.85f) : Ink.Alpha(0.86f);
            });
            parent.Add(button);
            return button;
        }

        public static void Words(this Button b, string words)
        {
            var label = b.Q<Label>("words");
            if (label != null) label.text = words;
            else b.text = words;
        }

        /// <summary>A row of choices, one lit: Runway / Approach / Cruise.</summary>
        public static VisualElement Segmented(VisualElement parent, string[] choices, int chosen, Action<int> pick)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.backgroundColor = new Color(0f, 0f, 0f, 0.35f);
            row.Border(1f, Edge);
            row.Round(10f);
            row.Pad(3f, 3f);
            parent.Add(row);
            var buttons = new List<Button>();
            void Light(int which)
            {
                for (int i = 0; i < buttons.Count; i++)
                {
                    bool on = i == which;
                    buttons[i].style.backgroundColor = on ? Accent : Color.clear;
                    buttons[i].style.color = on ? new Color(0.06f, 0.04f, 0.02f) : Dim;
                }
            }
            for (int i = 0; i < choices.Length; i++)
            {
                int which = i;
                var b = new Button(() => { Light(which); pick(which); }) { text = choices[i], focusable = false };
                b.style.flexGrow = 1f;
                b.style.flexBasis = 0f;
                b.style.fontSize = 12f;
                b.Typeface(Face.Strong);
                b.Border(0f, Color.clear);
                b.Round(7f);
                b.Pad(4f, 7f);
                b.style.marginLeft = b.style.marginRight = b.style.marginTop = b.style.marginBottom = 0f;
                b.Ease(0.12f);
                row.Add(b);
                buttons.Add(b);
            }
            Light(chosen);
            return row;
        }

        /// <summary>A slider restyled to match: thin track, orange fill, round knob.</summary>
        public static Slider Slide(VisualElement parent, float value, Action<float> changed)
        {
            var slider = new Slider(0f, 1f) { value = value, focusable = false };
            slider.style.flexGrow = 1f;
            slider.style.marginLeft = slider.style.marginRight = 0f;
            parent.Add(slider);
            var tracker = slider.Q(className: "unity-base-slider__tracker");
            var dragger = slider.Q(className: "unity-base-slider__dragger");
            var border = slider.Q(className: "unity-base-slider__dragger-border");
            VisualElement fill = null;
            if (tracker != null)
            {
                tracker.style.backgroundColor = new Color(1f, 1f, 1f, 0.12f);
                tracker.Border(0f, Color.clear);
                tracker.style.height = 4f;
                tracker.style.marginTop = -2f;
                tracker.Round(2f);
                fill = new VisualElement { pickingMode = PickingMode.Ignore };
                fill.style.position = Position.Absolute;
                fill.style.left = 0f;
                fill.style.top = 0f;
                fill.style.bottom = 0f;
                fill.style.backgroundColor = Accent;
                fill.Round(2f);
                tracker.Add(fill);
            }
            if (dragger != null)
            {
                dragger.style.width = 16f;
                dragger.style.height = 16f;
                dragger.style.marginTop = -8f;
                dragger.style.backgroundColor = Ink;
                dragger.Border(3f, Accent);
                dragger.Round(8f);
            }
            if (border != null) border.style.display = DisplayStyle.None;
            void Show(float v) { if (fill != null) fill.style.width = Length.Percent(v * 100f); }
            Show(value);
            slider.RegisterValueChangedCallback(change => { Show(change.newValue); changed(change.newValue); });
            return slider;
        }

        public static void Show(this VisualElement e, bool shown) => e.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
        public static bool Shown(this VisualElement e) => e.style.display != DisplayStyle.None;

        /// <summary>A thin bar that fills from the left.</summary>
        public static VisualElement Bar(VisualElement parent, float height, out VisualElement fill, Color? colour = null)
        {
            var track = Box(parent);
            track.style.height = height;
            track.style.backgroundColor = new Color(1f, 1f, 1f, 0.09f);
            track.Round(height * 0.5f);
            fill = Box(track);
            fill.style.height = height;
            fill.style.backgroundColor = colour ?? Data;
            fill.Round(height * 0.5f);
            return track;
        }
    }

    /// <summary>
    /// A round engine gauge: a dark face, tick marks, an arc that fills and a needle, with the reading in the middle.
    /// </summary>
    public class Dial : VisualElement
    {
        public readonly Label reading, caption;
        float value, limit = 1f;
        Color colour = Ui.Data;
        const float From = 135f, Sweep = 270f;

        public Dial(VisualElement parent, float size, string name)
        {
            pickingMode = PickingMode.Ignore;
            style.width = size;
            style.height = size * 0.92f;
            style.alignItems = Align.Center;
            style.justifyContent = Justify.Center;
            style.paddingTop = size * 0.1f;
            reading = Ui.Number(this, "", size * 0.15f);
            caption = Ui.Caption(this, name, Ui.Dim, size * 0.085f);
            caption.style.marginTop = 1f;
            generateVisualContent += Paint;
            parent.Add(this);
        }

        public void Set(float to, float redLine, Color with)
        {
            to = Mathf.Clamp01(to);
            if (Mathf.Abs(to - value) < 0.002f && with == colour && redLine == limit) return;
            value = to;
            limit = redLine;
            colour = with;
            MarkDirtyRepaint();
        }

        static Vector2 Along(float degrees) => new Vector2(Mathf.Cos(degrees * Mathf.Deg2Rad), Mathf.Sin(degrees * Mathf.Deg2Rad));

        void Paint(MeshGenerationContext context)
        {
            var pen = context.painter2D;
            float width = contentRect.width, radius = width * 0.42f;
            var centre = new Vector2(width * 0.5f, contentRect.height * 0.55f);

            // the face
            pen.fillColor = new Color(0f, 0f, 0f, 0.35f);
            pen.BeginPath();
            pen.Arc(centre, radius + width * 0.05f, 0f, 360f);
            pen.Fill();

            pen.lineCap = LineCap.Butt;
            pen.lineWidth = width * 0.055f;
            pen.strokeColor = new Color(1f, 1f, 1f, 0.10f);
            pen.BeginPath();
            pen.Arc(centre, radius, From, From + Sweep);
            pen.Stroke();

            // past the red line the track is tinted
            pen.strokeColor = Ui.Bad.Alpha(0.35f);
            pen.BeginPath();
            pen.Arc(centre, radius, From + Sweep * limit, From + Sweep);
            pen.Stroke();

            if (value > 0.005f)
            {
                pen.strokeColor = colour;
                pen.BeginPath();
                pen.Arc(centre, radius, From, From + Sweep * value);
                pen.Stroke();
            }

            // ticks every tenth
            pen.lineWidth = 1.2f;
            pen.strokeColor = new Color(1f, 1f, 1f, 0.3f);
            for (int i = 0; i <= 10; i++)
            {
                var a = Along(From + Sweep * i / 10f);
                float inner = radius - width * (i % 5 == 0 ? 0.13f : 0.09f);
                pen.BeginPath();
                pen.MoveTo(centre + a * inner);
                pen.LineTo(centre + a * (radius - width * 0.045f));
                pen.Stroke();
            }

            // the red line
            var r = Along(From + Sweep * limit);
            pen.lineWidth = 2.5f;
            pen.strokeColor = Ui.Bad;
            pen.BeginPath();
            pen.MoveTo(centre + r * (radius - width * 0.06f));
            pen.LineTo(centre + r * (radius + width * 0.06f));
            pen.Stroke();

            // the needle, from the rim inwards, so the number in the middle stays clear
            var n = Along(From + Sweep * value);
            pen.lineCap = LineCap.Round;
            pen.lineWidth = 2.5f;
            pen.strokeColor = Ui.Ink;
            pen.BeginPath();
            pen.MoveTo(centre + n * radius * 0.55f);
            pen.LineTo(centre + n * (radius + width * 0.02f));
            pen.Stroke();
        }
    }

    /// <summary>The artificial horizon: sky and earth that bank and pitch, a ladder every ten degrees and a fixed aircraft symbol.</summary>
    public class Horizon : VisualElement
    {
        float pitch, bank;
        const float PixelsPerDegree = 1.9f;

        public Horizon(VisualElement parent, float size)
        {
            pickingMode = PickingMode.Ignore;
            style.width = style.height = size;
            style.overflow = Overflow.Hidden;
            this.Round(size * 0.5f);
            this.Border(1.5f, new Color(1f, 1f, 1f, 0.18f));
            generateVisualContent += Paint;
            parent.Add(this);
        }

        /// <summary>Degrees, nose up and right wing down positive.</summary>
        public void Set(float pitchDegrees, float bankDegrees)
        {
            if (Mathf.Abs(pitchDegrees - pitch) < 0.05f && Mathf.Abs(bankDegrees - bank) < 0.05f) return;
            pitch = pitchDegrees;
            bank = bankDegrees;
            MarkDirtyRepaint();
        }

        void Paint(MeshGenerationContext context)
        {
            var pen = context.painter2D;
            float w = contentRect.width, h = contentRect.height, big = w * 3f;
            var c = new Vector2(w * 0.5f, h * 0.5f);
            float turn = -bank * Mathf.Deg2Rad;                // a right bank tips the horizon the other way
            var along = new Vector2(Mathf.Cos(turn), Mathf.Sin(turn));
            var down = new Vector2(-along.y, along.x);
            Vector2 centre = c + down * Mathf.Clamp(pitch, -60f, 60f) * PixelsPerDegree;

            pen.fillColor = Ui.Sky;
            pen.BeginPath();
            pen.MoveTo(new Vector2(-1, -1)); pen.LineTo(new Vector2(w + 1, -1)); pen.LineTo(new Vector2(w + 1, h + 1)); pen.LineTo(new Vector2(-1, h + 1));
            pen.ClosePath();
            pen.Fill();

            pen.fillColor = Ui.Earth;
            pen.BeginPath();
            pen.MoveTo(centre - along * big);
            pen.LineTo(centre + along * big);
            pen.LineTo(centre + along * big + down * big);
            pen.LineTo(centre - along * big + down * big);
            pen.ClosePath();
            pen.Fill();

            pen.strokeColor = Color.white;
            pen.lineWidth = 1.5f;
            pen.BeginPath();
            pen.MoveTo(centre - along * big);
            pen.LineTo(centre + along * big);
            pen.Stroke();

            // the pitch ladder
            pen.lineWidth = 1.2f;
            pen.strokeColor = new Color(1f, 1f, 1f, 0.75f);
            for (int m = -30; m <= 30; m += 5)
            {
                if (m == 0) continue;
                float half = w * (m % 10 == 0 ? 0.16f : 0.07f);
                Vector2 at = centre - down * m * PixelsPerDegree;
                if ((at - c).magnitude > w * 0.42f) continue;
                pen.BeginPath();
                pen.MoveTo(at - along * half);
                pen.LineTo(at + along * half);
                pen.Stroke();
            }

            // the bank scale across the top, fixed, and a pointer that turns with the horizon
            pen.strokeColor = new Color(1f, 1f, 1f, 0.6f);
            foreach (float tick in new[] { -60f, -45f, -30f, -20f, -10f, 0f, 10f, 20f, 30f, 45f, 60f })
            {
                float a = (tick - 90f) * Mathf.Deg2Rad;
                var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                float len = tick % 30f == 0f ? 0.09f : 0.05f;
                pen.BeginPath();
                pen.MoveTo(c + dir * w * 0.46f);
                pen.LineTo(c + dir * w * (0.46f - len));
                pen.Stroke();
            }
            float p = turn - Mathf.PI * 0.5f;
            var tip = c + new Vector2(Mathf.Cos(p), Mathf.Sin(p)) * w * 0.36f;
            var side = new Vector2(-Mathf.Sin(p), Mathf.Cos(p));
            var back = tip - new Vector2(Mathf.Cos(p), Mathf.Sin(p)) * w * 0.06f;
            pen.fillColor = Color.white;
            pen.BeginPath();
            pen.MoveTo(tip);
            pen.LineTo(back + side * w * 0.035f);
            pen.LineTo(back - side * w * 0.035f);
            pen.ClosePath();
            pen.Fill();

            // the aircraft symbol, which never moves
            pen.strokeColor = Ui.Accent;
            pen.lineWidth = 3.5f;
            pen.lineCap = LineCap.Round;
            pen.lineJoin = LineJoin.Round;
            pen.BeginPath();
            pen.MoveTo(c + new Vector2(-w * 0.27f, 0)); pen.LineTo(c + new Vector2(-w * 0.1f, 0)); pen.LineTo(c + new Vector2(-w * 0.05f, w * 0.05f));
            pen.Stroke();
            pen.BeginPath();
            pen.MoveTo(c + new Vector2(w * 0.27f, 0)); pen.LineTo(c + new Vector2(w * 0.1f, 0)); pen.LineTo(c + new Vector2(w * 0.05f, w * 0.05f));
            pen.Stroke();
            pen.fillColor = Ui.Accent;
            pen.BeginPath();
            pen.Arc(c, 3.5f, 0f, 360f);
            pen.Fill();
        }
    }

    /// <summary>A compass ribbon: the heading under a fixed marker, ticks every five degrees and labels every thirty.</summary>
    public class HeadingTape : VisualElement
    {
        float heading = -1f;
        readonly Label[] labels = new Label[9];
        readonly Label readout;
        const float PixelsPerDegree = 2.6f;

        public HeadingTape(VisualElement parent, float width)
        {
            pickingMode = PickingMode.Ignore;
            style.width = width;
            style.height = 30f;
            style.overflow = Overflow.Hidden;
            for (int i = 0; i < labels.Length; i++)
            {
                labels[i] = Ui.Text(this, "", 9.5f, Ui.Dim, Ui.Face.Mono);
                labels[i].style.position = Position.Absolute;
                labels[i].style.top = 13f;
                labels[i].style.width = 30f;
                labels[i].style.unityTextAlign = TextAnchor.UpperCenter;
            }
            readout = Ui.Number(this, "000", 11f, Ui.Data);
            readout.style.position = Position.Absolute;
            readout.style.top = 11f;
            readout.style.left = width * 0.5f - 19f;
            readout.style.width = 38f;
            readout.style.unityTextAlign = TextAnchor.MiddleCenter;
            readout.style.backgroundColor = Ui.Deep;
            readout.Border(1f, Ui.Data.Alpha(0.6f));
            readout.Round(5f);
            readout.Pad(0f, 1f);
            generateVisualContent += Paint;
            parent.Add(this);
        }

        public void Set(float degrees)
        {
            degrees = (degrees % 360f + 360f) % 360f;
            if (Mathf.Abs(Mathf.DeltaAngle(degrees, heading)) < 0.1f) return;
            heading = degrees;
            readout.text = Mathf.RoundToInt(degrees % 360f).ToString("000");
            float w = style.width.value.value, mid = w * 0.5f;
            int first = Mathf.FloorToInt((heading - mid / PixelsPerDegree) / 30f) * 30;
            for (int i = 0; i < labels.Length; i++)
            {
                int mark = first + i * 30;
                float x = mid + Mathf.DeltaAngle(heading, mark) * PixelsPerDegree;
                int m = ((mark % 360) + 360) % 360;
                labels[i].text = m == 0 ? "N" : m == 90 ? "E" : m == 180 ? "S" : m == 270 ? "W" : (m / 10).ToString("00");
                labels[i].style.left = x - 15f;
                bool near = Mathf.Abs(x - mid) < 34f;           // under the readout
                labels[i].style.visibility = near || x < -20f || x > w + 20f ? Visibility.Hidden : Visibility.Visible;
                labels[i].style.color = m % 90 == 0 ? Ui.Ink : Ui.Dim;
            }
            MarkDirtyRepaint();
        }

        void Paint(MeshGenerationContext context)
        {
            var pen = context.painter2D;
            float w = contentRect.width, mid = w * 0.5f;
            pen.lineWidth = 1.2f;
            int first = Mathf.FloorToInt((heading - mid / PixelsPerDegree) / 5f) * 5;
            for (int mark = first; mark <= heading + mid / PixelsPerDegree + 5; mark += 5)
            {
                float x = mid + (mark - heading) * PixelsPerDegree;
                float fade = 1f - Mathf.Clamp01(Mathf.Abs(x - mid) / mid);
                pen.strokeColor = new Color(1f, 1f, 1f, 0.15f + 0.5f * fade);
                pen.BeginPath();
                pen.MoveTo(new Vector2(x, 2f));
                pen.LineTo(new Vector2(x, mark % 10 == 0 ? 11f : 7f));
                pen.Stroke();
            }
            pen.fillColor = Ui.Data;
            pen.BeginPath();
            pen.MoveTo(new Vector2(mid - 5f, 0f));
            pen.LineTo(new Vector2(mid + 5f, 0f));
            pen.LineTo(new Vector2(mid, 7f));
            pen.ClosePath();
            pen.Fill();
        }
    }
}
