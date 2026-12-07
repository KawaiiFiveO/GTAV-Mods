using System;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>
    /// The drift that recharges nitro and shows the drift effects: all wheels down, moving forward, at Angle degrees of
    /// slide and Speed m/s or more. For the land vehicle the player drives.
    /// </summary>
    sealed class DriftDetector
    {
        // DriftAngle and DriftSpeed in [Nitro].
        float angle = 15f, speed = 8f;

        /// <summary>The player's vehicle is drifting this frame.</summary>
        public bool Active { get; private set; }
        /// <summary>A replay car the detector watches in place of the player's vehicle; null for the player's.</summary>
        public Vehicle For;

        public void Load(IniFile ini)
        {
            angle = ini.GetValue("Nitro", "DriftAngle", 15f);
            speed = ini.GetValue("Nitro", "DriftSpeed", 8f);
        }

        /// <summary>
        /// Call every frame; needed is false when nothing uses the result. state is this frame's measurement of the
        /// player's car, when it has one.
        /// </summary>
        public void Update(VehicleState state, bool hasCar, bool needed)
        {
            Active = needed && IsDrifting(state, hasCar);
        }

        bool IsDrifting(VehicleState state, bool hasCar)
        {
            Ped player = Game.Player.Character;
            Vehicle v = For ?? player.CurrentVehicle;
            if (v == null || !v.Exists() || (For == null && v.Driver != player) || !Nitro.IsLand(v))
            {
                return false;
            }
            bool measured = hasCar && state.Vehicle == v;
            Vector3 local = measured ? state.LocalVelocity : Function.Call<Vector3>(Hash.GET_ENTITY_SPEED_VECTOR, v, true);
            if (local.Y <= 0f || local.Length() < speed || (measured ? state.InAir : v.IsInAir) || !v.IsOnAllWheels)
            {
                return false;
            }
            float slip = measured ? state.SlipAngle : (float)(Math.Atan2(local.X, local.Y) * 180.0 / Math.PI);
            return Math.Abs(slip) >= angle;
        }
    }
}
