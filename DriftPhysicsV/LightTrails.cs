using System;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    enum BrakeTrails { On, Night, Off }

    /// <summary>
    /// The game's own red light trails behind the taillights: while braking, while the handbrake is held, and faint ones at
    /// speed while the lights are on. They need no textures of the mod, and show with the drift effects off too.
    /// </summary>
    sealed class LightTrails
    {
        const string Asset = "core", Effect = "veh_light_red_trail";
        /// <summary>Least brake, and speed, m/s, for brake trails.</summary>
        const float MinBrake = 0.3f, MinSpeed = 12f;
        /// <summary>Faint trails appear from FaintFrom, and have their full strength from FaintFull, m/s.</summary>
        const float FaintFrom = 20f, FaintFull = 33f;
        /// <summary>Change of strength per second, up and down.</summary>
        const float Rise = 10f, Fall = 4f;
        static readonly string[] Lights = { "taillight_l", "taillight_r" };

        /// <summary>
        /// Copies of each light's trail in the same place, at most: opacity can't be more than 1, but copies add up. Brightness
        /// and daylight need them.
        /// </summary>
        const int MaxCopies = 4;

        /// <summary>Each light's trail, then the copies, a light's after another's.</summary>
        readonly int[] trails = new int[MaxCopies * Lights.Length];
        int vehicle;
        float strength;

        public BrakeTrails Brake = BrakeTrails.Off;
        /// <summary>Full trails while the handbrake is held, day and night, whatever Brake is.</summary>
        public bool Handbrake;
        /// <summary>Faint trails at speed, and their size and opacity against brake trails, 0 to 1.</summary>
        public bool Faint;
        public float FaintStrength = 0.25f;
        /// <summary>Scale on the opacity of all trails, over several copies above 1; twice that in full daylight.</summary>
        public float Brightness = 1f;
        /// <summary>Twice as bright in full daylight.</summary>
        public bool DaylightBoost = true;
        /// <summary>What the trails do, for the test menu.</summary>
        public string Status { get; private set; } = "off";
        public bool Running => Array.Exists(trails, t => t != 0);

        public void Load(IniFile ini)
        {
            Brake = Enum.TryParse(ini.GetValue("LightTrails", "Brake", "Off").Trim(), true, out BrakeTrails b) && Enum.IsDefined(typeof(BrakeTrails), b) ? b : BrakeTrails.Off;
            Faint = ini.GetValue("LightTrails", "AtSpeed", false);
            Handbrake = ini.GetValue("LightTrails", "Handbrake", false);
            FaintStrength = Math.Max(0f, Math.Min(1f, ini.GetValue("LightTrails", "AtSpeedStrength", 0.25f)));
            Brightness = Math.Max(0.1f, Math.Min(MaxCopies / 2f, ini.GetValue("LightTrails", "Brightness", 1f)));
        }

        /// <summary>The settings of other trails, as the menu changes them; with their brightness, unless brightness is false.</summary>
        public void Follow(LightTrails other, bool brightness = true)
        {
            Brake = other.Brake;
            Handbrake = other.Handbrake;
            Faint = other.Faint;
            FaintStrength = other.FaintStrength;
            if (brightness)
            {
                Brightness = other.Brightness;
                DaylightBoost = other.DaylightBoost;
            }
        }

        /// <summary>Name in the debug trace.</summary>
        public string Name = "player";
        Vector3 tracedPosition;

        /// <summary>Call every frame; daylight is 1 by day to 0 at night.</summary>
        public void Update(VehicleState state, bool show, float daylight, float dt)
        {
            if (!show || state.Vehicle.Handle != vehicle)
            {
                Stop();
                vehicle = show ? state.Vehicle.Handle : 0;
            }
            float target = show ? Target(state, daylight < 0.5f) : 0f;
            float total = 0f;
            try
            {
                if (target <= 0f && (strength <= FaintStrength * 0.1f || !Faint))
                {
                    // The effect fades by itself what it has drawn.
                    Stop();
                    Status = "off";
                    return;
                }
                strength = target > strength ? Math.Min(target, strength + Rise * dt) : Math.Max(target, strength - Fall * dt);
                if (!Function.Call<bool>(Hash.HAS_NAMED_PTFX_ASSET_LOADED, Asset))
                {
                    Function.Call(Hash.REQUEST_NAMED_PTFX_ASSET, Asset);
                    Status = "loading";
                    return;
                }
                total = Show(state, daylight);
            }
            finally
            {
                if (TrailTrace.On)
                {
                    Trace(state, show, target, total);
                }
            }
        }

        void Trace(VehicleState state, bool show, float target, float total)
        {
            Vehicle v = state.Vehicle;
            bool exists = v != null && v.Exists();
            Vector3 p = exists ? v.Position : Vector3.Zero;
            float moved = p.DistanceTo(tracedPosition);
            tracedPosition = p;
            var sb = new System.Text.StringBuilder();
            sb.Append(Name).Append(',').Append(exists ? v.Handle : 0).Append(',').Append(show ? 1 : 0)
                .Append(',').Append(TrailTrace.F(state.Speed)).Append(',').Append(state.Gear)
                .Append(',').Append(TrailTrace.F(state.BrakeInput)).Append(',').Append(state.HandbrakeInput ? 1 : 0)
                .Append(',').Append(exists && v.AreLightsOn ? 1 : 0)
                .Append(',').Append(exists && Function.Call<bool>(Hash.IS_ENTITY_STATIC, v) ? 1 : 0)
                .Append(',').Append(state.InAir ? 1 : 0)
                .Append(',').Append(TrailTrace.F(target)).Append(',').Append(TrailTrace.F(strength)).Append(',').Append(TrailTrace.F(total))
                .Append(',').Append(Function.Call<bool>(Hash.HAS_NAMED_PTFX_ASSET_LOADED, Asset) ? 1 : 0)
                .Append(',').Append(TrailTrace.F(moved)).Append(',');
            for (int i = 0; i < trails.Length; i++)
            {
                if (trails[i] != 0)
                {
                    sb.Append(i).Append(':').Append(trails[i]).Append(':')
                        .Append(Function.Call<bool>(Hash.DOES_PARTICLE_FX_LOOPED_EXIST, trails[i]) ? 1 : 0).Append(' ');
                }
            }
            TrailTrace.Write("T", sb.ToString());
        }

        /// <summary>Starts, keeps, and sets the effects for this frame's strength; returns the opacity of all copies.</summary>
        float Show(VehicleState state, float daylight)
        {
            // Twice as bright in full daylight: one copy fills up before the next starts.
            float total = Math.Min(MaxCopies, strength * Brightness * (1f + (DaylightBoost ? daylight : 0f)));
            for (int i = 0; i < trails.Length; i++)
            {
                float opacity = Math.Max(0f, Math.Min(1f, total - i / Lights.Length));
                if (opacity <= 0f)
                {
                    Stop(i);
                    continue;
                }
                // Started again when the removal of the game's tire smoke takes it.
                if (trails[i] == 0 || !Function.Call<bool>(Hash.DOES_PARTICLE_FX_LOOPED_EXIST, trails[i]))
                {
                    int old = trails[i];
                    trails[i] = Start(state.Vehicle, i % Lights.Length);
                    if (TrailTrace.On)
                    {
                        TrailTrace.Event($"{Name} start slot {i}: {trails[i]}" + (old != 0 ? $", replacing {old}, gone" : ""));
                    }
                }
                if (trails[i] != 0)
                {
                    // The effect shows nothing without its speed input.
                    Function.Call(Hash.SET_PARTICLE_FX_LOOPED_EVOLUTION, trails[i], "speed", 1f, false);
                    Function.Call(Hash.SET_PARTICLE_FX_LOOPED_ALPHA, trails[i], opacity);
                    Function.Call(Hash.SET_PARTICLE_FX_LOOPED_SCALE, trails[i], strength);
                }
            }
            Status = $"{strength * 100f:F0}%, opacity {total * 100f:F0}%";
            return total;
        }

        float Target(VehicleState state, bool night)
        {
            // Gear 0 is reverse; a car moved at once, by a replay's scrub or skip, can show gear 0 going forward for a while.
            if (state.Gear < 1 && state.LocalVelocity.Y <= 0f)
            {
                return 0f;
            }
            if ((Brake == BrakeTrails.On || (Brake == BrakeTrails.Night && night)) && state.BrakeInput >= MinBrake && state.Speed >= MinSpeed)
            {
                return 1f;
            }
            if (Handbrake && state.HandbrakeInput && state.Speed >= MinSpeed)
            {
                return 1f;
            }
            return Faint && state.Vehicle.AreLightsOn ? FaintStrength * DriftSmoke.Smooth((state.Speed - FaintFrom) / (FaintFull - FaintFrom)) : 0f;
        }

        static int Start(Vehicle v, int light)
        {
            Function.Call(Hash.USE_PARTICLE_FX_ASSET, Asset);
            EntityBone bone = v.Bones[Lights[light]];
            if (bone.IsValid)
            {
                return Function.Call<int>(Hash.START_PARTICLE_FX_LOOPED_ON_ENTITY_BONE, Effect, v, 0f, 0f, 0f, 0f, 0f, 0f, bone.Index, 1f, false, false, false);
            }
            v.Model.GetDimensions(out Vector3 min, out Vector3 max);
            return Function.Call<int>(Hash.START_PARTICLE_FX_LOOPED_ON_ENTITY, Effect, v, (light == 0 ? min.X : max.X) * 0.8f, min.Y, min.Z + (max.Z - min.Z) * 0.6f,
                0f, 0f, 0f, 1f, false, false, false);
        }

        public void Stop()
        {
            strength = 0f;
            for (int i = 0; i < trails.Length; i++)
            {
                Stop(i);
            }
        }

        void Stop(int i)
        {
            if (trails[i] != 0)
            {
                Function.Call(Hash.STOP_PARTICLE_FX_LOOPED, trails[i], false);
                trails[i] = 0;
            }
        }
    }
}
