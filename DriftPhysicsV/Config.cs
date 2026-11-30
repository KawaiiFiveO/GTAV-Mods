using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using GTA;

namespace DriftPhysics
{
    /// <summary>Settings from DriftPhysicsV.ini.</summary>
    sealed class Config
    {
        public Keys MenuKey, OverlayKey, LogKey, MarkKey, DumpKey, EditKey, ReloadKey, SlidePowerKey, YawAssistKey, SteeringAssistKey, ModeKey, AirControlKey;

        /// <summary>Gamepad buttons held together to open the menu; empty for none.</summary>
        public GTA.Input.ControlAction[] MenuPad = new GTA.Input.ControlAction[0];

        public ScriptSettings Ini;

        public OverlayMode OverlayAtStart;
        public float MinimalX, MinimalY, MinimalScale;
        public bool SpeedMph;
        public float OverlayX, OverlayY, OverlayScale;
        public GaugeAnchor GaugeAnchor;
        /// <summary>Gauge center's distance from the anchor, pixels of a 720-high screen, and size.</summary>
        public float GaugeX, GaugeY, GaugeScale;
        /// <summary>Gauge moves with the car's g-force, by GaugeSwayAmount times the usual distance.</summary>
        public bool GaugeSway;
        public float GaugeSwayAmount;
        public float MinSlipSpeed;
        /// <summary>Shows the CSV log, handling dump, and handling editor, in the menu and on their keys.</summary>
        public bool Debug;

        /// <summary>Handling names from the [Handling.NAME] section headers.</summary>
        public readonly List<string> HandlingSections = new List<string>();

        public static Config Load(string path)
        {
            ScriptSettings ini = ScriptSettings.Load(path);
            var s = new Config
            {
                MenuKey = GetKey(ini, "Menu", Keys.F7),
                OverlayKey = GetKey(ini, "Overlay", Keys.None),
                LogKey = GetKey(ini, "Log", Keys.F10),
                MarkKey = GetKey(ini, "Mark", Keys.Control | Keys.F10),
                DumpKey = GetKey(ini, "DumpHandling", Keys.None),
                EditKey = GetKey(ini, "EditHandling", Keys.None),
                ReloadKey = GetKey(ini, "Reload", Keys.None),
                SlidePowerKey = GetKey(ini, "SlidePower", Keys.None),
                YawAssistKey = GetKey(ini, "YawAssist", Keys.None),
                SteeringAssistKey = GetKey(ini, "SteeringAssist", Keys.None),
                ModeKey = GetKey(ini, "Mode", Keys.None),
                AirControlKey = GetKey(ini, "AirControl", Keys.None),
                Ini = ini,

                OverlayAtStart = ParseOverlay(ini.GetValue("Telemetry", "OverlayAtStart", "Off")),
                MinimalX = ini.GetValue("Telemetry", "MinimalX", 20f),
                MinimalY = ini.GetValue("Telemetry", "MinimalY", 20f),
                MinimalScale = ini.GetValue("Telemetry", "MinimalScale", 1f),
                SpeedMph = ini.GetValue("Telemetry", "SpeedUnit", "km/h").Trim().Equals("mph", StringComparison.OrdinalIgnoreCase),
                OverlayX = ini.GetValue("Telemetry", "OverlayX", 20f),
                OverlayY = ini.GetValue("Telemetry", "OverlayY", 200f),
                OverlayScale = ini.GetValue("Telemetry", "OverlayScale", 0.3f),
                GaugeAnchor = Enum.TryParse(ini.GetValue("Telemetry", "GaugeAnchor", "BottomRight").Trim(), true, out GaugeAnchor anchor)
                    ? anchor : GaugeAnchor.BottomRight,
                GaugeX = ini.GetValue("Telemetry", "GaugeX", 160f),
                GaugeY = ini.GetValue("Telemetry", "GaugeY", 140f),
                GaugeScale = ini.GetValue("Telemetry", "GaugeScale", 1f),
                GaugeSway = ini.GetValue("Telemetry", "GaugeSway", false),
                GaugeSwayAmount = Math.Max(0f, ini.GetValue("Telemetry", "GaugeSwayAmount", 1f)),
                MinSlipSpeed = ini.GetValue("Telemetry", "MinSlipSpeed", 1f),
                Debug = ini.GetValue("Debug", "Enabled", false),
            };

            var pad = new List<GTA.Input.ControlAction>();
            foreach (string part in ini.GetValue("Keys", "MenuPad", "").Split('+'))
            {
                if (Enum.TryParse(part.Trim(), true, out GTA.Input.ControlAction action))
                {
                    pad.Add(action);
                }
            }
            s.MenuPad = pad.ToArray();

            // ScriptSettings can't list sections, so read the headers directly.
            if (File.Exists(path))
            {
                foreach (string line in File.ReadAllLines(path))
                {
                    Match m = Regex.Match(line, @"^\s*\[Handling\.([^\]]+)\]");
                    if (m.Success)
                    {
                        s.HandlingSections.Add(m.Groups[1].Value.Trim());
                    }
                }
            }
            return s;
        }

        /// <summary>The key set for name; "None" leaves it unbound; missing or unreadable gives fallback.</summary>
        static Keys GetKey(ScriptSettings ini, string name, Keys fallback)
        {
            string text = ini.GetValue("Keys", name, "");
            if (text.Trim().Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                return Keys.None;
            }
            return TryParseKey(text, out Keys key) ? key : fallback;
        }

        /// <summary>Parses "F11", "Ctrl+F11", "Alt+Shift+K" into a Keys value with modifiers, as in KeyEventArgs.KeyData.</summary>
        public static bool TryParseKey(string text, out Keys key)
        {
            key = Keys.None;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }
            foreach (string raw in text.Split('+'))
            {
                string part = raw.Trim();
                switch (part.ToLowerInvariant())
                {
                    case "ctrl":
                    case "control":
                        key |= Keys.Control;
                        continue;
                    case "shift":
                        key |= Keys.Shift;
                        continue;
                    case "alt":
                        key |= Keys.Alt;
                        continue;
                }
                if (!Enum.TryParse(part, true, out Keys code))
                {
                    return false;
                }
                key |= code;
            }
            return (key & Keys.KeyCode) != Keys.None;
        }

        public static string KeyName(Keys key)
        {
            string name = (key & Keys.KeyCode).ToString();
            if ((key & Keys.Alt) != 0) name = "Alt+" + name;
            if ((key & Keys.Shift) != 0) name = "Shift+" + name;
            if ((key & Keys.Control) != 0) name = "Ctrl+" + name;
            return name;
        }
    
        static OverlayMode ParseOverlay(string text)
        {
            switch (text.Trim().ToLowerInvariant())
            {
                case "gauge": return OverlayMode.Gauge;
                case "minimal": return OverlayMode.Minimal;
                case "full": return OverlayMode.Full;
                default: return OverlayMode.Off;
            }
        }
    }
}
