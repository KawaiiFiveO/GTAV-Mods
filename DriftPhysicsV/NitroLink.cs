using System;
using GTA;

namespace DriftPhysics
{
    /// <summary>
    /// Shares the torque multiplier and nitro level with RealisticNitro through the script AppDomain. Each frame
    /// DriftPhysics posts its presence; RealisticNitro posts its multiplier while firing and skips its own call while
    /// DriftPhysics is present. RealisticNitro posts its level each frame in a car and hides its bar while the gauge
    /// draws. Keys and types must match RealisticNitro.cs.
    /// </summary>
    static class NitroLink
    {
        const string PresenceFrame = "DriftPhysics.Frame";
        const string GaugeFrame = "DriftPhysics.GaugeFrame";
        const string NitroFrame = "RealisticNitro.Frame";
        const string NitroVehicle = "RealisticNitro.Vehicle";
        const string NitroMultiplier = "RealisticNitro.TorqueMultiplier";
        const string LevelFrame = "RealisticNitro.LevelFrame";
        const string LevelVehicle = "RealisticNitro.LevelVehicle";
        const string Level = "RealisticNitro.Level";

        /// <summary>Scripts tick in an unknown order, so a value from the previous frame still counts.</summary>
        const int MaxAgeFrames = 1;

        public static void PostPresence()
        {
            AppDomain.CurrentDomain.SetData(PresenceFrame, Game.FrameCount);
        }

        public static void ClearPresence()
        {
            AppDomain.CurrentDomain.SetData(PresenceFrame, null);
        }

        /// <summary>RealisticNitro's multiplier for the vehicle this frame, or 1.</summary>
        public static float ReadNitro(int vehicleHandle)
        {
            AppDomain domain = AppDomain.CurrentDomain;
            if (IsFiring(vehicleHandle) && domain.GetData(NitroMultiplier) is float multiplier)
            {
                return multiplier;
            }
            return 1f;
        }

        /// <summary>RealisticNitro is firing nitro in the vehicle this frame.</summary>
        public static bool IsFiring(int vehicleHandle)
        {
            AppDomain domain = AppDomain.CurrentDomain;
            return domain.GetData(NitroFrame) is int frame && Game.FrameCount - frame <= MaxAgeFrames
                && domain.GetData(NitroVehicle) is int vehicle && vehicle == vehicleHandle;
        }

        /// <summary>RealisticNitro's nitro level for the vehicle, 0 to 1; false when it posted none this frame.</summary>
        public static bool ReadLevel(int vehicleHandle, out float level)
        {
            AppDomain domain = AppDomain.CurrentDomain;
            level = 0f;
            if (domain.GetData(LevelFrame) is int frame && Game.FrameCount - frame <= MaxAgeFrames
                && domain.GetData(LevelVehicle) is int vehicle && vehicle == vehicleHandle
                && domain.GetData(Level) is float value)
            {
                level = value;
                return true;
            }
            return false;
        }

        /// <summary>Tells RealisticNitro the gauge draws the nitro level this frame.</summary>
        public static void PostGauge()
        {
            AppDomain.CurrentDomain.SetData(GaugeFrame, Game.FrameCount);
        }

        public static void ClearGauge()
        {
            AppDomain.CurrentDomain.SetData(GaugeFrame, null);
        }
    }
}
