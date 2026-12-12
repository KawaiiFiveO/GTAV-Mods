// Dash cam realism's render test, milestone 1, in the Debug submenu. Plan: references/dashcam-realism-plan.md.

using System;
using System.Linq;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>
    /// Tests for the dash cam's effects: the bridge to the ReShade shader, with the shader's own tests; timecycle modifiers;
    /// coronas off; camera motion blur; and a red light behind the car. Not saved.
    /// </summary>
    sealed class RenderTest
    {
        /// <summary>SET_SCRIPT_GFX_DRAW_ORDER's last layer, after screen fades.</summary>
        const int DrawOrderLast = 8, DrawOrderDefault = 4;
        const Hash GetActualScreenResolution = (Hash)0x873C9F3104101DD3;
        const Hash SetExtraTcModifier = (Hash)0x5096FD9CCB49056D;
        const Hash ClearExtraTcModifier = (Hash)0x92CCC17A7A2285DA;
        const Hash GetFinalRenderedCamFov = (Hash)0x80EC114669DAEFF4;
        const Hash GetTimecycleModifierIndex = (Hash)0xFDF3D97C674AFB66;
        const Hash GetExtraTcModifier = (Hash)0xBB0527EC6341496D;

        public bool Bridge, Drop;
        /// <summary>Fisheye's horizontal field of view, deg; 0 is off.</summary>
        public float Fisheye;
        /// <summary>Index in Modifiers; -1 is off.</summary>
        public int Modifier = -1;
        public float ModifierStrength = 1f;
        public bool Flares, Glow;

        public string[] Modifiers = Array.Empty<string>();
        string flaresModifier;
        float glowBack, glowHeight, glowRange, glowIntensity;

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
            glowBack = CarShots.Clamp(ini.GetValue("Debug", "TestGlowBack", 0.4f), -2f, 5f);
            glowHeight = CarShots.Clamp(ini.GetValue("Debug", "TestGlowHeight", 0.15f), -1f, 3f);
            glowRange = CarShots.Clamp(ini.GetValue("Debug", "TestGlowRange", 5f), 0.1f, 50f);
            glowIntensity = CarShots.Clamp(ini.GetValue("Debug", "TestGlowIntensity", 1.5f), 0f, 100f);
        }

        /// <summary>Applies the tests each frame; car is the one the camera shows, or null.</summary>
        public void Update(Vehicle car, bool dashCam)
        {
            UpdateModifiers();
            if (Glow && car != null && car.Exists())
            {
                car.Model.GetDimensions(out Vector3 min, out _);
                Vector3 at = car.GetOffsetPosition(new Vector3(0f, min.Y - glowBack, min.Z + glowHeight));
                Function.Call(Hash.DRAW_LIGHT_WITH_RANGE, at.X, at.Y, at.Z, 255, 20, 10, glowRange, glowIntensity);
            }
            BridgeFlags flags = (dashCam ? BridgeFlags.DashCam : BridgeFlags.None)
                | (Bridge ? BridgeFlags.TestBridge : BridgeFlags.None)
                | (Drop ? BridgeFlags.TestDrop : BridgeFlags.None)
                | (Fisheye > 0f ? BridgeFlags.TestFisheye : BridgeFlags.None);
            if ((flags & ~BridgeFlags.DashCam) != BridgeFlags.None)
            {
                var data = new BridgeData { Flags = flags, RenderFov = Function.Call<float>(GetFinalRenderedCamFov), FisheyeFov = Fisheye };
                Draw(data.Encode());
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

        /// <summary>Takes off the modifiers it set, on reload and when the script ends.</summary>
        public void Clear()
        {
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

        /// <summary>Draws the bytes as blocks of exact colors, on whole pixels, over everything else.</summary>
        static void Draw(byte[] bytes)
        {
            var w = new OutputArgument();
            var h = new OutputArgument();
            Function.Call(GetActualScreenResolution, w, h);
            float width = w.GetResult<int>(), height = h.GetResult<int>();
            if (width <= 0f || height <= 0f)
            {
                return;
            }
            const float b = BridgeData.BlockPixels;
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_ORDER, DrawOrderLast);
            for (int i = 0; i < BridgeData.Blocks(bytes.Length); i++)
            {
                int k = i * 3;
                Function.Call(Hash.DRAW_RECT, (i * b + b / 2f) / width, b / 2f / height, b / width, b / height,
                    bytes[k], k + 1 < bytes.Length ? bytes[k + 1] : 0, k + 2 < bytes.Length ? bytes[k + 2] : 0, 255, false);
            }
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_ORDER, DrawOrderDefault);
        }
    }
}
