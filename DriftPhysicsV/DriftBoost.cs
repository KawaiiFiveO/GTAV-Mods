using System;

namespace DriftPhysics
{
    /// <summary>Drift boost settings, from [DriftBoost] with per-handling overrides in [Handling.NAME].</summary>
    sealed class DriftBoostSettings
    {
        /// <summary>Torque added at full strength, as a share of the engine's.</summary>
        public float Torque = 1f;
        /// <summary>Seconds of drifting that give full strength.</summary>
        public float ChargeTime = 1.5f;
        /// <summary>Seconds the boost takes to build, stays full, and takes to fade.</summary>
        public float BuildTime = 0.2f, HoldTime = 0.75f, FadeTime = 0.75f;
        /// <summary>Sideways acceleration at full strength that turns the direction of travel toward the nose as the car straightens, m/s².</summary>
        public float Pull = 10f;

        public static DriftBoostSettings Read(IniFile ini, string section, string prefix, DriftBoostSettings fallback)
        {
            DriftBoostSettings d = fallback ?? new DriftBoostSettings();
            return new DriftBoostSettings
            {
                Torque = Math.Max(0f, ini.GetValue(section, prefix + "Torque", d.Torque)),
                ChargeTime = Math.Max(0f, ini.GetValue(section, prefix + "ChargeTime", d.ChargeTime)),
                BuildTime = Math.Max(0f, ini.GetValue(section, prefix + "BuildTime", d.BuildTime)),
                HoldTime = Math.Max(0f, ini.GetValue(section, prefix + "HoldTime", d.HoldTime)),
                FadeTime = Math.Max(0f, ini.GetValue(section, prefix + "FadeTime", d.FadeTime)),
                Pull = Math.Max(0f, ini.GetValue(section, prefix + "Pull", d.Pull)),
            };
        }
    }

    /// <summary>Drift boost on the player's car this frame.</summary>
    struct DriftBoostResult
    {
        /// <summary>Strength the drift has built up, 0 to 1.</summary>
        public float Charge;
        /// <summary>Torque added, as a share of the engine's; 0 with no boost.</summary>
        public float Torque;
        /// <summary>Sideways acceleration toward the nose, m/s²; unsigned.</summary>
        public float Pull;
        /// <summary>Boost still to come at the drift's strength, 0 to 1, falling as it fades; 0 with no boost.</summary>
        public float Left;
    }

    /// <summary>
    /// Drift boost: a drift builds up strength by its length. As the car straightens, the direction of travel is pulled toward
    /// the nose; once it's straight, slide power's multiplier is held up for a moment. Both need the throttle.
    /// </summary>
    sealed class DriftBoost
    {
        /// <summary>A slide counts from this angle, degrees, and speed, m/s.</summary>
        const float MinSlide = 15f, MinSpeed = 8f;
        /// <summary>
        /// The boost starts after StartTime seconds below StartSlide degrees, at most StartWindow seconds after the slide.
        /// Rotating at StartYaw deg/s or more, or countersteering by StartCounter or more, the car is likely on its way to a
        /// slide to the other side.
        /// </summary>
        const float StartSlide = 5f, StartTime = 0.1f, StartYaw = 40f, StartCounter = 0.3f, StartWindow = 1.5f;
        const float MinThrottle = 0.5f, MaxBrake = 0.1f;
        /// <summary>Rotation back toward straight where the pull starts and where it's full, deg/s.</summary>
        const float PullYawStart = 10f, PullYawFull = 30f;
        /// <summary>Steering further into the slide where the pull starts to fade, and where it's off.</summary>
        const float PullFadeInput = 0.05f, PullOffInput = 0.3f;
        /// <summary>Seconds the pull takes from none to full, and back.</summary>
        const float PullBuildTime = 0.1f;

        readonly PerHandling<DriftBoostSettings> settings = new PerHandling<DriftBoostSettings>("DriftBoost", DriftBoostSettings.Read);

        public bool On;
        /// <summary>Values in place of the settings', for tests in the Debug menu; NaN for none.</summary>
        public float TestTorque = float.NaN, TestPull = float.NaN;
        public DriftBoostResult Player;

        int car, side;
        /// <summary>Seconds of the drift, since the slide, below StartSlide, and of the boost, negative with none.</summary>
        float charged, sinceSlide, calm, boosted = -1f;
        float strength, pull, lastSlide;

        public void Load(IniFile ini)
        {
            settings.Load(ini);
            On = ini.GetValue("DriftBoost", "Enabled", false);
        }

        public void Reset()
        {
            Player = default;
            side = 0;
            charged = sinceSlide = calm = strength = pull = lastSlide = 0f;
            boosted = -1f;
        }

        /// <summary>Measures the drift, and pulls the car; before slide power, which takes Player.Torque.</summary>
        public void Update(VehicleState state, bool active)
        {
            if (!On || !active || !state.PlayerDrives)
            {
                Reset();
                return;
            }
            if (state.Handle != car)
            {
                Reset();
                car = state.Handle;
            }
            Player = default;
            DriftBoostSettings s = settings.For(state.HandlingName);
            float dt = state.Dt, slide = Math.Abs(state.SlipAngle);
            bool forward = state.LocalVelocity.Y > 0f && !state.InAir;
            bool driving = forward && state.ThrottleInput > MinThrottle && state.BrakeInput < MaxBrake && !state.HandbrakeInput;

            if (forward && slide >= MinSlide && state.Speed >= MinSpeed)
            {
                int now = Math.Sign(state.SlipAngle);
                if (now != side)
                {
                    side = now;
                    charged = 0f;
                }
                charged += dt;
                sinceSlide = 0f;
                boosted = -1f;
            }
            else
            {
                sinceSlide += dt;
                if (sinceSlide > StartWindow)
                {
                    charged = 0f;
                }
            }
            Player.Charge = s.ChargeTime > 0f ? Math.Min(1f, charged / s.ChargeTime) : charged > 0f ? 1f : 0f;

            UpdatePull(state, float.IsNaN(TestPull) ? s.Pull : TestPull, driving);

            calm = slide < StartSlide ? calm + dt : 0f;
            if (charged > 0f && calm >= StartTime && Math.Abs(state.YawRate) < StartYaw && -state.SteerInput * side < StartCounter && driving)
            {
                strength = Player.Charge;
                charged = 0f;
                boosted = 0f;
            }
            if (boosted >= 0f)
            {
                boosted = driving && boosted < s.BuildTime + s.HoldTime + s.FadeTime ? boosted + dt : -1f;
                float most = float.IsNaN(TestTorque) ? s.Torque : TestTorque;
                Player.Torque = most * strength * Share(s, boosted);
                Player.Left = most <= 0f ? 0f : strength * (boosted >= 0f && boosted < s.BuildTime ? 1f : Share(s, boosted));
            }
            lastSlide = slide;
        }

        /// <summary>Turns the direction of travel toward the nose while the car rotates back out of a charged slide.</summary>
        void UpdatePull(VehicleState state, float most, bool driving)
        {
            float slide = Math.Abs(state.SlipAngle), target = 0f;
            int now = Math.Sign(state.SlipAngle);
            if (driving && charged > 0f && now == side && slide < lastSlide)
            {
                // Slip and yaw rate share a sign while the nose turns further from the direction of travel, and slip and
                // steering while steering that way.
                target = most * Player.Charge
                    * MathUtil.Ramp(-state.YawRate * side, PullYawStart, PullYawFull, 0f, 1f)
                    * MathUtil.Ramp(state.SteerInput * side, PullFadeInput, PullOffInput, 1f, 0f)
                    * MathUtil.Ramp(slide, StartSlide, MinSlide, 0f, 1f);
            }
            float step = most * state.Dt / PullBuildTime;
            pull = MathUtil.Clamp(target, pull - step, pull + step);
            if (pull <= 0f || !driving || now != side || state.Speed < 1f)
            {
                pull = 0f;
                return;
            }
            // Not past the nose.
            state.TurnTravel(Math.Min(pull * state.Dt, slide * MathUtil.Rad * state.Speed), state.Speed);
            Player.Pull = pull;
        }

        /// <summary>Boost's share of its full torque, seconds after its start; 0 before and after it.</summary>
        internal static float Share(DriftBoostSettings s, float time)
        {
            if (time < 0f)
            {
                return 0f;
            }
            float fade = time - s.BuildTime - s.HoldTime;
            return time < s.BuildTime ? time / s.BuildTime : fade <= 0f ? 1f : fade < s.FadeTime ? 1f - fade / s.FadeTime : 0f;
        }
    }
}
