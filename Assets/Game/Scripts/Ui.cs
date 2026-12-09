using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace PlaneCrash
{
    /// <summary>The look of the interface, so every panel and button matches.</summary>
    public static class Ui
    {
        public static readonly Color Ink = new Color(0.93f, 0.95f, 0.98f), Dim = new Color(0.58f, 0.64f, 0.72f);
        public static readonly Color Glass = new Color(0.045f, 0.065f, 0.095f, 0.86f), Edge = new Color(1f, 1f, 1f, 0.09f);
        public static readonly Color Accent = new Color(0.27f, 0.78f, 1f), Good = new Color(0.38f, 0.88f, 0.54f);
        public static readonly Color Warn = new Color(1f, 0.72f, 0.28f), Bad = new Color(1f, 0.36f, 0.32f);
        static readonly Color Key = new Color(1f, 1f, 1f, 0.07f), KeyOver = new Color(1f, 1f, 1f, 0.17f);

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

        /// <summary>A glass panel that takes the mouse, so clicks on it do not reach the plane.</summary>
        public static VisualElement Card(VisualElement parent)
        {
            var e = new VisualElement();
            e.style.backgroundColor = Glass;
            e.Round(12f);
            e.Border(1f, Edge);
            e.Pad(14f, 12f);
            parent.Add(e);
            return e;
        }

        public static Label Text(VisualElement parent, string words, float size, Color colour, bool bold = false)
        {
            var label = new Label(words) { pickingMode = PickingMode.Ignore };
            label.style.fontSize = size;
            label.style.color = colour;
            label.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
            label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0f;
            label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0f;
            parent.Add(label);
            return label;
        }

        public static Button Press(VisualElement parent, string words, Action click, Color? tint = null)
        {
            var button = new Button(click) { text = words, focusable = false };      // or Space would press it again
            Color rest = tint.HasValue ? new Color(tint.Value.r, tint.Value.g, tint.Value.b, 0.22f) : Key;
            Color over = tint.HasValue ? new Color(tint.Value.r, tint.Value.g, tint.Value.b, 0.45f) : KeyOver;
            button.style.backgroundColor = rest;
            button.style.color = Ink;
            button.style.fontSize = 15f;
            button.style.unityFontStyleAndWeight = FontStyle.Bold;
            button.style.marginLeft = button.style.marginRight = 0f;
            button.style.marginTop = button.style.marginBottom = 3f;
            button.Pad(12f, 8f);
            button.Round(8f);
            button.Border(1f, tint.HasValue ? new Color(tint.Value.r, tint.Value.g, tint.Value.b, 0.6f) : Edge);
            button.RegisterCallback<PointerEnterEvent>(_ => button.style.backgroundColor = over);
            button.RegisterCallback<PointerLeaveEvent>(_ => button.style.backgroundColor = rest);
            parent.Add(button);
            return button;
        }

        public static void Show(this VisualElement e, bool shown) => e.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
    }

    /// <summary>A round gauge: three quarters of a circle that fills up, with a number in the middle.</summary>
    public class Dial : VisualElement
    {
        public readonly Label reading, caption;
        float value, limit = 1f;
        Color colour = Ui.Good;

        public Dial(VisualElement parent, float size, string name)
        {
            pickingMode = PickingMode.Ignore;
            style.width = size;
            style.height = size * 0.9f;
            style.alignItems = Align.Center;
            style.justifyContent = Justify.Center;
            reading = Ui.Text(this, "", size * 0.2f, Ui.Ink, true);
            caption = Ui.Text(this, name, size * 0.12f, Ui.Dim);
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

        void Paint(MeshGenerationContext context)
        {
            var pen = context.painter2D;
            float width = contentRect.width, radius = width * 0.43f;
            var centre = new Vector2(width * 0.5f, contentRect.height * 0.52f);
            const float From = 135f, Sweep = 270f;
            pen.lineCap = LineCap.Round;
            pen.lineWidth = width * 0.07f;

            pen.strokeColor = new Color(1f, 1f, 1f, 0.12f);
            pen.BeginPath();
            pen.Arc(centre, radius, From, From + Sweep);
            pen.Stroke();

            if (value > 0.005f)
            {
                pen.strokeColor = colour;
                pen.BeginPath();
                pen.Arc(centre, radius, From, From + Sweep * value);
                pen.Stroke();
            }

            // the red line
            float angle = (From + Sweep * limit) * Mathf.Deg2Rad;
            var along = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            pen.lineWidth = 2.5f;
            pen.strokeColor = Ui.Bad;
            pen.BeginPath();
            pen.MoveTo(centre + along * (radius - width * 0.08f));
            pen.LineTo(centre + along * (radius + width * 0.07f));
            pen.Stroke();
        }
    }
}
