using System;

namespace DriftPhysics
{
    /// <summary>
    /// Braking from a gear too low for the car's speed, with no game calls: none up to the gear's top speed, then rising
    /// to the most at FullOver past it.
    /// </summary>
    static class EngineBraking
    {
        /// <summary>Speed past the gear's top speed, as a fraction of it, where the braking is greatest.</summary>
        public const float FullOver = 0.3f;

        /// <summary>Deceleration, m/s², at forward speed, m/s, in a gear with this top speed; clutch scales it.</summary>
        public static float Decel(float speed, float gearTop, float clutch, float maxDecel)
        {
            if (!(gearTop > 0f) || speed <= gearTop)
            {
                return 0f;
            }
            float over = (speed / gearTop - 1f) / FullOver;
            return maxDecel * Math.Min(1f, over) * Math.Max(0f, Math.Min(1f, clutch));
        }
    }
}
