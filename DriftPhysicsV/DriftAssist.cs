using System;
using System.Globalization;
using GTA;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>Drift assist settings, from [DriftAssist] with per-handling overrides in [Handling.NAME].</summary>
    sealed class DriftAssistSettings
    {
        public bool Enabled = true;
        public bool RearGrip = true, YawDamping = true;

        /// <summary>Rear grip factor against curve input 0 to 1, evenly spaced; inputs above 1 use the last value.</summary>
        public float[] GripCurve = { 1.10f, 0.93f, 0.86f, 0.82f, 0.80f, 0.79f, 0.78f, 0.77f, 0.765f, 0.76f };
        /// <summary>Curve input = k × |yaw rate, rad/s| + (1 − k) × |slip angle, rad|; per drivetrain class.</summary>
        public float FwdK = 0.35f, AwdK = 0.55f, RwdK = 0.5f;
        /// <summary>Rear grip factor = curve × scale; per drivetrain class.</summary>
        public float FwdScale = 1f, AwdScale = 1f, RwdScale = 1.125f;

        /// <summary>Yaw damping rate = K × curve(|slip angle|), 1/s; K per drivetrain class.</summary>
        public float FwdDamping = 7f, AwdDamping = 5f, RwdDamping = 10f;
        public float DampingStrength = 1f;
        /// <summary>Yaw damping curve at slip angles of 0, 15, 30, 45, 60, 89, and 90°.</summary>
        public float[] DampingCurve = { 0f, 0.1f, 0.45f, 0.85f, 0.95f, 1.15f, 0f };

        /// <summary>Below this speed, m/s, the assist is off.</summary>
        public float MinSpeed = 1f;

        /// <summary>
        /// Momentum: while sliding past MomentumMinSlide degrees, at MomentumMinThrottle or more and without brakes,
        /// MomentumRefund of the speed lost each frame is given back along the direction of travel; full from
        /// MomentumFullSlide degrees.
        /// </summary>
        public bool Momentum = true;
        public float MomentumRefund = 0.6f, MomentumMinSlide = 10f, MomentumFullSlide = 25f, MomentumMinThrottle = 0.5f;
        /// <summary>
        /// From MomentumFadeStart to MomentumFadeEnd, m/s, the refund goes from MomentumRefund to MomentumRefundFast, and
        /// MomentumTurn of the speed lost, from none, turns the direction of travel toward the nose.
        /// </summary>
        public float MomentumRefundFast = 0.2f, MomentumTurn = 0.4f, MomentumFadeStart = 22.2f, MomentumFadeEnd = 33.3f;

        public static DriftAssistSettings Read(IniFile ini, string section, string prefix, DriftAssistSettings fallback)
        {
            DriftAssistSettings d = fallback ?? new DriftAssistSettings();
            return new DriftAssistSettings
            {
                Enabled = ini.GetValue(section, prefix + "Enabled", d.Enabled),
                RearGrip = ini.GetValue(section, prefix + "RearGrip", d.RearGrip),
                YawDamping = ini.GetValue(section, prefix + "YawDamping", d.YawDamping),
                GripCurve = Floats(ini.GetValue(section, prefix + "GripCurve", ""), d.GripCurve, 2),
                FwdK = ini.GetValue(section, prefix + "FwdK", d.FwdK),
                AwdK = ini.GetValue(section, prefix + "AwdK", d.AwdK),
                RwdK = ini.GetValue(section, prefix + "RwdK", d.RwdK),
                FwdScale = ini.GetValue(section, prefix + "FwdScale", d.FwdScale),
                AwdScale = ini.GetValue(section, prefix + "AwdScale", d.AwdScale),
                RwdScale = ini.GetValue(section, prefix + "RwdScale", d.RwdScale),
                FwdDamping = ini.GetValue(section, prefix + "FwdDamping", d.FwdDamping),
                AwdDamping = ini.GetValue(section, prefix + "AwdDamping", d.AwdDamping),
                RwdDamping = ini.GetValue(section, prefix + "RwdDamping", d.RwdDamping),
                DampingStrength = ini.GetValue(section, prefix + "DampingStrength", d.DampingStrength),
                DampingCurve = Floats(ini.GetValue(section, prefix + "DampingCurve", ""), d.DampingCurve, 7),
                MinSpeed = ini.GetValue(section, prefix + "MinSpeed", d.MinSpeed),
                Momentum = ini.GetValue(section, prefix + "Momentum", d.Momentum),
                MomentumRefund = ini.GetValue(section, prefix + "MomentumRefund", d.MomentumRefund),
                MomentumMinSlide = ini.GetValue(section, prefix + "MomentumMinSlide", d.MomentumMinSlide),
                MomentumFullSlide = ini.GetValue(section, prefix + "MomentumFullSlide", d.MomentumFullSlide),
                MomentumMinThrottle = ini.GetValue(section, prefix + "MomentumMinThrottle", d.MomentumMinThrottle),
                MomentumRefundFast = ini.GetValue(section, prefix + "MomentumRefundFast", d.MomentumRefundFast),
                MomentumTurn = ini.GetValue(section, prefix + "MomentumTurn", d.MomentumTurn),
                MomentumFadeStart = ini.GetValue(section, prefix + "MomentumFadeStart", d.MomentumFadeStart),
                MomentumFadeEnd = ini.GetValue(section, prefix + "MomentumFadeEnd", d.MomentumFadeEnd),
            };
        }

        /// <summary>Comma-separated numbers; fallback when empty, unreadable, or fewer than min values.</summary>
        static float[] Floats(string text, float[] fallback, int min)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return fallback;
            }
            string[] parts = text.Split(',');
            var values = new float[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
                {
                    return fallback;
                }
            }
            return values.Length >= min ? values : fallback;
        }
    }

    enum Drivetrain { Fwd, Awd, Rwd }

    /// <summary>The drift assist's work on the player's car this frame.</summary>
    struct DriftAssistResult
    {
        public bool Active;
        public Drivetrain Class;
        /// <summary>Rear grip curve input, and the drift rear grip factor; 0 while the drift assist doesn't set rear grip.</summary>
        public float GripInput, GripFactor;
        /// <summary>Yaw damping rate, 1/s; 0 while the car rotates back toward straight.</summary>
        public float YawDampRate;
        /// <summary>Speed given back this frame, m/s per second.</summary>
        public float Momentum;
        /// <summary>Sideways acceleration that turns the direction of travel toward the nose, m/s²; unsigned.</summary>
        public float MomentumTurn;
    }

    /// <summary>
    /// NFSU2's drift assist: rear grip that falls as the car slides, and yaw damping against rotation further into
    /// the slide; and momentum, a GTA-side addition. Scaled by the drift blend. The rear grip factor goes to the
    /// stability assist, which writes rear grip for both modes. See references/nfsu2-physics.md, Drift assist.
    /// </summary>
    sealed class DriftAssist
    {
        static readonly float[] DampingAngles = { 0f, 15f, 30f, 45f, 60f, 89f, 90f };

        readonly PerHandling<DriftAssistSettings> settings = new PerHandling<DriftAssistSettings>("DriftAssist", DriftAssistSettings.Read);
        /// <summary>Drift blend, 0 grip to 1 drift; set by the script each frame.</summary>
        public float Blend;
        public DriftAssistResult Player;

        public void Load(IniFile ini, bool first)
        {
            settings.Load(ini);
        }

        public void Update(VehicleState state, bool hasCar)
        {
            Player = default;
            if (Blend <= 0f || !hasCar || state.Vehicle.Driver != Game.Player.Character)
            {
                lastSpeed = -1f;
                return;
            }
            DriftAssistSettings s = settings.For(state.HandlingName);
            if (!s.Enabled || state.Gear < 1 || state.LocalVelocity.Y <= 0f || state.Speed < s.MinSpeed)
            {
                lastSpeed = -1f;
                return;
            }
            UpdateMomentum(state, s);

            float rearDrive = 1f - HandlingInfo.DriveBiasFront(state.Handling);
            Drivetrain drivetrain = rearDrive < 0.2f ? Drivetrain.Fwd : rearDrive > 0.8f ? Drivetrain.Rwd : Drivetrain.Awd;
            Player.Active = true;
            Player.Class = drivetrain;

            float slipDeg = Math.Abs(state.SlipAngle);
            if (s.RearGrip)
            {
                float k = drivetrain == Drivetrain.Fwd ? s.FwdK : drivetrain == Drivetrain.Rwd ? s.RwdK : s.AwdK;
                float scale = drivetrain == Drivetrain.Fwd ? s.FwdScale : drivetrain == Drivetrain.Rwd ? s.RwdScale : s.AwdScale;
                float input = k * Math.Abs(state.LocalSpin.Z) + (1f - k) * slipDeg * MathUtil.Rad;
                Player.GripInput = input;
                Player.GripFactor = Evenly(s.GripCurve, input) * scale;
            }

            // Slip and yaw rate share a sign while the nose turns further from the direction of travel.
            if (s.YawDamping && state.SlipAngle * state.YawRate > 0f)
            {
                float kDamp = drivetrain == Drivetrain.Fwd ? s.FwdDamping : drivetrain == Drivetrain.Rwd ? s.RwdDamping : s.AwdDamping;
                float rate = Blend * kDamp * s.DampingStrength * Points(DampingAngles, s.DampingCurve, Math.Min(slipDeg, 90f));
                Player.YawDampRate = rate;
                float wz = state.LocalSpin.Z;
                state.SpinDelta += new Vector3(0f, 0f, wz * ((float)Math.Exp(-rate * Game.LastFrameTime) - 1f));
            }
        }

        /// <summary>Speed after the last frame's momentum refund; negative when the previous frame gave none.</summary>
        float lastSpeed = -1f;

        /// <summary>Limit on the sideways acceleration from MomentumTurn, m/s², for the speed lost in a crash.</summary>
        const float MaxTurnAccel = 5f;
        /// <summary>Countersteering input where MomentumTurn starts to fade, and where it is off.</summary>
        const float TurnFadeInput = 0.05f, TurnOffInput = 0.3f;

        /// <summary>
        /// Gives back part of the speed lost while sliding with throttle, along the direction of travel. At high speed,
        /// gives back less and turns the direction of travel toward the nose instead, except while countersteering.
        /// </summary>
        void UpdateMomentum(VehicleState state, DriftAssistSettings s)
        {
            Vehicle v = state.Vehicle;
            float slide = Math.Abs(state.SlipAngle);
            bool sliding = s.Momentum && !state.InAir && slide >= s.MomentumMinSlide && state.ThrottleInput >= s.MomentumMinThrottle
                && state.BrakeInput < 0.1f && !state.HandbrakeInput;
            float speed = state.Speed;
            if (!sliding || lastSpeed < 0f || speed <= 0.1f)
            {
                lastSpeed = sliding ? speed : -1f;
                return;
            }
            float loss = lastSpeed - speed;
            if (loss > 0f)
            {
                float dt = Game.LastFrameTime;
                float strength = Blend * MathUtil.Ramp(slide, s.MomentumMinSlide, s.MomentumFullSlide, 0f, 1f);
                float fast = MathUtil.Ramp(speed, s.MomentumFadeStart, s.MomentumFadeEnd, 0f, 1f);
                float refund = loss * strength * (s.MomentumRefund + (s.MomentumRefundFast - s.MomentumRefund) * fast);

                // Travel to the right of the nose (slip > 0) is countered by steering right (input < 0).
                float counter = -state.SteerInput * Math.Sign(state.SlipAngle);
                float turn = loss * strength * s.MomentumTurn * fast * MathUtil.Ramp(counter, TurnFadeInput, TurnOffInput, 1f, 0f);
                turn = Math.Min(turn, MaxTurnAccel * dt);

                // Up × velocity points to the left of travel, toward the nose while slip > 0. Scaled back to the same speed,
                // so turning adds none.
                Vector3 velocity = v.Velocity;
                Vector3 turned = velocity + Vector3.Cross(v.UpVector, velocity) * (Math.Sign(state.SlipAngle) * turn / speed);
                v.Velocity = turned * ((speed + refund) / turned.Length());
                speed += refund;
                Player.Momentum = dt > 0f ? refund / dt : 0f;
                Player.MomentumTurn = dt > 0f ? turn / dt : 0f;
            }
            lastSpeed = speed;
        }

        public void Restore()
        {
            lastSpeed = -1f;
        }

        /// <summary>Linear between values at evenly spaced inputs from 0 to 1; held past the ends.</summary>
        static float Evenly(float[] values, float x)
        {
            if (x <= 0f)
            {
                return values[0];
            }
            float pos = x * (values.Length - 1);
            int i = (int)pos;
            if (i >= values.Length - 1)
            {
                return values[values.Length - 1];
            }
            return values[i] + (values[i + 1] - values[i]) * (pos - i);
        }

        /// <summary>Linear between (xs[i], ys[i]) points; held past the ends.</summary>
        static float Points(float[] xs, float[] ys, float x)
        {
            int n = Math.Min(xs.Length, ys.Length);
            if (x <= xs[0])
            {
                return ys[0];
            }
            for (int i = 1; i < n; i++)
            {
                if (x <= xs[i])
                {
                    return ys[i - 1] + (ys[i] - ys[i - 1]) * (x - xs[i - 1]) / (xs[i] - xs[i - 1]);
                }
            }
            return ys[n - 1];
        }
    }
}
