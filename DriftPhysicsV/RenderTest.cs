// Dash cam realism's render test, in the Debug submenu.

using System;
using System.Linq;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>
    /// Tests for the dash cam's effects: DashCam.fx's own tests, drawn through ShaderBridge; timecycle modifiers; coronas
    /// off; camera motion blur; a red light behind the car; and ReShade's effects before the HUD. Not saved.
    /// </summary>
    sealed class RenderTest : IDisposable
    {
        const Hash SetExtraTcModifier = (Hash)0x5096FD9CCB49056D;
        const Hash ClearExtraTcModifier = (Hash)0x92CCC17A7A2285DA;
        const Hash GetTimecycleModifierIndex = (Hash)0xFDF3D97C674AFB66;
        const Hash GetExtraTcModifier = (Hash)0xBB0527EC6341496D;

        public bool Bridge, Drop, HudMask;
        /// <summary>Fisheye's horizontal field of view, deg; 0 is off.</summary>
        public float Fisheye;
        /// <summary>Rain on the glass, 0 to 1, in place of the weather's; negative is off.</summary>
        public float Rain = -1f;
        /// <summary>Rain on the screen, 0 to 1, in place of the weather's, in every view in a car; negative is off.</summary>
        public float ScreenRain = -1f;
        /// <summary>Index in Modifiers; -1 is off.</summary>
        public int Modifier = -1;
        public float ModifierStrength = 1f;
        public bool Flares, Glow;
        /// <summary>ReShade's effects run before the HUD, with reshade-addon/ installed.</summary>
        public bool Marker;

        public string[] Modifiers = Array.Empty<string>();
        string flaresModifier;
        float glowBack, glowHeight, glowRange, glowIntensity;

        readonly ReShadeMarker marker = new ReShadeMarker();
        string appliedModifier;
        float appliedStrength = float.NaN;
        bool appliedFlares;
        /// <summary>Extra modifier's index read in the frame Test flares set it; -2 before.</summary>
        int extraOnSet = -2;

        public void Load(IniFile ini)
        {
            Modifiers = ini.GetValue("Debug", "TestModifiers", "superDARK, mp_x17dlc_base_dark, mp_x17dlc_base_darkest, morgue_dark, NO_coronas")
                .Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
            Modifier = Math.Min(Modifier, Modifiers.Length - 1);
            flaresModifier = ini.GetValue("Debug", "TestFlaresModifier", "NO_coronas").Trim();
            glowBack = MathUtil.Clamp(ini.GetValue("Debug", "TestGlowBack", 0.4f), -2f, 5f);
            glowHeight = MathUtil.Clamp(ini.GetValue("Debug", "TestGlowHeight", 0.15f), -1f, 3f);
            glowRange = MathUtil.Clamp(ini.GetValue("Debug", "TestGlowRange", 5f), 0.1f, 50f);
            glowIntensity = MathUtil.Clamp(ini.GetValue("Debug", "TestGlowIntensity", 1.5f), 0f, 100f);
        }

        /// <summary>DashCam.fx's tests that are on.</summary>
        public BridgeFlags Tests => (Bridge ? BridgeFlags.TestBridge : BridgeFlags.None) | (Drop ? BridgeFlags.TestDrop : BridgeFlags.None);

        /// <summary>Applies the tests each frame; car is the one the camera shows, or null.</summary>
        public void Update(Vehicle car)
        {
            UpdateModifiers();
            marker.Update(Marker);
            if (Glow && car != null && car.Exists())
            {
                car.Model.GetDimensions(out Vector3 min, out _);
                Vector3 at = car.GetOffsetPosition(new Vector3(0f, min.Y - glowBack, min.Z + glowHeight));
                Function.Call(Hash.DRAW_LIGHT_WITH_RANGE, at.X, at.Y, at.Z, 255, 20, 10, glowRange, glowIntensity);
            }
        }

        /// <summary>The game's modifier and extra modifier, by index, -1 for none; and the names the test set.</summary>
        public string Report()
        {
            int main = Function.Call<int>(GetTimecycleModifierIndex), extra = Function.Call<int>(GetExtraTcModifier);
            return "modifier " + main + (appliedModifier != null ? " (set " + appliedModifier + ")" : "")
                + "~n~extra " + extra + (appliedFlares ? " (set " + flaresModifier + ")" : "")
                + (extraOnSet > -2 ? "~n~extra when set " + extraOnSet : "");
        }

        /// <summary>Takes off the modifiers and marker it set, when the script ends.</summary>
        public void Dispose()
        {
            marker.Dispose();
            if (appliedModifier != null)
            {
                Function.Call(Hash.CLEAR_TIMECYCLE_MODIFIER);
            }
            if (appliedFlares)
            {
                Function.Call(ClearExtraTcModifier);
            }
            appliedModifier = null;
            appliedStrength = float.NaN;
            appliedFlares = false;
        }

        void UpdateModifiers()
        {
            string modifier = Modifier >= 0 && Modifier < Modifiers.Length ? Modifiers[Modifier] : null;
            if (modifier != appliedModifier)
            {
                if (modifier == null)
                {
                    Function.Call(Hash.CLEAR_TIMECYCLE_MODIFIER);
                }
                else
                {
                    Function.Call(Hash.SET_TIMECYCLE_MODIFIER, modifier);
                }
                appliedModifier = modifier;
                appliedStrength = float.NaN;
            }
            if (modifier != null && ModifierStrength != appliedStrength)
            {
                Function.Call(Hash.SET_TIMECYCLE_MODIFIER_STRENGTH, ModifierStrength);
                appliedStrength = ModifierStrength;
            }
            if (Flares != appliedFlares)
            {
                if (Flares)
                {
                    Function.Call(SetExtraTcModifier, flaresModifier);
                    extraOnSet = Function.Call<int>(GetExtraTcModifier);
                }
                else
                {
                    Function.Call(ClearExtraTcModifier);
                }
                appliedFlares = Flares;
            }
        }
    }
}
