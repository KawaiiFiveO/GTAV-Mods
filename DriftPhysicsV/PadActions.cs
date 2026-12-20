using System.Collections.Generic;
using System.Linq;
using GTA;
using GTA.Native;
using Control = GTA.Control;

namespace DriftPhysics
{
    /// <summary>The game's actions on gamepad buttons that the mod's bindings use, turned off while a binding is in use.</summary>
    static class PadActions
    {
        static readonly Dictionary<Control, Control[]> Actions = new Dictionary<Control, Control[]>
        {
            [Control.ScriptPadUp] = new[] { Control.Phone, Control.PhoneUp },
            [Control.ScriptPadDown] = new[] { Control.CharacterWheel, Control.HUDSpecial, Control.PhoneDown },
            [Control.ScriptRRight] = new[] { Control.VehicleCinCam },
            [Control.ScriptRDown] = new[] { Control.VehicleDuck },
            [Control.ScriptLB] = new[] { Control.VehicleAim },
        };

        /// <summary>
        /// Turns off for this frame the game's actions on a binding's buttons, with a gamepad as last input, by
        /// PadInput.Blocks: always for a button on its own.
        /// </summary>
        public static void Disable(Control[] binding)
        {
            if (binding.Length == 0 || Game.LastInputMethod != InputMethod.GamePad)
            {
                return;
            }
            for (int i = 0; i < binding.Length; i++)
            {
                if (!Actions.TryGetValue(binding[i], out Control[] actions) || !PadInput.Blocks(binding, i))
                {
                    continue;
                }
                foreach (Control action in actions)
                {
                    Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, (int)action, true);
                }
            }
        }

        /// <summary>The binding uses D-pad up or down.</summary>
        public static bool HasDpad(Control[] binding) => binding.Contains(Control.ScriptPadUp) || binding.Contains(Control.ScriptPadDown);
    }
}
