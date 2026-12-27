using System.Collections.Generic;

namespace DriftPhysics
{
    /// <summary>Overlays the player can choose: Gauge with its textures installed, and Full with [Debug] Enabled.</summary>
    static class OverlayChoices
    {
        /// <summary>Overlays for the menu, with the one shown in any case.</summary>
        public static OverlayMode[] All(bool gauge, bool debug, OverlayMode shown)
        {
            var all = new List<OverlayMode>();
            foreach (OverlayMode o in new[] { OverlayMode.Off, OverlayMode.Gauge, OverlayMode.Minimal, OverlayMode.Full })
            {
                if (o == shown || (o != OverlayMode.Gauge || gauge) && (o != OverlayMode.Full || debug))
                {
                    all.Add(o);
                }
            }
            return all.ToArray();
        }

        /// <summary>The one after shown, for the Overlay key; Off after the last.</summary>
        public static OverlayMode Next(bool gauge, bool debug, OverlayMode shown)
        {
            OverlayMode[] all = All(gauge, debug, shown);
            return all[(System.Array.IndexOf(all, shown) + 1) % all.Length];
        }

        /// <summary>Overlay to show for the one set in the INI: Minimal in place of Full without [Debug] Enabled.</summary>
        public static OverlayMode AtStart(OverlayMode set, bool debug) => set == OverlayMode.Full && !debug ? OverlayMode.Minimal : set;
    }
}
