using System;
using GTA;

namespace DriftPhysics
{
    /// <summary>Drift set and downforce settings, from [DriftSet] with per-handling overrides in [Handling.NAME].</summary>
    sealed class DriftSetSettings
    {
        public bool Enabled = true;
        /// <summary>Drive moved to the other axle in drift mode: RWD to the front, FWD to the rear.</summary>
        public float DriveBiasShift = 0.15f;
        /// <summary>Tire grip of FWD cars in drift mode.</summary>
        public float FwdGripScale = 0.9f;
        /// <summary>Downforce while sideways: grip mode cos² of slip angle, at least GripMin; drift mode cos⁴.</summary>
        public bool Downforce = true;
        public float GripMin = 0.4f;

        public static DriftSetSettings Read(IniFile ini, string section, string prefix, DriftSetSettings fallback)
        {
            DriftSetSettings d = fallback ?? new DriftSetSettings();
            return new DriftSetSettings
            {
                Enabled = ini.GetValue(section, prefix + "Enabled", d.Enabled),
                DriveBiasShift = ini.GetValue(section, prefix + "DriveBiasShift", d.DriveBiasShift),
                FwdGripScale = Math.Max(0.1f, ini.GetValue(section, prefix + "FwdGripScale", d.FwdGripScale)),
                Downforce = ini.GetValue(section, prefix + "Downforce", d.Downforce),
                GripMin = ini.GetValue(section, prefix + "GripMin", d.GripMin),
            };
        }
    }

    /// <summary>The drift set's and downforce's state for the player's car this frame.</summary>
    struct DriftSetResult
    {
        public bool Active;
        /// <summary>fDriveBiasFront written, and the factor on fDownforceModifier.</summary>
        public float DriveBiasFront, DownforceFactor;
    }

    /// <summary>
    /// NFSU2's drift set, in drift mode: RWD cars send DriveBiasShift of their drive to the front, FWD cars to the
    /// rear and lose tire grip. The drive bias fields change in the player's handling, and the newly driven wheels are
    /// set as driving wheels on the player's car. Also scales downforce with slip angle, in both modes.
    /// </summary>
    sealed class DriftSet
    {
        readonly PerHandling<DriftSetSettings> settings = new PerHandling<DriftSetSettings>("DriftSet", DriftSetSettings.Read);
        readonly HandlingOverride biasFront = new HandlingOverride(0x48);
        readonly HandlingOverride biasRear = new HandlingOverride(0x4C);
        readonly HandlingOverride gripMax = new HandlingOverride(0x88, 0x8C);
        readonly HandlingOverride gripMin = new HandlingOverride(0x90);
        readonly HandlingOverride gripRange = new HandlingOverride(0x94);
        readonly HandlingOverride downforce = new HandlingOverride(0x14);

        Vehicle flagged;
        readonly bool[] originalDriving = new bool[4];
        readonly bool[] flaggedWheels = new bool[4];

        public DriftSetResult Player;

        public void Load(IniFile ini)
        {
            settings.Load(ini);
        }

        public void Update(VehicleState state, bool hasCar, float driftBlend)
        {
            Player = default;
            if (!hasCar || !state.PlayerDrives)
            {
                Restore();
                return;
            }
            DriftSetSettings s = settings.For(state.HandlingName);
            IntPtr address = state.HandlingAddress;

            // Downforce from slip angle: f = max(0, cos slip); drift mode f⁴, grip mode f², at least GripMin.
            downforce.Track(address);
            if (s.Downforce && downforce.Base != 0f)
            {
                float f = Math.Max(0f, (float)Math.Cos(state.SlipAngle * MathUtil.Rad));
                float grip = Math.Max(s.GripMin, f * f), drift = f * f * f * f;
                float factor = grip + (drift - grip) * driftBlend;
                downforce.Set(downforce.Base * factor);
                Player.DownforceFactor = factor;
            }
            else
            {
                downforce.Reset();
                Player.DownforceFactor = 1f;
            }

            if (driftBlend < 0.5f || !s.Enabled)
            {
                RestoreSet();
                return;
            }

            biasFront.Track(address);
            biasRear.Track(address);
            gripMax.Track(address);
            gripMin.Track(address);
            gripRange.Track(address);

            // Stored as front 2v and rear 2(1 − v), except front 0 and rear 1 for RWD, and front 1 and rear 0 for FWD.
            float front = biasFront.Base, rear = biasRear.Base;
            float v = front == 0f ? 0f : rear == 0f ? 1f : front / 2f;
            float rearDrive = 1f - v;
            float newV = v;
            bool fwd = rearDrive < 0.2f, rwd = rearDrive > 0.8f;
            if (rwd)
            {
                newV = Math.Min(1f, v + s.DriveBiasShift);
            }
            else if (fwd)
            {
                newV = Math.Max(0f, v - s.DriveBiasShift);
            }
            if (newV != v)
            {
                biasFront.Set(2f * newV);
                biasRear.Set(2f * (1f - newV));
                // Null in tests.
                if (state.Vehicle != null)
                {
                    SetDrivingWheels(state.Vehicle, newV);
                }
            }
            if (fwd && s.FwdGripScale != 1f)
            {
                gripMax.Set(gripMax.Base * s.FwdGripScale);
                gripMin.Set(gripMin.Base * s.FwdGripScale);
                gripRange.Set(gripRange.Base / s.FwdGripScale);
            }
            Player.Active = true;
            Player.DriveBiasFront = newV;
        }

        /// <summary>Marks both axles as driven while drive goes to both; the game sets these flags when the car spawns.</summary>
        void SetDrivingWheels(Vehicle v, float driveBiasFront)
        {
            if (flagged != v)
            {
                RestoreWheels();
                flagged = v;
                VehicleWheel[] wheels = v.Wheels.GetAllWheels();
                for (int i = 0; i < 4 && i < wheels.Length; i++)
                {
                    originalDriving[i] = wheels[i].IsDrivingWheel;
                    flaggedWheels[i] = false;
                }
            }
            VehicleWheel[] all = v.Wheels.GetAllWheels();
            for (int i = 0; i < 4 && i < all.Length; i++)
            {
                bool front = all[i].BoneId == VehicleWheelBoneId.WheelLeftFront || all[i].BoneId == VehicleWheelBoneId.WheelRightFront;
                bool driven = front ? driveBiasFront > 0f : driveBiasFront < 1f;
                if (driven && !all[i].IsDrivingWheel)
                {
                    all[i].IsDrivingWheel = true;
                    flaggedWheels[i] = true;
                }
            }
        }

        void RestoreWheels()
        {
            if (flagged != null && flagged.Exists())
            {
                VehicleWheel[] wheels = flagged.Wheels.GetAllWheels();
                for (int i = 0; i < 4 && i < wheels.Length; i++)
                {
                    if (flaggedWheels[i])
                    {
                        wheels[i].IsDrivingWheel = originalDriving[i];
                    }
                }
            }
            flagged = null;
            Array.Clear(flaggedWheels, 0, flaggedWheels.Length);
        }

        void RestoreSet()
        {
            biasFront.Restore();
            biasRear.Restore();
            gripMax.Restore();
            gripMin.Restore();
            gripRange.Restore();
            RestoreWheels();
        }

        public void Restore()
        {
            downforce.Restore();
            RestoreSet();
        }
    }
}
