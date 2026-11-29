using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>Yaw assist settings, from [YawAssist] with per-handling overrides in [Handling.NAME].</summary>
    sealed class YawAssistSettings
    {
        public bool Enabled = true;
        /// <summary>Scales on NFSU2's rotation damping and alignment torques.</summary>
        public float DampingStrength = 1f, AlignStrength = 1f;
        /// <summary>Damping coefficient c: 0 up to DampingStartRate, DampingMax from DampingFullRate; deg/s of rotation.</summary>
        public float DampingStartRate = 23f, DampingFullRate = 115f, DampingMax = 20f;
        /// <summary>Alignment torque = AlignGain × mass × (1 − cos angle), angle between travel and the front wheels.</summary>
        public float AlignGain = 50f;
        /// <summary>Largest angle the alignment uses, degrees; keeps it from growing with the slide in hard cornering.</summary>
        public float AlignMaxAngle = 20f;
        /// <summary>AlignMaxAngle in drift mode: larger, so steering into a slide starts a drift.</summary>
        public float DriftAlignMaxAngle = 90f;
        /// <summary>Speed window, m/s.</summary>
        public float MinSpeed = 1f, MaxSpeed = 30f;
        public bool InAir = true, Reverse = true, RollPitch = true;
        /// <summary>Roll and pitch damping: none below RollPitchMinSpeed, full from RollPitchFullSpeed, m/s; scaled by RollPitchStrength.</summary>
        public float RollPitchMinSpeed = 8.3f, RollPitchFullSpeed = 16.7f, RollPitchStrength = 1f;

        public static YawAssistSettings Read(ScriptSettings ini, string section, string prefix, YawAssistSettings fallback)
        {
            YawAssistSettings d = fallback ?? new YawAssistSettings();
            return new YawAssistSettings
            {
                Enabled = ini.GetValue(section, prefix + "Enabled", d.Enabled),
                DampingStrength = ini.GetValue(section, prefix + "DampingStrength", d.DampingStrength),
                AlignStrength = ini.GetValue(section, prefix + "AlignStrength", d.AlignStrength),
                DampingStartRate = ini.GetValue(section, prefix + "DampingStartRate", d.DampingStartRate),
                DampingFullRate = ini.GetValue(section, prefix + "DampingFullRate", d.DampingFullRate),
                DampingMax = ini.GetValue(section, prefix + "DampingMax", d.DampingMax),
                AlignGain = ini.GetValue(section, prefix + "AlignGain", d.AlignGain),
                AlignMaxAngle = ini.GetValue(section, prefix + "AlignMaxAngle", d.AlignMaxAngle),
                DriftAlignMaxAngle = ini.GetValue(section, prefix + "DriftAlignMaxAngle", d.DriftAlignMaxAngle),
                MinSpeed = ini.GetValue(section, prefix + "MinSpeed", d.MinSpeed),
                MaxSpeed = ini.GetValue(section, prefix + "MaxSpeed", d.MaxSpeed),
                InAir = ini.GetValue(section, prefix + "InAir", d.InAir),
                Reverse = ini.GetValue(section, prefix + "Reverse", d.Reverse),
                RollPitch = ini.GetValue(section, prefix + "RollPitch", d.RollPitch),
                RollPitchMinSpeed = ini.GetValue(section, prefix + "RollPitchMinSpeed", d.RollPitchMinSpeed),
                RollPitchFullSpeed = ini.GetValue(section, prefix + "RollPitchFullSpeed", d.RollPitchFullSpeed),
                RollPitchStrength = ini.GetValue(section, prefix + "RollPitchStrength", d.RollPitchStrength),
            };
        }
    }

    /// <summary>The yaw assist's work on the player's car this frame.</summary>
    struct YawAssistResult
    {
        /// <summary>0 off, 1 damping and alignment, 2 damping only (reverse).</summary>
        public int State;
        /// <summary>Damping coefficient c, after DampingStrength.</summary>
        public float C;
        /// <summary>Yaw damping rate, 1/s: c ÷ (yaw inertia ÷ mass).</summary>
        public float YawDampRate;
        /// <summary>Angular acceleration from the alignment torque, deg/s²; positive turning left.</summary>
        public float AlignAccel;
        /// <summary>Damping coefficient on roll and pitch, after the speed ramp and RollPitchStrength.</summary>
        public float RollPitchC;
    }

    /// <summary>
    /// NFSU2's yaw assist: rotation damping and alignment toward the front wheels, between 4 and 108 km/h.
    /// Roll and pitch damping instead rise with speed, with no upper limit.
    /// Torques become angular velocity changes through the inertia of a solid box the model's size, as NFSU2 builds
    /// it from the car's length, width, and height. See references/nfsu2-physics.md, Yaw assist and Rotation inertia.
    /// </summary>
    sealed class YawAssist
    {
        readonly PerHandling<YawAssistSettings> settings = new PerHandling<YawAssistSettings>("YawAssist", YawAssistSettings.Read);
        readonly Dictionary<int, Vector3> modelSizes = new Dictionary<int, Vector3>();

        /// <summary>In-game toggle.</summary>
        public bool On = true;
        public YawAssistResult Player;

        public void Load(ScriptSettings ini)
        {
            settings.Load(ini);
        }

        public void Update(VehicleState state, bool hasCar)
        {
            Player = default;
            if (!On || !hasCar || state.Vehicle.Driver != Game.Player.Character)
            {
                return;
            }
            YawAssistSettings s = settings.For(state.HandlingName);
            float dt = Game.LastFrameTime;
            if (!s.Enabled || dt <= 0f || (state.InAir && !s.InAir))
            {
                return;
            }

            Vehicle v = state.Vehicle;
            // Inertia ÷ mass of a solid box the model's size, as NFSU2's; X right (pitch), Y forward (roll), Z up (yaw).
            Vector3 size = ModelSize(v);
            float ix = Math.Max(0.1f, (size.Y * size.Y + size.Z * size.Z) / 12f);
            float iy = Math.Max(0.1f, (size.X * size.X + size.Z * size.Z) / 12f);
            float iz = Math.Max(0.1f, (size.X * size.X + size.Y * size.Y) / 12f);

            float wx = state.LocalSpin.X, wy = state.LocalSpin.Y, wz = state.LocalSpin.Z;
            float rate = s.RollPitch ? (float)Math.Sqrt(wx * wx + wy * wy + wz * wz) : Math.Abs(wz);
            float c = MathUtil.Ramp(rate / MathUtil.Rad, s.DampingStartRate, s.DampingFullRate, 0f, s.DampingMax) * s.DampingStrength;
            float dx = 0f, dy = 0f, dz = 0f;

            // Yaw, as NFSU2: in the speed window, in a forward gear moving forward with the wheels steered, or in reverse.
            // NFSU2's gear check is read as a forward gear; GTA's gear 0 is reverse.
            bool window = state.Speed >= s.MinSpeed && state.Speed <= s.MaxSpeed;
            bool full = window && state.Gear >= 1 && state.LocalVelocity.Y >= 0.1f && Math.Abs(state.SteeringAngle) > 0.01f;
            bool dampOnly = window && state.Gear == 0 && s.Reverse;
            if (full || dampOnly)
            {
                // Torque −c × mass × ω, applied exactly over the frame.
                dz = wz * ((float)Math.Exp(-c / iz * dt) - 1f);
                float align = 0f;
                if (full)
                {
                    // Torque toward the side the front wheels point to, from the direction of travel:
                    // AlignGain × mass × (1 − cos of the angle between travel and the wheels). Travel lies -SlipAngle
                    // from the nose and the wheels SteeringAngle, both positive left; wheels on the travel line give none.
                    float angle = state.SteeringAngle + state.SlipAngle;
                    if (angle > 180f) angle -= 360f;
                    if (angle < -180f) angle += 360f;
                    float maxAngle = s.AlignMaxAngle + (s.DriftAlignMaxAngle - s.AlignMaxAngle) * state.DriftBlend;
                    float theta = MathUtil.Clamp(angle, -maxAngle, maxAngle) * MathUtil.Rad;
                    align = Math.Sign(theta) * s.AlignGain * s.AlignStrength * (1f - (float)Math.Cos(theta)) / iz * state.AirYawScale;
                    dz += align * dt;
                }
                Player.State = full ? 1 : 2;
                Player.C = c;
                Player.YawDampRate = c / iz;
                Player.AlignAccel = align / MathUtil.Rad;
            }

            // Roll and pitch: by speed only, so slow tips and flips happen as in the game, and fast jumps stay level.
            if (s.RollPitch)
            {
                float cr = c * s.RollPitchStrength * MathUtil.Ramp(state.Speed, s.RollPitchMinSpeed, s.RollPitchFullSpeed, 0f, 1f);
                if (cr > 0f)
                {
                    // Lifted wheels settle back as in the game: no roll damping while one side's wheels are both off the
                    // ground, and no pitch damping while both front or both rear wheels are.
                    bool onGround = !state.InAir;
                    bool sideUp = onGround && (Lifted(state, VehicleState.LF, VehicleState.LR) || Lifted(state, VehicleState.RF, VehicleState.RR));
                    bool endUp = onGround && (Lifted(state, VehicleState.LF, VehicleState.RF) || Lifted(state, VehicleState.LR, VehicleState.RR));
                    dx = endUp ? 0f : wx * ((float)Math.Exp(-cr / ix * dt) - 1f);
                    dy = sideUp ? 0f : wy * ((float)Math.Exp(-cr / iy * dt) - 1f);
                    Player.RollPitchC = cr;
                }
            }

            state.SpinDelta += new Vector3(dx, dy, dz);
        }

        static bool Lifted(VehicleState s, int a, int b)
        {
            return s.Wheels[a].Exists && s.Wheels[b].Exists && !s.Wheels[a].Contact && !s.Wheels[b].Contact;
        }

        Vector3 ModelSize(Vehicle v)
        {
            int hash = v.Model.Hash;
            if (!modelSizes.TryGetValue(hash, out Vector3 size))
            {
                var (min, max) = v.Model.Dimensions;
                size = max - min;
                modelSizes[hash] = size;
            }
            return size;
        }
    }
}
