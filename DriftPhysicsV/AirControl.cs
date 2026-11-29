using GTA;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>Air control limit settings, from [AirControl] with per-handling overrides in [Handling.NAME].</summary>
    sealed class AirControlSettings
    {
        public bool Enabled = true;
        /// <summary>Fraction of the player's mid-air rotation kept, per axis: pitch, roll, and yaw.</summary>
        public float Pitch = 0.25f, Roll = 0.25f, Yaw = 0.25f;

        public static AirControlSettings Read(ScriptSettings ini, string section, string prefix, AirControlSettings fallback)
        {
            AirControlSettings d = fallback ?? new AirControlSettings();
            return new AirControlSettings
            {
                Enabled = ini.GetValue(section, prefix + "Enabled", d.Enabled),
                Pitch = ini.GetValue(section, prefix + "Pitch", d.Pitch),
                Roll = ini.GetValue(section, prefix + "Roll", d.Roll),
                Yaw = ini.GetValue(section, prefix + "Yaw", d.Yaw),
            };
        }
    }

    /// <summary>The air control limit's work on the player's car this frame.</summary>
    struct AirControlResult
    {
        public bool Active;
        /// <summary>Rotation change removed this frame, deg/s, in the car's frame: X pitch, Y roll, Z yaw.</summary>
        public Vector3 Removed;
    }

    /// <summary>
    /// Limits mid-air rotation from the player's input. In the air, with no collision, the car's angular velocity
    /// changes only by air control; each frame keeps a fraction of the change since the previous frame, so rotation
    /// from the takeoff carries on. The yaw assist's alignment toward the front wheels is scaled by the Yaw fraction.
    /// </summary>
    sealed class AirControl
    {
        readonly PerHandling<AirControlSettings> settings = new PerHandling<AirControlSettings>("AirControl", AirControlSettings.Read);
        bool tracking;
        int lastHandle;

        /// <summary>In-game toggle.</summary>
        public bool On = true;
        public AirControlResult Player;

        public void Load(ScriptSettings ini)
        {
            settings.Load(ini);
        }

        /// <summary>Call before the other rotation modules; state.AppliedWorldSpin is the previous frame's.</summary>
        public void Update(VehicleState state, bool hasCar)
        {
            Player = default;
            bool wasTracking = tracking && hasCar && state.Vehicle.Handle == lastHandle;
            tracking = false;
            if (!On || !hasCar || state.Vehicle.Driver != Game.Player.Character || !state.InAir)
            {
                return;
            }
            AirControlSettings s = settings.For(state.HandlingName);
            Vehicle v = state.Vehicle;
            if (!s.Enabled || v.HasCollided)
            {
                return;
            }
            tracking = true;
            lastHandle = v.Handle;
            state.AirYawScale = s.Yaw;
            if (!wasTracking)
            {
                // First frame in the air: the takeoff's rotation is the baseline.
                return;
            }

            Vector3 change = state.WorldSpin - state.AppliedWorldSpin;
            float x = Vector3.Dot(change, v.RightVector), y = Vector3.Dot(change, v.ForwardVector), z = Vector3.Dot(change, v.UpVector);
            var removed = new Vector3(x * (1f - s.Pitch), y * (1f - s.Roll), z * (1f - s.Yaw));
            state.SpinDelta -= removed;
            Player.Active = true;
            Player.Removed = removed / MathUtil.Rad;
        }
    }
}
