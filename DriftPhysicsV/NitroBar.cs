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

        /// <summary>With nitro charges: each bottle's size against the one bottle, and the space between them, pixels.</summary>
        const float ChargeBottleScale = 0.7f, ChargeBottleSpace = 2.5f;

        readonly HudDraw hud = new HudDraw();
        float visibility, flash, bottleFlash, ring, level, burn, refill;
        bool firing, wasFull;
        int vehicle, charges, ready, wasReady, flashBottle;

        /// <summary>Distance of the bar's right end from the screen's right edge and of its center from the bottom, and size.</summary>
        public float X = 40f, Y = 40f, Scale = 1f;

        /// <summary>Measures and draws the bar for this frame; show is false to fade it out.</summary>
        public void Update(bool show, Nitro nitro)
        {
            float dt = Game.LastFrameTime;
            if (show)
            {
                bool full = nitro.Ring >= 0.999f;
                if (nitro.Vehicle.Handle != vehicle || visibility <= 0f)
                {
                    vehicle = nitro.Vehicle.Handle;
                    wasFull = full;
                    wasReady = nitro.Ready;
                    flash = bottleFlash = 0f;
                }
                // A white flash of the bar when it fills or a charge refills, and of the bottle that filled.
                charges = nitro.Charges;
                bool barFilled = full && !wasFull && !nitro.Firing;
                bool chargeFilled = nitro.Ready > wasReady;
                if (barFilled || chargeFilled)
                {
                    flash = 1f;
                }
                if (charges == 0 ? barFilled : chargeFilled)
                {
                    bottleFlash = 1f;
                    flashBottle = nitro.Ready - 1;
                }
                wasFull = full;
                wasReady = nitro.Ready;
                ring = nitro.Ring;
                level = nitro.Level;
                ready = nitro.Ready;
                burn = nitro.Burn;
                refill = nitro.Refill;
                firing = nitro.Firing;
            }
            flash = Math.Max(0f, flash - dt / FlashTime);
            bottleFlash = Math.Max(0f, bottleFlash - dt / FlashTime);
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
            Color baseColor = firing ? BlueFiring : Blue;
            Color fill = Lerp(baseColor, Color.White, flash);
            float filled = length * Math.Max(0f, Math.Min(1f, ring));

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

            // Bottle: navy, filled from the bottom to the level, as on the gauge; with charges, a smaller bottle for each.
            float bh = IconHeight * k, bw = bh * T.BottleWidth / T.BottleHeight;
            Color empty = WithAlpha(Navy, BottleAlpha);
            if (charges > 0)
            {
                // Only the burning bottle in the firing color.
                float cw = bw * ChargeBottleScale, space = ChargeBottleSpace * k;
                float rowWidth = charges * cw + (charges - 1) * space;
                NitroBottles.Row(hud, left - Gap * k - rowWidth / 2f, cy + bh / 2f, cw, bh * ChargeBottleScale, space,
                    charges, ready, burn, refill, empty, WithAlpha(Blue, BottleAlpha), flashBottle,
                    WithAlpha(Lerp(Blue, Color.White, bottleFlash), BottleAlpha), WithAlpha(BlueFiring, BottleAlpha));
            }
            else
            {
                NitroBottles.Draw(hud, left - Gap * k - bw / 2f, cy, bw, bh, level, empty,
                    WithAlpha(Lerp(baseColor, Color.White, bottleFlash), BottleAlpha));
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

    /// <summary>Nitro bottles from the bottle texture in driftgauge.ytd, for the gauge and the bar.</summary>
    static class NitroBottles
    {
        /// <summary>One bottle centered on x, y, w by h: empty, filled from the bottom to fill, 0 to 1.</summary>
        public static void Draw(HudDraw hud, float x, float y, float w, float h, float fill, Color empty, Color full)
        {
            hud.Sprite("bottle", x, y, w, h, empty);
            float v = T.BottleFillBottom - (T.BottleFillBottom - T.BottleFillTop) * Math.Max(0f, Math.Min(1f, fill));
            if (v < T.BottleFillBottom)
            {
                // The bottle's lower part again, in the fill color.
                hud.Sprite("bottle", x, y - h / 2f + h * (1f + v) / 2f, w, h * (1f - v), full, 0f, 0f, v, 1f, 1f);
            }
        }

        /// <summary>
        /// A row of count bottles, centered on x with their bottoms on bottom, space apart: ready full ones, then the
        /// burning one draining while burn is above 0, in burnColor, then the next one filling to refill, then empty
        /// ones. Bottle flashIndex fills in flashColor.
        /// </summary>
        public static void Row(HudDraw hud, float x, float bottom, float w, float h, float space, int count, int ready,
            float burn, float refill, Color empty, Color full, int flashIndex, Color flashColor, Color burnColor)
        {
            float first = x - (count * w + (count - 1) * space) / 2f + w / 2f;
            int refilling = burn > 0f ? ready + 1 : ready;
            for (int i = 0; i < count; i++)
            {
                float fill = i < ready ? 1f : burn > 0f && i == ready ? burn : i == refilling ? refill : 0f;
                Color color = burn > 0f && i == ready ? burnColor : i == flashIndex ? flashColor : full;
                Draw(hud, first + i * (w + space), bottom - h / 2f, w, h, fill, empty, color);
            }
        }
    }
}
