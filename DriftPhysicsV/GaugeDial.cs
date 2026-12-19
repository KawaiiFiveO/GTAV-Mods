using System;

namespace DriftPhysics
{
    /// <summary>The gauge's tachometer: where the game's RPM shows on the dial, 0 to 10 in thousands.</summary>
    static class GaugeDial
    {
        /// <summary>Dial at the game's idle, PowerCurve.IdleRevs.</summary>
        public const float Idle = 0.9f;

        /// <summary>
        /// RPM 0 to idle shows as 0 to Idle, and idle to the rev limiter, RPM 1.0, as Idle to the start of the red zone.
        /// </summary>
        public static float Of(float rpm)
        {
            float dial = rpm < PowerCurve.IdleRevs
                ? rpm / PowerCurve.IdleRevs * Idle
                : Idle + (rpm - PowerCurve.IdleRevs) / (1f - PowerCurve.IdleRevs) * (GaugeTextures.Redline - Idle);
            return Math.Max(0f, Math.Min(GaugeTextures.Redline, dial));
        }
    }
}
