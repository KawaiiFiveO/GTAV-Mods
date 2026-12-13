namespace DriftPhysics
{
    /// <summary>Realistic power's settings, from [Power] with per-handling overrides as Power.KEY in [Handling.NAME].</summary>
    sealed class PowerSettings
    {
        /// <summary>Without a turbo: torque's share at idle, full at PeakRevs, and its share at the rev limit.</summary>
        public float LowRevTorque = 0.75f, PeakRevs = 0.6f, HighRevTorque = 1f;
        /// <summary>
        /// With a turbo: torque's share off boost and at full boost; revs where boost is full; and times to full boost and
        /// back, s.
        /// </summary>
        public float OffBoostTorque = 0.6f, BoostTorque = 1.15f, BoostRevs = 0.5f, SpoolTime = 1f, DropTime = 0.3f;
        /// <summary>Degrees added to slide power's angles, so a straight launch's slide angle adds nothing.</summary>
        public float SlideDeadZone = 5f;

        public static PowerSettings Read(IniFile ini, string section, string prefix, PowerSettings fallback)
        {
            PowerSettings d = fallback ?? new PowerSettings();
            return new PowerSettings
            {
                LowRevTorque = MathUtil.Clamp(ini.GetValue(section, prefix + "LowRevTorque", d.LowRevTorque), 0.2f, 1.5f),
                PeakRevs = MathUtil.Clamp(ini.GetValue(section, prefix + "PeakRevs", d.PeakRevs), PowerCurve.IdleRevs + 0.05f, 1f),
                HighRevTorque = MathUtil.Clamp(ini.GetValue(section, prefix + "HighRevTorque", d.HighRevTorque), 0.2f, 1.5f),
                OffBoostTorque = MathUtil.Clamp(ini.GetValue(section, prefix + "OffBoostTorque", d.OffBoostTorque), 0.2f, 1.5f),
                BoostTorque = MathUtil.Clamp(ini.GetValue(section, prefix + "BoostTorque", d.BoostTorque), 0.2f, 2f),
                BoostRevs = MathUtil.Clamp(ini.GetValue(section, prefix + "BoostRevs", d.BoostRevs), PowerCurve.IdleRevs + PowerCurve.BoostBuild, 1f),
                SpoolTime = MathUtil.Clamp(ini.GetValue(section, prefix + "SpoolTime", d.SpoolTime), 0f, 10f),
                DropTime = MathUtil.Clamp(ini.GetValue(section, prefix + "DropTime", d.DropTime), 0f, 10f),
                SlideDeadZone = MathUtil.Clamp(ini.GetValue(section, prefix + "SlideDeadZone", d.SlideDeadZone), 0f, 45f),
            };
        }
    }

    /// <summary>
    /// Realistic power's torque share for one car: by revs without a turbo, or by a boost that builds with revs and
    /// throttle with one. No game calls.
    /// </summary>
    sealed class PowerCurve
    {
        /// <summary>The game's revs at idle; its rev limit is 1.</summary>
        public const float IdleRevs = 0.2f;
        /// <summary>Revs below BoostRevs where boost starts to build.</summary>
        public const float BoostBuild = 0.15f;

        /// <summary>Boost, 0 to 1.</summary>
        public float Boost { get; private set; }
        /// <summary>Torque's share this frame.</summary>
        public float Torque { get; private set; } = 1f;

        public void Reset()
        {
            Boost = 0f;
            Torque = 1f;
        }

        /// <summary>One frame: revs, IdleRevs to 1; throttle, 0 to 1; whether the car has a turbo; and the frame's length, s.</summary>
        public float Update(PowerSettings s, float revs, float throttle, bool turbo, float dt)
        {
            if (!turbo)
            {
                Boost = 0f;
                Torque = revs < s.PeakRevs
                    ? MathUtil.Ramp(revs, IdleRevs, s.PeakRevs, s.LowRevTorque, 1f)
                    : MathUtil.Ramp(revs, s.PeakRevs, 1f, 1f, s.HighRevTorque);
                return Torque;
            }
            float target = MathUtil.Clamp(throttle, 0f, 1f) * MathUtil.Ramp(revs, s.BoostRevs - BoostBuild, s.BoostRevs, 0f, 1f);
            Boost = Approach(Boost, target, s.SpoolTime, s.DropTime, dt);
            Torque = s.OffBoostTorque + (s.BoostTorque - s.OffBoostTorque) * Boost;
            return Torque;
        }

        /// <summary>Value moved toward target at 1 per rise seconds going up and 1 per fall seconds going down.</summary>
        static float Approach(float value, float target, float rise, float fall, float dt)
        {
            if (target > value)
            {
                return rise > 0f ? System.Math.Min(target, value + dt / rise) : target;
            }
            return fall > 0f ? System.Math.Max(target, value - dt / fall) : target;
        }
    }
}
