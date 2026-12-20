using System.Collections.Generic;
using System.Linq;
using Control = GTA.Control;

namespace DriftPhysics
{
    /// <summary>Whether each of the mod's gamepad bindings counts this frame, by PadCombo; updated once per frame.</summary>
    static class PadInput
    {
        /// <summary>By binding: the same array as in the settings.</summary>
        static readonly Dictionary<Control[], PadCombo> Combos = new Dictionary<Control[], PadCombo>();

        /// <summary>Combinations count only when their last button is pressed last.</summary>
        public static bool Ordered { get; private set; }

        /// <summary>Starts over, for new settings.</summary>
        public static void Reset(bool ordered)
        {
            Ordered = ordered;
            Combos.Clear();
        }

        /// <summary>Each frame, before any binding is read.</summary>
        public static void Update(params Control[][] bindings)
        {
            foreach (Control[] binding in bindings.Where(b => b.Length > 0))
            {
                if (!Combos.TryGetValue(binding, out PadCombo combo))
                {
                    combo = new PadCombo();
                    Combos[binding] = combo;
                }
                combo.Update(binding.Select(GameApi.IsControlHeld).ToArray(), Ordered);
            }
        }

        /// <summary>The game's action on the binding's button at index is blocked this frame, by PadCombo.Blocks.</summary>
        public static bool Blocks(Control[] binding, int index)
        {
            return Combos.TryGetValue(binding, out PadCombo combo) && combo.Blocks(binding.Select(GameApi.IsControlHeld).ToArray(), index, Ordered);
        }

        /// <summary>The binding's button at index is still held since the binding last counted.</summary>
        public static bool Taken(Control[] binding, int index) => Combos.TryGetValue(binding, out PadCombo combo) && combo.Taken(index);

        /// <summary>The binding counts this frame; false for none.</summary>
        public static bool Counts(Control[] binding) => binding.Length > 0 && Combos.TryGetValue(binding, out PadCombo combo) && combo.Counts;
    }
}
