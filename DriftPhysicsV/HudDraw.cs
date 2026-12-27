using System;
using System.Drawing;
using GTA.Native;
using GTA.UI;

namespace DriftPhysics
{
    /// <summary>
    /// Screen drawing with textures from driftgauge.ytd, in pixels of a screen 720 high and 720 × aspect ratio wide.
    /// Angles are degrees clockwise from 12 o'clock. Every color's alpha is scaled by Alpha.
    /// </summary>
    sealed class HudDraw
    {
        public const float Height = 720f;
        const string Dict = GaugeTextures.Dict;

        /// <summary>Largest angle one straight piece of an arc covers.</summary>
        const float MaxPieceAngle = 5f;

        /// <summary>Most that neighboring pieces of an arc overlap on its inner edge, pixels.</summary>
        const float MaxOverlap = 0.25f;

        /// <summary>Screen width in this space; set by BeginFrame.</summary>
        public float Width { get; private set; } = 1280f;
        public float Alpha = 1f;

        public void BeginFrame()
        {
            Width = Height * Screen.AspectRatio;
        }

        public static void Request()
        {
            Function.Call(Hash.REQUEST_STREAMED_TEXTURE_DICT, Dict, false);
        }

        public static bool IsLoaded()
        {
            return Function.Call<bool>(Hash.HAS_STREAMED_TEXTURE_DICT_LOADED, Dict);
        }

        public static void Release()
        {
            Function.Call(Hash.SET_STREAMED_TEXTURE_DICT_AS_NO_LONGER_NEEDED, Dict);
        }

        /// <summary>Angle in degrees, clockwise from up.</summary>
        public static PointF Polar(float cx, float cy, float r, float angle)
        {
            double a = angle * Math.PI / 180.0;
            return new PointF(cx + r * (float)Math.Sin(a), cy - r * (float)Math.Cos(a));
        }

        /// <summary>Part of a texture, UV u1 to u2 and v1 to v2, w × h centered on (x, y), turned clockwise by angle.</summary>
        public void Sprite(string texture, float x, float y, float w, float h, Color color, float angle = 0f,
            float u1 = 0f, float v1 = 0f, float u2 = 1f, float v2 = 1f)
        {
            int a = (int)(color.A * Alpha);
            if (a <= 0)
            {
                return;
            }
            Function.Call(Hash.DRAW_SPRITE_ARX_WITH_UV, Dict, texture, x / Width, y / Height, w / Width, h / Height,
                u1, v1, u2, v2, angle, (int)color.R, (int)color.G, (int)color.B, a, 0);
        }

        /// <summary>
        /// Bar with round ends from left, length long and h thick, centered on cy: the dot's halves and its middle column. Square
        /// ends without driftgauge.ytd.
        /// </summary>
        public void Capsule(float left, float cy, float length, float h, Color color)
        {
            if (length <= 0f)
            {
                return;
            }
            if (!IsLoaded())
            {
                Rect(left, cy, length, h, color);
                return;
            }
            float cap = Math.Min(h, length) / 2f;
            float middle = length - 2f * cap;
            Sprite("dot", left + cap / 2f, cy, cap, h, color, 0f, 0f, 0f, 0.5f, 1f);
            if (middle > 0f)
            {
                Sprite("dot", left + cap + middle / 2f, cy, middle, h, color, 0f, 0.5f, 0f, 0.5f, 1f);
            }
            Sprite("dot", left + length - cap / 2f, cy, cap, h, color, 0f, 0.5f, 0f, 1f, 1f);
        }

        /// <summary>Rectangle from left, centered on cy; needs no textures.</summary>
        public void Rect(float left, float cy, float width, float h, Color color)
        {
            int a = (int)(color.A * Alpha);
            if (width <= 0f || a <= 0)
            {
                return;
            }
            Function.Call(Hash.DRAW_RECT, (left + width / 2f) / Width, cy / Height, width / Width, h / Height,
                (int)color.R, (int)color.G, (int)color.B, a, false);
        }

        public static Color Lerp(Color a, Color b, float t)
        {
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        /// <summary>The game's HUD is hidden, or a pause menu, cutscene, or black screen covers it.</summary>
        public static bool IsHudHidden()
        {
            return Function.Call<bool>(Hash.IS_HUD_HIDDEN) || Function.Call<bool>(Hash.IS_PAUSE_MENU_ACTIVE)
                || Function.Call<bool>(Hash.IS_CUTSCENE_PLAYING) || Function.Call<bool>(Hash.IS_SCREEN_FADED_OUT);
        }

        /// <summary>
        /// Arc of radius r around (cx, cy), width wide, from angle a0 to a1, as end-to-end pieces of the line texture.
        /// Each piece reaches the next at the arc's outer edge; on the inner edge they overlap by at most MaxOverlap.
        /// </summary>
        public void Arc(float cx, float cy, float r, float width, float a0, float a1, Color color)
        {
            float span = a1 - a0;
            if (span <= 0.01f || color.A == 0 || r <= 0f)
            {
                return;
            }
            float h = width / GaugeTextures.LineCoverage;
            float maxStep = Math.Min(MaxPieceAngle, MaxOverlap / h * 180f / (float)Math.PI);
            int n = (int)Math.Ceiling(span / maxStep);
            float step = span / n;
            double half = step / 2.0 * Math.PI / 180.0;
            float chord = r * (float)Math.Cos(half);
            float length = 2f * (chord + h / 2f) * (float)Math.Tan(half);
            for (int i = 0; i < n; i++)
            {
                float mid = a0 + step * (i + 0.5f);
                PointF p = Polar(cx, cy, chord, mid);
                Sprite("line", p.X, p.Y, length, h, color, mid, 0.25f, 0f, 0.75f, 1f);
            }
        }

        /// <summary>Frame index of an atlas, drawn around (cx, cy), covering half pixels each way at scale k.</summary>
        public void Frame(string texture, int index, float cx, float cy, float half, float k, Color color)
        {
            index = Math.Max(0, Math.Min(GaugeTextures.Frames - 1, index));
            int row = index / GaugeTextures.AtlasCells, col = index % GaugeTextures.AtlasCells;
            const float size = GaugeTextures.AtlasSize, cell = GaugeTextures.AtlasCell;
            float u1 = (col * cell + 0.5f) / size, v1 = (row * cell + 0.5f) / size;
            float u2 = ((col + 1) * cell - 0.5f) / size, v2 = ((row + 1) * cell - 0.5f) / size;
            float w = 2f * half * k * (cell - 1f) / cell;
            Sprite(texture, cx, cy, w, w, color, 0f, u1, v1, u2, v2);
        }

        /// <summary>
        /// Text from the glyph atlas centered on (x, y), cap height cap pixels, over a soft shadow: a whole word when
        /// the atlas has it, else character by character.
        /// </summary>
        public void Text(string text, float x, float y, float cap, Color color)
        {
            Color shadow = Color.FromArgb(GaugeTextures.TextShadowAlpha * color.A / 255, 0, 0, 0);
            TextPass("glyphs_shadow", text, x, y, cap, shadow);
            TextPass("glyphs", text, x, y, cap, color);
        }

        void TextPass(string texture, string text, float x, float y, float cap, Color color)
        {
            if (text.Length > 1 && GaugeTextures.Glyphs.TryGetValue(text, out float[] word))
            {
                Glyph(texture, word, x, y, cap, color);
                return;
            }
            float total = 0f;
            foreach (char ch in text)
            {
                if (GaugeTextures.Glyphs.TryGetValue(ch.ToString(), out float[] g))
                {
                    total += Advance(g, cap);
                }
            }
            float left = x - total / 2f;
            foreach (char ch in text)
            {
                if (GaugeTextures.Glyphs.TryGetValue(ch.ToString(), out float[] g))
                {
                    float w = Advance(g, cap);
                    Glyph(texture, g, left + w / 2f, y, cap, color);
                    left += w;
                }
            }
        }

        /// <summary>A glyph's width without its padding.</summary>
        static float Advance(float[] g, float cap) => cap * (g[5] * g[4] - 2f * g[6]);

        void Glyph(string texture, float[] g, float x, float y, float cap, Color color)
        {
            float h = cap * g[5];
            Sprite(texture, x, y, h * g[4], h, color, 0f, g[0], g[1], g[2], g[3]);
        }
    }
}
