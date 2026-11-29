using System;
using GTA;

namespace DriftPhysics
{
    /// <summary>
    /// Shares the torque multiplier with RealisticNitro through the script AppDomain. Each frame DriftPhysics
    /// posts its presence; RealisticNitro posts its multiplier and skips its own call while DriftPhysics is present.
    /// Keys and types must match RealisticNitro.cs.
    /// </summary>
    static class NitroLink
    {
        const string PresenceFrame = "DriftPhysics.Frame";
        const string NitroFrame = "RealisticNitro.Frame";
        const string NitroVehicle = "RealisticNitro.Vehicle";
        const string NitroMultiplier = "RealisticNitro.TorqueMultiplier";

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
            if (domain.GetData(NitroFrame) is int frame && Game.FrameCount - frame <= MaxAgeFrames
                && domain.GetData(NitroVehicle) is int vehicle && vehicle == vehicleHandle
                && domain.GetData(NitroMultiplier) is float multiplier)
            {
                return multiplier;
            }
            return 1f;
        }
    }
}
