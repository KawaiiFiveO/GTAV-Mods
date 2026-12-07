using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>
    /// The jump that recharges nitro and shows the drift effects' wings: in the air for AirMinTime s or more, at AirSpeed m/s
    /// or more, until landing. For the land vehicle the player drives.
    /// </summary>
    sealed class AirDetector
    {
        // AirMinTime and AirSpeed in [Nitro].
        float minTime = 0.3f, minSpeed = 10f;
        int vehicle;
        float time;

        /// <summary>The player's vehicle is in a jump this frame.</summary>
        public bool Active { get; private set; }
        /// <summary>A replay car the detector watches in place of the player's vehicle; null for the player's.</summary>
        public Vehicle For;

        public void Load(IniFile ini)
        {
            minTime = ini.GetValue("Nitro", "AirMinTime", 0.3f);
            minSpeed = ini.GetValue("Nitro", "AirSpeed", 10f);
        }

        /// <summary>
        /// Call every frame; needed is false when nothing uses the result. state is this frame's measurement of the
        /// player's car, when it has one.
        /// </summary>
        public void Update(VehicleState state, bool hasCar, bool needed)
        {
            Active = false;
            Ped player = Game.Player.Character;
            Vehicle v = For ?? player.CurrentVehicle;
            if (!needed || v == null || !v.Exists() || (For == null && v.Driver != player) || !Nitro.IsLand(v))
            {
                time = 0f;
                return;
            }
            bool measured = hasCar && state.Vehicle == v;
            if (v.Handle != vehicle || !(measured ? state.InAir : v.IsInAir))
            {
                vehicle = v.Handle;
                time = 0f;
                return;
            }
            time += Game.LastFrameTime;
            Vector3 local = measured ? state.LocalVelocity : Function.Call<Vector3>(Hash.GET_ENTITY_SPEED_VECTOR, v, true);
            Active = time >= minTime && local.Length() >= minSpeed;
        }
    }
}
