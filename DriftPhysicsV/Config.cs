using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using GTA;
using Control = GTA.Control;

namespace DriftPhysics
{
    /// <summary>Settings from DriftPhysicsV.ini.</summary>
    sealed class Config
    {
        public Keys ReplayInstantKey, ReplayTakeKey, ReplayPlayKey;
        public Keys CarCameraKey, CameraCloserKey, CameraFartherKey, CameraResetKey, CameraFixKey, CameraPreviousShotKey, CameraNextCarKey;
        public Keys MenuKey, OverlayKey, LogKey, MarkKey, NitroToggleKey, WipersKey, LookKey;
        public Keys ShiftUpKey, ShiftDownKey;
        /// <summary>Gamepad combinations count only when their last button is pressed last.</summary>
        public bool PadComboOrder;
        /// <summary>Key held to fire nitro, with optional modifiers.</summary>
        public Keys NitroKey;

        /// <summary>Gamepad buttons held together to open the menu, and to fire nitro; empty for none.</summary>
        public Control[] MenuPad = Array.Empty<Control>(), NitroPad = Array.Empty<Control>();
        public Control[] ShiftUpPad = Array.Empty<Control>(), ShiftDownPad = Array.Empty<Control>(), CarCameraPad = Array.Empty<Control>();

        public IniFile Ini;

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
        /// <summary>Rev beep with the gauge from GaugeRevBeepRpm, at GaugeRevBeepVolume, falling to GaugeRevBeepSustain of it.</summary>
        public bool GaugeRevBeep;
        /// <summary>Rev beep also without the gauge on screen.</summary>
        public bool GaugeRevBeepAlways;
        public float GaugeRevBeepRpm, GaugeRevBeepVolume, GaugeRevBeepSustain;
        public float MinSlipSpeed;
        /// <summary>Shows the CSV log, handling dump, and handling editor in the menu, and turns on the Log and Mark keys.</summary>
        public bool Debug;
        /// <summary>What the player changes in the game is written to the INI.</summary>
        public bool SaveChanges;

        /// <summary>Handling names from the [Handling.NAME] section headers.</summary>
        public readonly List<string> HandlingSections = new List<string>();

        public static Config Load(string path)
        {
            IniFile ini = IniFile.Load(path);
            var s = new Config
            {
                MenuKey = GetKey(ini, "Menu", Keys.F7),
                OverlayKey = GetKey(ini, "Overlay", Keys.None),
                LogKey = GetKey(ini, "Log", Keys.F10),
                MarkKey = GetKey(ini, "Mark", Keys.Control | Keys.F10),
                ShiftUpKey = GetKey(ini, "ShiftUp", Keys.OemCloseBrackets),
                ShiftDownKey = GetKey(ini, "ShiftDown", Keys.OemOpenBrackets),
                NitroToggleKey = GetKey(ini, "NitroToggle", Keys.None),
                WipersKey = GetKey(ini, "Wipers", Keys.None),
                LookKey = GetKey(ini, "Look", Keys.None),
                NitroKey = GetKey(ini, "Nitro", Keys.ShiftKey),
                ReplayInstantKey = GetKey(ini, "ReplayInstant", Keys.F9),
                ReplayTakeKey = GetKey(ini, "ReplayTake", Keys.Control | Keys.F9),
                ReplayPlayKey = GetKey(ini, "ReplayPlay", Keys.F11),
                CarCameraKey = GetKey(ini, "CarCamera", Keys.None),
                CameraCloserKey = GetKey(ini, "CameraCloser", Keys.PageUp),
                CameraFartherKey = GetKey(ini, "CameraFarther", Keys.PageDown),
                CameraResetKey = GetKey(ini, "CameraReset", Keys.Home),
                CameraFixKey = GetKey(ini, "CameraFix", Keys.End),
                CameraPreviousShotKey = GetKey(ini, "CameraPreviousShot", Keys.Insert),
                CameraNextCarKey = GetKey(ini, "CameraNextCar", Keys.Delete),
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
                GaugeRevBeep = ini.GetValue("Telemetry", "GaugeRevBeep", false),
                GaugeRevBeepAlways = ini.GetValue("Telemetry", "GaugeRevBeepAlways", false),
                GaugeRevBeepRpm = ini.GetValue("Telemetry", "GaugeRevBeepRpm", 0.95f),
                GaugeRevBeepVolume = Math.Max(0f, Math.Min(1f, ini.GetValue("Telemetry", "GaugeRevBeepVolume", 0.1f))),
                GaugeRevBeepSustain = Math.Max(0f, Math.Min(1f, ini.GetValue("Telemetry", "GaugeRevBeepSustain", 0.5f))),
                MinSlipSpeed = ini.GetValue("Telemetry", "MinSlipSpeed", 1f),
                Debug = ini.GetValue("Debug", "Enabled", false),
                SaveChanges = ini.GetValue("Menu", "SaveChanges", true),
            };

            s.MenuPad = GetPad(ini, "MenuPad", "");
            s.NitroPad = GetPad(ini, "NitroPad", "ScriptRT+ScriptRDown");
            s.ShiftUpPad = GetPad(ini, "ShiftUpPad", "ScriptPadUp");
            s.ShiftDownPad = GetPad(ini, "ShiftDownPad", "ScriptPadDown");
            s.CarCameraPad = GetPad(ini, "CarCameraPad", "");
            s.PadComboOrder = ini.GetValue("Keys", "PadComboOrder", false);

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

        /// <summary>
        /// Gamepad buttons joined with +; empty for none. With one that can't be read, all are fallback's: the others alone would
        /// be another combination.
        /// </summary>
        static Control[] GetPad(IniFile ini, string name, string fallback)
        {
            return TryParsePad(ini.GetValue("Keys", name, fallback), out Control[] pad) || TryParsePad(fallback, out pad) ? pad : Array.Empty<Control>();
        }

        static bool TryParsePad(string text, out Control[] pad)
        {
            pad = Array.Empty<Control>();
            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }
            string[] parts = text.Split('+');
            var actions = new Control[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                // Enum.TryParse joins names separated by commas into another value.
                if (parts[i].Contains(",") || !Enum.TryParse(parts[i].Trim(), true, out actions[i]) || !Enum.IsDefined(typeof(Control), actions[i]))
                {
                    return false;
                }
            }
            pad = actions;
            return true;
        }

        /// <summary>The key set for name; "None" leaves it unbound; missing or unreadable gives fallback.</summary>
        static Keys GetKey(IniFile ini, string name, Keys fallback)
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
