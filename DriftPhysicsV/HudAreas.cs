// Places of the HUD on the screen, for DriftPhysicsV.fx, without game calls.

using System;
using System.Drawing;

namespace DriftPhysics
{
    /// <summary>Areas of the HUD, as shares of the screen's width and height from its top left corner.</summary>
    static class HudAreas
    {
        /// <summary>
        /// Data that Radar Detector shares through the script AppDomain. Each mod can be an older release than the other: keep
        /// names and types the same. Panels: float[] of left, top, width, and height for each of its solid panels. Frame: int
        /// of Game.FrameCount when they were drawn.
        /// </summary>
        public const string PanelsKey = "RadarDetector.HudPanels", FrameKey = "RadarDetector.HudPanelsFrame";
        /// <summary>Frames that panels count for after they were drawn, as scripts run in any order.</summary>
        public const int MaxAge = 2;

        const int Values = 4;

        /// <summary>
        /// Panels from shared data, at most BridgeData.MaxPanels, inside the screen; none from data that's old, or isn't as
        /// described above.
        /// </summary>
        public static RectangleF[] Panels(object panels, object frame, int now)
        {
            if (!(panels is float[] values) || !(frame is int drawn) || values.Length % Values != 0 || Math.Abs((long)now - drawn) > MaxAge)
            {
                return Array.Empty<RectangleF>();
            }
            var areas = new RectangleF[Math.Min(values.Length / Values, BridgeData.MaxPanels)];
            for (int i = 0; i < areas.Length; i++)
            {
                areas[i] = Inside(values[i * Values], values[i * Values + 1], values[i * Values + 2], values[i * Values + 3]);
            }
            return areas;
        }

        /// <summary>Square around a round gauge at x, y, of radius, all in pixels of a screen width by height.</summary>
        public static RectangleF Around(float x, float y, float radius, float width, float height) =>
            new RectangleF((x - radius) / width, (y - radius) / height, 2f * radius / width, 2f * radius / height);

        /// <summary>The part of an area inside the screen; empty for one with no size, or a value that isn't a number.</summary>
        static RectangleF Inside(float left, float top, float width, float height)
        {
            float right = Share(left + width), bottom = Share(top + height);
            left = Share(left);
            top = Share(top);
            return right > left && bottom > top ? RectangleF.FromLTRB(left, top, right, bottom) : RectangleF.Empty;
        }

        static float Share(float value) => float.IsNaN(value) ? float.NaN : MathUtil.Clamp(value, 0f, 1f);
    }
}
