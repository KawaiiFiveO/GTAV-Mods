using System;
using System.Drawing;
using GTA;
using GTA.Native;
using T = DriftPhysics.GaugeTextures;

namespace DriftPhysics
{
    /// <summary>
    /// Nitro level when the gauge doesn't show: a small rounded bar with the nitro bottle, BarX and BarY pixels from the
    /// screen's bottom-right corner, in pixels of a 720-high screen. Drawn from driftgauge.ytd; without it, a plain bar.
    /// </summary>
    sealed class NitroBar
    {
        const float Length = 110f, Thickness = 6f, IconHeight = 18f, Gap = 6f;
        const float FadeTime = 0.3f, FlashTime = 0.25f;
        const int BottleAlpha = 225;
        // Same layers as the gauge: before the HUD, so street names draw over the bar, then back to the default.
        const int DrawOrderBeforeHud = 1, DrawOrderDefault = 4;

        static readonly Color Track = Color.FromArgb(140, 0, 0, 0);
        static readonly Color Blue = Color.FromArgb(255, 55, 160, 248);
        static readonly Color BlueFiring = Color.FromArgb(255, 95, 185, 255);
        static readonly Color Navy = Color.FromArgb(255, 20, 50, 110);

        readonly HudDraw hud = new HudDraw();
        float visibility, flash, level;
        bool firing, wasFull;
        int vehicle;

        /// <summary>Distance of the bar's right end from the screen's right edge and of its center from the bottom, and size.</summary>
        public float X = 40f, Y = 40f, Scale = 1f;

        /// <summary>Measures and draws the bar for this frame; show is false to fade it out.</summary>
        public void Update(bool show, Nitro nitro)
        {
            float dt = Game.LastFrameTime;
            if (show)
            {
                bool full = nitro.Level >= 0.999f;
                if (nitro.Vehicle.Handle != vehicle || visibility <= 0f)
                {
                    vehicle = nitro.Vehicle.Handle;
                    wasFull = full;
                    flash = 0f;
                }
                if (full && !wasFull)
                {
                    flash = 1f;
                }
                wasFull = full;
                level = nitro.Level;
                firing = nitro.Firing;
            }
            flash = Math.Max(0f, flash - dt / FlashTime);
            visibility = show ? Math.Min(1f, visibility + dt / FadeTime) : Math.Max(0f, visibility - dt / FadeTime);
            if (visibility <= 0f)
            {
                return;
            }
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_ORDER, DrawOrderBeforeHud);
            Draw();
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_ORDER, DrawOrderDefault);
        }

        void Draw()
        {
            hud.BeginFrame();
            hud.Alpha = visibility;
            float k = Scale, length = Length * k, h = Thickness * k;
            float right = hud.Width - X, cy = HudDraw.Height - Y, left = right - length;
            Color fill = Lerp(firing ? BlueFiring : Blue, Color.White, flash);
            float filled = length * Math.Max(0f, Math.Min(1f, level));

            if (!HudDraw.IsLoaded())
            {
                // driftgauge.ytd not installed: square ends.
                Rect(left, cy, length, h, Track);
                Rect(left, cy, filled, h, fill);
                return;
            }
            Capsule(left, cy, length, h, Track);
            if (filled > 0f)
            {
                Capsule(left, cy, filled, h, fill);
            }

            // Bottle: navy, filled from the bottom to the level, as on the gauge.
            float bh = IconHeight * k, bw = bh * T.BottleWidth / T.BottleHeight;
            float bx = left - Gap * k - bw / 2f;
            hud.Sprite("bottle", bx, cy, bw, bh, WithAlpha(Navy, BottleAlpha));
            float v = T.BottleFillBottom - (T.BottleFillBottom - T.BottleFillTop) * Math.Max(0f, Math.Min(1f, level));
            if (v < T.BottleFillBottom)
            {
                hud.Sprite("bottle", bx, cy - bh / 2f + bh * (1f + v) / 2f, bw, bh * (1f - v), WithAlpha(fill, BottleAlpha), 0f, 0f, v, 1f, 1f);
            }
        }

        /// <summary>Bar with round ends from left, length long and h thick, centered on cy: the dot's halves and its middle column.</summary>
        void Capsule(float left, float cy, float length, float h, Color color)
        {
            float cap = Math.Min(h, length) / 2f;
            float middle = length - 2f * cap;
            hud.Sprite("dot", left + cap / 2f, cy, cap, h, color, 0f, 0f, 0f, 0.5f, 1f);
            if (middle > 0f)
            {
                hud.Sprite("dot", left + cap + middle / 2f, cy, middle, h, color, 0f, 0.5f, 0f, 0.5f, 1f);
            }
            hud.Sprite("dot", left + length - cap / 2f, cy, cap, h, color, 0f, 0.5f, 0f, 1f, 1f);
        }

        void Rect(float left, float cy, float width, float h, Color color)
        {
            int a = (int)(color.A * visibility);
            if (width <= 0f || a <= 0)
            {
                return;
            }
            Function.Call(Hash.DRAW_RECT, (left + width / 2f) / hud.Width, cy / HudDraw.Height, width / hud.Width, h / HudDraw.Height,
                (int)color.R, (int)color.G, (int)color.B, a, false);
        }

        static Color WithAlpha(Color c, int alpha) => Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), c);

        static Color Lerp(Color a, Color b, float t)
        {
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }
    }
}
