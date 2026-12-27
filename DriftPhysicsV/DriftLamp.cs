using System;
using System.Drawing;
using GTA;
using GTA.Math;
using GTA.Native;
using T = DriftPhysics.GaugeTextures;

namespace DriftPhysics
{
    /// <summary>The drift lamp's light and bar, from the drift and drift boost. Without game calls.</summary>
    sealed class DriftLampState
    {
        /// <summary>Flashes a second while drifting, and the light between them.</summary>
        public const float PulseHz = 2f, PulseLow = 0.35f;
        /// <summary>Light after a drift while its boost can still start.</summary>
        public const float ReadyLight = 0.5f;
        /// <summary>Seconds the light takes from none to full, and back; and the color between blue and gold.</summary>
        const float LightUp = 0.05f, LightDown = 0.25f, GoldTime = 0.1f;

        float drifting = -1f;

        /// <summary>Lamp's light, 0 to 1; and its color, 0 for blue to 1 for gold.</summary>
        public float Light { get; private set; }
        public float Gold { get; private set; }
        /// <summary>Bar's length, 0 to 1.</summary>
        public float Bar { get; private set; }

        public void Reset()
        {
            drifting = -1f;
            Light = Gold = Bar = 0f;
        }

        /// <summary>Call every frame; drift is whether the car is drifting, and boost this frame's drift boost.</summary>
        public void Update(float dt, bool drift, DriftBoostResult boost)
        {
            bool boosting = boost.Left > 0f;
            // Each drift starts at a flash's brightest.
            drifting = !drift || boosting ? -1f : drifting < 0f ? 0f : drifting + dt;
            float target = boosting ? 1f
                : drifting >= 0f ? PulseLow + (1f - PulseLow) * (0.5f + 0.5f * (float)Math.Cos(2.0 * Math.PI * PulseHz * drifting))
                : boost.Charge > 0f ? ReadyLight : 0f;
            Light = Toward(Light, target, dt / LightUp, dt / LightDown);
            if (boosting || target > 0f)
            {
                // The color stays as the light goes out.
                Gold = Toward(Gold, boosting ? 1f : 0f, dt / GoldTime, dt / GoldTime);
            }
            Bar = boosting ? boost.Left : boost.Charge;
        }

        static float Toward(float x, float target, float up, float down) => target > x ? Math.Min(target, x + up) : Math.Max(target, x - down);
    }

    /// <summary>
    /// A small lamp for drifts in the nitro bar's style: blue while drifting and gold during drift boost, with a bar for the
    /// boost built up, then left. X and Y as the nitro bar's. Drawn from driftgauge.ytd; without it, square.
    /// </summary>
    sealed class DriftLamp
    {
        const float Length = 110f, Thickness = 6f, LampSize = 13f, RimWidth = 1.5f, Gap = 5f, GlowSize = 3.2f, LabelCap = 8.5f, LabelGap = 6f;
        /// <summary>Label is drawn twice, this far apart, for thicker strokes than the stamp's; pixels.</summary>
        const float LabelBold = 0.5f;
        const float FadeTime = 0.3f;
        // Same layers as the nitro bar: before the HUD, then back to the default.
        const int DrawOrderBeforeHud = 1, DrawOrderDefault = 4;
        const string Label = "DRIFT";

        static readonly Color Track = Color.FromArgb(140, 0, 0, 0);
        static readonly Color Rim = Color.FromArgb(230, 190, 196, 202);
        static readonly Color Unlit = Color.FromArgb(255, 58, 64, 70);
        static readonly Color UnlitLabel = Color.FromArgb(230, 205, 210, 215);
        static readonly Color Blue = Color.FromArgb(255, 40, 200, 255);
        static readonly Color GoldColor = Color.FromArgb(255, 255, 190, 40);

        readonly HudDraw hud = new HudDraw();
        readonly DriftLampState state = new DriftLampState();
        float visibility;
        bool bar, checkedLabel, hasLabel;

        /// <summary>Switch; [DriftLamp] Enabled.</summary>
        public bool On;
        /// <summary>No lamp this frame; set by the script.</summary>
        public bool Hidden;
        /// <summary>Distance of the right end from the screen's right edge and of the center from the bottom, pixels, and size.</summary>
        public float X, Y, Scale;

        public void Load(IniFile ini)
        {
            On = ini.GetValue("DriftLamp", "Enabled", false);
            X = ini.GetValue("DriftLamp", "X", 40f);
            Y = ini.GetValue("DriftLamp", "Y", 66f);
            Scale = Math.Max(0.1f, ini.GetValue("DriftLamp", "Scale", 1f));
        }

        /// <summary>
        /// Measures and draws the lamp for this frame; show is whether the player drives a car with no gauge on the screen, and
        /// boostOn whether drift boost can act.
        /// </summary>
        public void Update(bool show, bool drift, bool boostOn, DriftBoostResult boost)
        {
            float dt = Game.LastFrameTime;
            show &= On && !Hidden && !HudDraw.IsHudHidden();
            if (show)
            {
                bar = boostOn;
                state.Update(dt, drift, boost);
            }
            visibility = show ? Math.Min(1f, visibility + dt / FadeTime) : Math.Max(0f, visibility - dt / FadeTime);
            if (visibility <= 0f)
            {
                state.Reset();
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
            float k = Scale, cy = HudDraw.Height - Y, right = hud.Width - X, size = LampSize * k, inner = size - 2f * RimWidth * k;
            Color lit = HudDraw.Lerp(Blue, GoldColor, state.Gold);
            bool textures = HudDraw.IsLoaded();
            if (bar)
            {
                float length = Length * k, h = Thickness * k, left = right - length;
                hud.Capsule(left, cy, length, h, Track);
                hud.Capsule(left, cy, length * state.Bar, h, lit);
                right = left - Gap * k;
            }
            float cx = right - size / 2f;
            if (!textures)
            {
                hud.Rect(cx - size / 2f, cy, size, size, Rim);
                hud.Rect(cx - inner / 2f, cy, inner, inner, HudDraw.Lerp(Unlit, lit, state.Light));
                return;
            }
            float glow = size * GlowSize;
            hud.Sprite("blob", cx, cy, glow, glow, Color.FromArgb((int)(200f * state.Light), lit));
            hud.Sprite("dot", cx, cy, size, size, Rim);
            hud.Sprite("dot", cx, cy, inner, inner, HudDraw.Lerp(Unlit, lit, state.Light));
            // A highlight at the lamp's top, as on glass.
            hud.Sprite("dot", cx, cy - inner * 0.2f, inner * 0.5f, inner * 0.3f, Color.FromArgb(90, 255, 255, 255));
            if (HasLabel())
            {
                float cap = LabelCap * k, width = Label.Length * T.StampAdvance * cap;
                float textLeft = cx - size / 2f - LabelGap * k - width, baseline = cy + cap / 2f;
                Color color = HudDraw.Lerp(UnlitLabel, HudDraw.Lerp(lit, Color.White, 0.35f), state.Light);
                foreach (string texture in new[] { "stamp_shadow", "stamp" })
                {
                    Color c = texture == "stamp" ? Color.FromArgb((int)(color.A * visibility), color) : Color.FromArgb((int)(220f * visibility), 0, 0, 0);
                    foreach (float side in new[] { -0.5f, 0.5f })
                    {
                        StampFx.Text(texture, Label, (textLeft + side * LabelBold * k) / hud.Width, baseline / HudDraw.Height, cap / hud.Width, cap / HudDraw.Height, c);
                    }
                }
            }
        }

        /// <summary>driftgauge.ytd, once loaded, has the stamp's font; those before 1.8.0 don't.</summary>
        bool HasLabel()
        {
            if (!checkedLabel)
            {
                checkedLabel = true;
                Vector3 size = Function.Call<Vector3>(Hash.GET_TEXTURE_RESOLUTION, T.Dict, "stamp");
                hasLabel = (int)size.X == T.StampWidth && (int)size.Y == T.StampHeight;
            }
            return hasLabel;
        }
    }
}
