using System;
using System.Globalization;
using System.Drawing;
using GTA.UI;

namespace DriftPhysics
{
    /// <summary>Full shows every measurement.</summary>
    enum OverlayMode { Off, Gauge, Minimal, Full }

    /// <summary>
    /// Minimal overlay: mode and drift state, speed, gear, RPM, drift angle, turbo boost, and the player's inputs, in one
    /// small panel.
    /// Sizes are in pixels of a 1280×720 screen at scale 1, from the panel's top-left corner.
    /// </summary>
    sealed class MinimalHud
    {
        const float Width = 230f, Pad = 8f;
        static readonly Color Panel = Color.FromArgb(130, 0, 0, 0);
        static readonly Color Track = Color.FromArgb(70, 255, 255, 255);
        static readonly Color Dim = Color.FromArgb(170, 255, 255, 255);
        static readonly Color GripColor = Color.FromArgb(255, 80, 170, 255);
        static readonly Color DriftColor = Color.FromArgb(255, 255, 140, 40);
        static readonly Color ThrottleColor = Color.FromArgb(255, 90, 220, 110);
        static readonly Color BrakeColor = Color.FromArgb(255, 235, 70, 60);
        static readonly Color NitroColor = Color.FromArgb(255, 90, 220, 255);

        readonly ContainerElement rect = new ContainerElement(PointF.Empty, SizeF.Empty, Color.White);
        readonly TextElement text = new TextElement("", PointF.Empty, 0.3f, Color.White, GTA.UI.Font.ChaletComprimeCologne) { Shadow = true };

        public float X = 20f, Y = 20f, Scale = 1f;
        public bool Mph;

        /// <summary>boost is the turbo's, -1 to 1, or NaN for a car without one.</summary>
        public void Draw(VehicleState s, string modeName, string trigger, bool nitro, bool hasCar, float boost)
        {
            float height = hasCar ? 135f : 34f;
            Box(0f, 0f, Width + 2f * Pad, height, Panel);
            float x = Pad, y = Pad;
            if (!hasCar)
            {
                Text(modeName.ToUpperInvariant(), x, y, 0.32f, Dim);
                return;
            }

            // Header: mode, drift state colored by the drift blend, what started the drift, and nitro.
            float b = Math.Max(0f, Math.Min(1f, s.DriftBlend));
            Color state = Lerp(GripColor, DriftColor, b);
            Text(modeName.ToUpperInvariant(), x, y, 0.32f, Dim);
            Text((b >= 0.5f ? "DRIFT" : "GRIP") + (trigger.Length > 0 && trigger != "armed" ? "  " + trigger.ToUpperInvariant() : ""),
                x + 70f, y, 0.32f, state);
            if (nitro)
            {
                Text("NOS", x + Width, y, 0.32f, NitroColor, Alignment.Right);
            }
            Box(x, y + 20f, Width, 2f, Track);
            Box(x, y + 20f, Width * b, 2f, state);

            float speed = s.Speed * (Mph ? 2.23694f : 3.6f);
            Text(((int)Math.Round(speed)).ToString(CultureInfo.InvariantCulture), x, y + 24f, 0.85f, Color.White);
            Text(Mph ? "MPH" : "KM/H", x + 78f, y + 46f, 0.3f, Dim);
            Text(s.Gear == 0 ? "R" : s.Gear.ToString(CultureInfo.InvariantCulture), x + Width, y + 24f, 0.85f, Color.White, Alignment.Right);
            float rpm = Math.Max(0f, Math.Min(1f, s.Rpm));
            Box(x, y + 66f, Width, 3f, Track);
            Box(x, y + 66f, Width * rpm, 3f, rpm > 0.9f ? BrakeColor : Color.White);

            float angle = Math.Abs(s.SlipAngle);
            Text("ANGLE", x, y + 76f, 0.3f, Dim);
            Text(angle < 1f || s.Speed < 2f ? "-" : $"{angle:F0}°", x + 50f, y + 73f, 0.42f, Lerp(Color.White, DriftColor, Math.Min(1f, angle / 45f)));
            if (!float.IsNaN(boost))
            {
                Text("BOOST", x + 130f, y + 76f, 0.3f, Dim);
                Text(boost.ToString("0.00", CultureInfo.InvariantCulture), x + Width, y + 73f, 0.42f, boost > 0f ? Color.White : Dim, Alignment.Right);
            }

            // Steering: a marker on a track, left of center for left.
            float steer = Math.Max(-1f, Math.Min(1f, s.SteerInput));
            Box(x, y + 99f, Width, 5f, Track);
            Box(x + Width / 2f - 1f, y + 97f, 2f, 9f, Dim);
            Box(x + Width / 2f - steer * Width / 2f - 3f, y + 97f, 6f, 9f, Color.White);

            const float gap = 6f, hb = 22f;
            float bar = (Width - hb - 2f * gap) / 2f;
            Box(x, y + 112f, bar, 5f, Track);
            Box(x, y + 112f, bar * Math.Max(0f, Math.Min(1f, s.ThrottleInput)), 5f, ThrottleColor);
            Box(x + bar + gap, y + 112f, bar, 5f, Track);
            Box(x + bar + gap, y + 112f, bar * Math.Max(0f, Math.Min(1f, s.BrakeInput)), 5f, BrakeColor);
            Box(x + Width - hb, y + 112f, hb, 5f, s.HandbrakeInput ? BrakeColor : Track);
        }

        void Box(float x, float y, float w, float h, Color color)
        {
            rect.Position = new PointF(X + x * Scale, Y + y * Scale);
            rect.Size = new SizeF(w * Scale, h * Scale);
            rect.Color = color;
            rect.Draw();
        }

        void Text(string caption, float x, float y, float scale, Color color, Alignment alignment = Alignment.Left)
        {
            text.Caption = caption;
            text.Position = new PointF(X + x * Scale, Y + y * Scale);
            text.Scale = scale * Scale;
            text.Color = color;
            text.Alignment = alignment;
            text.Draw();
        }

        static Color Lerp(Color a, Color b, float t)
        {
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }
    }
}
