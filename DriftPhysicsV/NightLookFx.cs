// Dash cam's night look in the game. Plan: references/dashcam-realism-plan.md.

using System;
using GTA;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>
    /// Puts NightLook's modifier on the game's timecycle. A modifier the game or a mission set is left alone, and the
    /// night look comes back when it's cleared.
    /// </summary>
    sealed class NightLookFx
    {
        const Hash GetTimecycleModifierIndex = (Hash)0xFDF3D97C674AFB66;

        public readonly NightLook Look = new NightLook();
        /// <summary>Night's share at the game hour, 0 to 1, by the night look's dusk and dawn.</summary>
        public float Darkness { get; private set; }
        public Action<string> Notify;
        public NightLookCameras Cameras;

        string applied;
        int appliedIndex = -1;
        float appliedStrength = float.NaN;
        /// <summary>The dlcpack's modifiers aren't in the game; set until the settings are reloaded.</summary>
        bool missing;

        public void Load(IniFile ini)
        {
            Clear();
            missing = false;
            Look.Look = Parse(ini.GetValue("DashCam", "NightLook", "Off"), NightLookChoice.Off);
            Look.CoronasOff = string.Equals(ini.GetValue("DashCam", "Coronas", "Normal").Trim(), "Off", StringComparison.OrdinalIgnoreCase);
            Look.DuskStart = Hour(ini, "DuskStart", 19f);
            Look.DuskEnd = Hour(ini, "DuskEnd", 21f);
            Look.DawnStart = Hour(ini, "DawnStart", 5f);
            Look.DawnEnd = Hour(ini, "DawnEnd", 7f);
            Cameras = Parse(ini.GetValue("DashCam", "Cameras", "DashCam"), NightLookCameras.DashCam);
        }

        /// <summary>Applies the night look each frame, by what the camera shows: the dash cam, or another Car Camera shot.</summary>
        public void Update(bool dashCam, bool carCamera)
        {
            bool on = InView(dashCam, carCamera);
            float hour = Function.Call<int>(Hash.GET_CLOCK_HOURS) + Function.Call<int>(Hash.GET_CLOCK_MINUTES) / 60f;
            Darkness = Look.Darkness(hour);
            Look.Update(on && !missing, hour, Game.LastFrameTime);
            string name = Look.Strength > 0f ? Look.Modifier : null;
            int current = Function.Call<int>(GetTimecycleModifierIndex);
            if (applied != null && current != appliedIndex)
            {
                // Another modifier replaced it, or it was cleared.
                applied = null;
            }
            if (name == null)
            {
                Clear();
                return;
            }
            if (applied == null && current != -1)
            {
                return;
            }
            if (name != applied)
            {
                Function.Call(Hash.SET_TIMECYCLE_MODIFIER, name);
                appliedIndex = Function.Call<int>(GetTimecycleModifierIndex);
                if (appliedIndex == -1)
                {
                    missing = true;
                    applied = null;
                    Notify?.Invoke("~r~Night look and coronas need DriftPhysicsV's dlcpack.");
                    return;
                }
                applied = name;
                appliedStrength = float.NaN;
            }
            if (Look.Strength != appliedStrength)
            {
                Function.Call(Hash.SET_TIMECYCLE_MODIFIER_STRENGTH, Look.Strength);
                appliedStrength = Look.Strength;
            }
        }

        /// <summary>The view is one of Cameras': the dash cam, or another Car Camera shot.</summary>
        public bool InView(bool dashCam, bool carCamera) => Cameras == NightLookCameras.All || (Cameras == NightLookCameras.CarCamera && carCamera) || dashCam;

        /// <summary>Tries the dlcpack's modifiers again, after a choice changes.</summary>
        public void Retry() => missing = false;

        /// <summary>Takes off its modifier, if it's still the game's.</summary>
        public void Clear()
        {
            if (applied != null && Function.Call<int>(GetTimecycleModifierIndex) == appliedIndex)
            {
                Function.Call(Hash.CLEAR_TIMECYCLE_MODIFIER);
            }
            applied = null;
            appliedStrength = float.NaN;
        }

        static float Hour(IniFile ini, string key, float fallback) => CarShots.Clamp(ini.GetValue("DashCam", key, fallback), 0f, 24f);

        static T Parse<T>(string text, T fallback) where T : struct
        {
            return Enum.TryParse(text.Trim(), true, out T value) && Enum.IsDefined(typeof(T), value) ? value : fallback;
        }
    }
}
