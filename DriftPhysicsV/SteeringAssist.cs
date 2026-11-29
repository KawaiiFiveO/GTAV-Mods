using System;
using GTA;

namespace DriftPhysics
{
    /// <summary>Steering assist settings, from [SteeringAssist] with per-handling overrides in [Handling.NAME].</summary>
    sealed class SteeringAssistSettings
    {
        public bool Enabled = true;
        public bool Countersteer = true;
        /// <summary>Countersteer latch: on above LatchAngle degrees of slide at LatchSpeed m/s or more, off below UnlatchAngle.</summary>
        public float LatchAngle = 15f, LatchSpeed = 13.4f, UnlatchAngle = 5f;
        /// <summary>Countersteer lock = slide angle × factor, factor from FactorMin at no steering input to FactorMax at full.</summary>
        public float FactorMin = 0.5f, FactorMax = 0.95f;
        /// <summary>Largest countersteer lock, degrees.</summary>
        public float MaxLock = 70f;
        /// <summary>How fast the lock opens and closes, degrees per second.</summary>
        public float LockRate = 180f;

        /// <summary>Grip mode: steering lock eases back while the front tires slip past SlipLimitFactor × peak-grip angle.</summary>
        public bool SlipLimit = true;
        public float SlipLimitFactor = 1.1f;
        /// <summary>Lock taken back per second per degree of front slip over the limit, and lock given back per second, degrees.</summary>
        public float SlipLimitGain = 4f, SlipLimitRecover = 30f;
        /// <summary>Below this speed, m/s, the slip limit is off.</summary>
        public float SlipLimitMinSpeed = 5f;

        /// <summary>Gamepad steering input through NFSU2's analog curve, soft around center.</summary>
        public bool InputCurve = false;

        /// <summary>Keyboard: how fast the front wheels turn away from center, degrees per second, in grip and drift mode; slower with speed.</summary>
        public bool SteerSpeedLimit = true;
        public float SteerSpeed = 180f, DriftSteerSpeed = 110f;

        public static SteeringAssistSettings Read(ScriptSettings ini, string section, string prefix, SteeringAssistSettings fallback)
        {
            SteeringAssistSettings d = fallback ?? new SteeringAssistSettings();
            return new SteeringAssistSettings
            {
                Enabled = ini.GetValue(section, prefix + "Enabled", d.Enabled),
                Countersteer = ini.GetValue(section, prefix + "Countersteer", d.Countersteer),
                LatchAngle = ini.GetValue(section, prefix + "LatchAngle", d.LatchAngle),
                LatchSpeed = ini.GetValue(section, prefix + "LatchSpeed", d.LatchSpeed),
                UnlatchAngle = ini.GetValue(section, prefix + "UnlatchAngle", d.UnlatchAngle),
                FactorMin = ini.GetValue(section, prefix + "FactorMin", d.FactorMin),
                FactorMax = ini.GetValue(section, prefix + "FactorMax", d.FactorMax),
                MaxLock = ini.GetValue(section, prefix + "MaxLock", d.MaxLock),
                LockRate = ini.GetValue(section, prefix + "LockRate", d.LockRate),
                SlipLimit = ini.GetValue(section, prefix + "SlipLimit", d.SlipLimit),
                SlipLimitFactor = ini.GetValue(section, prefix + "SlipLimitFactor", d.SlipLimitFactor),
                SlipLimitGain = ini.GetValue(section, prefix + "SlipLimitGain", d.SlipLimitGain),
                SlipLimitRecover = ini.GetValue(section, prefix + "SlipLimitRecover", d.SlipLimitRecover),
                SlipLimitMinSpeed = ini.GetValue(section, prefix + "SlipLimitMinSpeed", d.SlipLimitMinSpeed),
                InputCurve = ini.GetValue(section, prefix + "InputCurve", d.InputCurve),
                SteerSpeedLimit = ini.GetValue(section, prefix + "SteerSpeedLimit", d.SteerSpeedLimit),
                SteerSpeed = ini.GetValue(section, prefix + "SteerSpeed", d.SteerSpeed),
                DriftSteerSpeed = ini.GetValue(section, prefix + "DriftSteerSpeed", d.DriftSteerSpeed),
            };
        }
    }

    /// <summary>The steering assist's state for the player's car this frame.</summary>
    struct SteeringAssistResult
    {
        public bool Latched, Countersteering;
        /// <summary>Handling's own steering lock, and the lock written this frame, degrees.</summary>
        public float BaseLock, Lock;
        /// <summary>Wheel angle aimed for, degrees; 0 while the assist leaves steering to the game.</summary>
        public float Target;
        /// <summary>Learned ratio of lock × input to wheel angle.</summary>
        public float Correction;
        /// <summary>Front tires' slip angle, and the lock the grip-mode slip limit allows, degrees.</summary>
        public float FrontSlip, SlipCap;
    }

    /// <summary>
    /// NFSU2's steering, adapted to GTA's tires. The front wheels aim at shaped input × the car's own lock; in grip
    /// mode, the lock eases back while the front tires slip past their peak-grip angle, where NFSU2 lowers lock with
    /// speed instead. While the car slides and the player steers into the
    /// slide, they aim at slide angle × factor at most, so they stay inside the direction of travel. The target grows no
    /// faster than the steering speed with keyboard input. The steering lock is set from the target and the steering input, and trimmed by
    /// a correction learned from the measured wheel angle, which covers the game's own steering reduction.
    /// Writes fSteeringLock of the player's handling, shared by every car with that handling.
    /// See references/nfsu2-physics.md, Steering.
    /// </summary>
    sealed class SteeringAssist
    {
        static readonly float[] CurveInput = { 0f, 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.7f, 0.8f, 0.9f, 1f };
        static readonly float[] CurveOutput = { 0f, 0.057f, 0.111f, 0.161f, 0.22f, 0.288f, 0.388f, 0.483f, 0.615f, 0.8f, 1f };
        /// <summary>NFSU2's speed curve for steering speed: 1.0 at 0, 0.32 at 160 m/s.</summary>
        static readonly float[] SpeedCurveSpeeds = { 0f, 160f };
        static readonly float[] SpeedCurveValues = { 1f, 0.32f };

        readonly PerHandling<SteeringAssistSettings> settings =
            new PerHandling<SteeringAssistSettings>("SteeringAssist", SteeringAssistSettings.Read);
        readonly HandlingOverride steeringLock = new HandlingOverride(0x80, 0x84);

        /// <summary>How fast the correction follows the measured wheel angle, per second.</summary>
        const float CorrectionRate = 6f;

        IntPtr lastHandling;
        float lockDeg, slipCap, lastTarget;
        /// <summary>Learned ratio of lock × input to wheel angle, for normal steering and for countersteering.</summary>
        float correction = 1f, counterCorrection = 1f;
        /// <summary>What the previous frame aimed for: 0 nothing, 1 normal steering, 2 countersteer.</summary>
        int lastMode;
        bool latched;
        /// <summary>Countersteer latch angle with grip settings, from edge of grip; 0 for none. Set by the script each frame.</summary>
        public float EdgeLatchAngle;

        /// <summary>In-game toggle.</summary>
        public bool On = true;
        public SteeringAssistResult Player;

        public void Load(ScriptSettings ini)
        {
            settings.Load(ini);
        }

        public void Update(VehicleState state, bool hasCar)
        {
            Player = default;
            if (!hasCar || state.Vehicle.Driver != Game.Player.Character)
            {
                Restore();
                return;
            }
            SteeringAssistSettings s = settings.For(state.HandlingName);
            if (!On || !s.Enabled)
            {
                Restore();
                return;
            }

            if (state.Handling.MemoryAddress != lastHandling)
            {
                Restore();
                lastHandling = state.Handling.MemoryAddress;
            }
            steeringLock.Track(state.Handling.MemoryAddress);
            float baseDeg = steeringLock.Base / MathUtil.Rad;
            if (lockDeg <= 0f)
            {
                lockDeg = baseDeg;
                slipCap = baseDeg;
            }
            float dt = Game.LastFrameTime;
            float speedCurve = Points(SpeedCurveSpeeds, SpeedCurveValues, state.Speed);
            float peakDeg = state.Handling.TractionCurveLateral / MathUtil.Rad;

            float slide = Math.Abs(state.SlipAngle);
            float latchAngle = !state.DriftMode && EdgeLatchAngle > 0f ? Math.Min(s.LatchAngle, EdgeLatchAngle) : s.LatchAngle;
            if (slide > latchAngle && state.Speed >= s.LatchSpeed)
            {
                latched = true;
            }
            else if (slide < s.UnlatchAngle)
            {
                latched = false;
            }

            // Travel to the right of the nose (slip > 0) is countered by steering right (input < 0).
            float input = Math.Abs(state.SteerInput);
            bool countersteering = s.Countersteer && latched && state.LocalVelocity.Y > 0f
                && state.SteerInput * state.SlipAngle < 0f && input > 0.05f;

            float limit = baseDeg;

            // Grip mode: ease the lock back while the front tires slip past their peak-grip angle.
            float frontSlip = FrontSlip(state);
            if (!state.DriftMode && s.SlipLimit && !countersteering && state.Speed >= s.SlipLimitMinSpeed)
            {
                float allowed = s.SlipLimitFactor * peakDeg;
                if (frontSlip > allowed && input > 0.2f)
                {
                    slipCap -= s.SlipLimitGain * (frontSlip - allowed) * dt;
                }
                else
                {
                    slipCap += s.SlipLimitRecover * dt;
                }
                slipCap = MathUtil.Clamp(slipCap, 0.5f * peakDeg, baseDeg);
            }
            else
            {
                slipCap = Math.Min(baseDeg, slipCap + s.SlipLimitRecover * dt);
            }
            limit = Math.Min(limit, slipCap);

            // Wheel angle to aim for.
            bool gamepad = Game.LastInputMethod == InputMethod.GamePad;
            float shaped = s.InputCurve && gamepad ? Points(CurveInput, CurveOutput, input) : input;
            float wheelTarget = countersteering
                ? Math.Min(s.MaxLock, slide * MathUtil.Ramp(input, 0f, 1f, s.FactorMin, s.FactorMax))
                : shaped * limit;

            // Steering speed, keyboard only as NFSU2: the target grows away from center no faster than the steering
            // speed. Analog input has none, so countersteering keeps up with the stick.
            float signedTarget = Math.Sign(state.SteerInput) * wheelTarget;
            bool rateLimited = false;
            if (s.SteerSpeedLimit && !gamepad)
            {
                if (Math.Sign(signedTarget) != Math.Sign(lastTarget))
                {
                    lastTarget = 0f;
                }
                float maxStep = (state.DriftMode ? s.DriftSteerSpeed : s.SteerSpeed) * speedCurve * dt;
                if (Math.Abs(signedTarget) > Math.Abs(lastTarget) + maxStep)
                {
                    signedTarget = lastTarget + Math.Sign(signedTarget) * maxStep;
                    rateLimited = true;
                }
            }
            lastTarget = signedTarget;
            wheelTarget = Math.Abs(signedTarget);

            // The assist leaves steering to the game when nothing changes it.
            int mode = countersteering ? 2
                : limit < baseDeg - 0.01f || Math.Abs(shaped - input) > 0.001f || rateLimited ? 1 : 0;
            float target = baseDeg;
            if (mode != 0 && input > 0.05f)
            {
                ref float corr = ref (mode == 2 ? ref counterCorrection : ref correction);
                if (lastMode == mode && input > 0.2f && !rateLimited)
                {
                    float wheel = Math.Abs(state.SteeringAngle);
                    float error = (wheelTarget - wheel) / Math.Max(wheelTarget, 1f);
                    corr = MathUtil.Clamp(corr + error * CorrectionRate * dt, 0.5f, 3f);
                }
                target = MathUtil.Clamp(wheelTarget / input * corr, 1f, s.MaxLock);
                Player.Target = wheelTarget;
                Player.Correction = corr;
            }
            else if (mode != 0)
            {
                target = limit;
            }
            if (mode != 2)
            {
                counterCorrection = 1f;
            }
            lastMode = mode;

            float step = s.LockRate * dt;
            lockDeg += MathUtil.Clamp(target - lockDeg, -step, step);
            if (mode == 0 && Math.Abs(lockDeg - baseDeg) < 0.01f)
            {
                lockDeg = baseDeg;
                steeringLock.Reset();
            }
            else
            {
                steeringLock.Set(lockDeg * MathUtil.Rad);
            }

            Player.Latched = latched;
            Player.Countersteering = countersteering;
            Player.BaseLock = baseDeg;
            Player.Lock = lockDeg;
            Player.FrontSlip = frontSlip;
            Player.SlipCap = slipCap;
        }

        /// <summary>Mean slip angle of the front wheels on the ground, degrees.</summary>
        static float FrontSlip(VehicleState state)
        {
            float sum = 0f;
            int n = 0;
            foreach (int i in new[] { VehicleState.LF, VehicleState.RF })
            {
                WheelState w = state.Wheels[i];
                if (w.Exists && w.Contact)
                {
                    sum += Math.Abs(w.SlipAngle);
                    n++;
                }
            }
            return n == 0 ? 0f : sum / n;
        }

        /// <summary>Linear between (xs[i], ys[i]) points; held past the ends.</summary>
        static float Points(float[] xs, float[] ys, float x)
        {
            int n = Math.Min(xs.Length, ys.Length);
            if (n == 0)
            {
                return 1f;
            }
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

        /// <summary>Puts back the handling's own steering lock.</summary>
        public void Restore()
        {
            steeringLock.Restore();
            lastHandling = IntPtr.Zero;
            latched = false;
            lockDeg = 0f;
            slipCap = 0f;
            lastTarget = 0f;
            correction = 1f;
            counterCorrection = 1f;
            lastMode = 0;
        }
    }
}
