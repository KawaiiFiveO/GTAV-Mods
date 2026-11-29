using System;
using System.Collections.Generic;
using GTA;

namespace DriftPhysics
{
    /// <summary>
    /// Settings of the rules policy, from [Rules]: ruled classes, strength, and target values, with factors on the targets
    /// per vehicle class in [Rules.CLASS] and per drivetrain in [Rules.FWD], [Rules.AWD], and [Rules.RWD].
    /// </summary>
    sealed class RuleSettings
    {
        /// <summary>fTractionCurveMin ÷ fTractionCurveMax.</summary>
        public const string GripFalloff = "GripFalloff";
        /// <summary>vecInertiaMultiplier.z.</summary>
        public const string YawInertia = "YawInertia";

        /// <summary>Target keys and the ER34's values, the defaults.</summary>
        static readonly (string Key, float Value)[] Defaults =
        {
            ("fTractionCurveLateral", 19.5f),
            ("fSteeringLock", 36f),
            (YawInertia, 1.3f),
            ("fLowSpeedTractionLossMult", 0.7f),
            ("fHandBrakeForce", 0.4f),
            ("fBrakeBiasFront", 0.65f),
            (GripFalloff, 0.85f),
        };

        static readonly string[] Drivetrains = { "FWD", "AWD", "RWD" };

        public readonly HashSet<VehicleClass> Classes = new HashSet<VehicleClass>();
        public float Strength = 0.5f;
        /// <summary>Base targets; a key left empty in the INI is not changed.</summary>
        public readonly Dictionary<string, float> Targets = new Dictionary<string, float>();
        readonly Dictionary<string, Dictionary<string, float>> factors = new Dictionary<string, Dictionary<string, float>>(StringComparer.OrdinalIgnoreCase);

        public static RuleSettings Read(ScriptSettings ini)
        {
            var s = new RuleSettings
            {
                Strength = ini.GetValue("Rules", "Strength", 0.5f),
            };
            string classes = ini.GetValue("Rules", "Classes", "Compacts, Sedans, Coupes, Muscle, SportsClassics, Sports, Super, SUVs, Emergency");
            foreach (string part in classes.Split(','))
            {
                if (Enum.TryParse(part.Trim(), true, out VehicleClass c))
                {
                    s.Classes.Add(c);
                }
            }
            foreach (var (key, value) in Defaults)
            {
                string text = ini.GetValue("Rules", key, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (text.Trim().Length > 0)
                {
                    s.Targets[key] = ini.GetValue("Rules", key, value);
                }
            }
            var groups = new List<string>(Drivetrains);
            foreach (VehicleClass c in Enum.GetValues(typeof(VehicleClass)))
            {
                groups.Add(c.ToString());
            }
            foreach (string group in groups)
            {
                var f = new Dictionary<string, float>();
                foreach (string key in s.Targets.Keys)
                {
                    float x = ini.GetValue("Rules." + group, key, 1f);
                    if (x != 1f)
                    {
                        f[key] = x;
                    }
                }
                if (f.Count > 0)
                {
                    s.factors[group] = f;
                }
            }
            return s;
        }

        /// <summary>Drivetrain from fDriveBiasFront: FWD above 0.8, RWD below 0.2, AWD between.</summary>
        public static string Drivetrain(float driveBiasFront) => driveBiasFront > 0.8f ? "FWD" : driveBiasFront < 0.2f ? "RWD" : "AWD";

        /// <summary>The base target × the class factor × the drivetrain factor.</summary>
        public float Target(string key, VehicleClass? cls, string drive)
        {
            return Targets[key] * Factor(cls?.ToString(), key) * Factor(drive, key);
        }

        float Factor(string group, string key)
        {
            return group != null && factors.TryGetValue(group, out Dictionary<string, float> f) && f.TryGetValue(key, out float x) ? x : 1f;
        }
    }
}
