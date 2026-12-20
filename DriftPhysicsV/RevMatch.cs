using System;

namespace DriftPhysics
{
    /// <summary>Downshift rev-matching, with no game calls: the revs rise to the lower gear's over BlipTime.</summary>
    sealed class RevMatch
    {
        /// <summary>Time the revs take to rise, s.</summary>
        public const float BlipTime = 0.1f;
        /// <summary>Most revs a blip reaches: the rev limiter's.</summary>
        public const float MaxRpm = 1f;

        float from, to, time = BlipTime;

        public bool Active => time < BlipTime;

        /// <summary>
        /// Starts a blip for a shift between gears with these ratios, at rpm; false for an upshift. During a blip, the
        /// next one starts from where this one goes.
        /// </summary>
        public bool Start(float rpm, float fromRatio, float toRatio)
        {
            if (!(toRatio > fromRatio && fromRatio > 0f))
            {
                return false;
            }
            float settled = Active ? to : rpm;
            from = rpm;
            to = Math.Min(MaxRpm, settled * toRatio / fromRatio);
            time = 0f;
            return true;
        }

        /// <summary>Revs for this frame of the blip; NaN when there's none.</summary>
        public float Update(float dt)
        {
            if (!Active)
            {
                return float.NaN;
            }
            time += dt;
            return from + (to - from) * Math.Min(1f, time / BlipTime);
        }

        public void Stop() => time = BlipTime;
    }
}
