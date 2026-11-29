using System;
using System.Collections.Generic;
using System.Globalization;
using GTA;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>
    /// Checks of add-on handlings: invalid values, which the rules policy fixes, and values unusual for vanilla road cars,
    /// which the full overlay shows. Ranges and drivetrain shares come from the vanilla survey of the ruled classes,
    /// drift tunes left out.
    /// </summary>
    static class HandlingDiagnostics
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>10th and 90th percentiles of vanilla road cars, in handling.meta units.</summary>
        static readonly (string Key, float Low, float High)[] Ranges =
        {
            ("fTractionCurveLateral", 19f, 22.5f),
            ("fSteeringLock", 35f, 42f),
            (RuleSettings.YawInertia, 1.1f, 1.8f),
            ("fLowSpeedTractionLossMult", 1f, 1.3f),
            ("fHandBrakeForce", 0.35f, 0.8f),
            ("fBrakeBiasFront", 0.425f, 0.65f),
            (RuleSettings.GripFalloff, 0.8f, 0.955f),
            ("fInitialDragCoeff", 6.775f, 11f),
            ("fBrakeForce", 0.45f, 1.1f),
        };

        /// <summary>Share of vanilla handlings per class with each drivetrain: FWD, AWD, RWD.</summary>
        static readonly Dictionary<VehicleClass, (float Fwd, float Awd, float Rwd)> DriveShares = new Dictionary<VehicleClass, (float, float, float)>
        {
            [VehicleClass.Compacts] = (0.50f, 0.06f, 0.44f),
            [VehicleClass.Coupes] = (0.12f, 0f, 0.88f),
            [VehicleClass.Emergency] = (0f, 0.22f, 0.78f),
            [VehicleClass.Muscle] = (0f, 0.04f, 0.96f),
            [VehicleClass.SUVs] = (0f, 0.98f, 0.02f),
            [VehicleClass.Sedans] = (0.11f, 0.05f, 0.84f),
            [VehicleClass.Sports] = (0.02f, 0.33f, 0.65f),
            [VehicleClass.SportsClassics] = (0.02f, 0f, 0.98f),
            [VehicleClass.Super] = (0f, 0.43f, 0.57f),
        };

        /// <summary>Fixes invalid values in place; returns a message per fix and adds the fields changed to set.</summary>
        public static List<string> Fix(HandlingFields.Values v, List<HandlingFields.Field> set)
        {
            var fixes = new List<string>();
            float max = v.F("fTractionCurveMax"), min = v.F("fTractionCurveMin");
            if (min > max)
            {
                v["fTractionCurveMax"] = min;
                v["fTractionCurveMin"] = max;
                set.Add(HandlingFields.All["fTractionCurveMax"]);
                set.Add(HandlingFields.All["fTractionCurveMin"]);
                fixes.Add($"grip curve inverted, {Show(min)} over {Show(max)}: swapped");
            }
            foreach (string key in new[] { "fDriveBiasFront", "fBrakeBiasFront", "fTractionBiasFront" })
            {
                float x = v.F(key);
                if (x < 0f || x > 1f)
                {
                    v[key] = Math.Max(0f, Math.Min(1f, x));
                    set.Add(HandlingFields.All[key]);
                    fixes.Add($"{key} {Show(x)} outside 0 to 1: clamped");
                }
            }
            return fixes;
        }

        /// <summary>Invalid values that can't be fixed, and values unusual for vanilla road cars or for the class.</summary>
        public static List<string> Check(HandlingFields.Values v, VehicleClass? cls)
        {
            var flags = new List<string>();
            var inertia = (Vector3)v["vecInertiaMultiplier"];
            foreach (var (key, x) in new[]
            {
                ("fMass", v.F("fMass")), ("fTractionCurveMax", v.F("fTractionCurveMax")),
                ("fTractionCurveLateral", v.F("fTractionCurveLateral")), ("fSteeringLock", v.F("fSteeringLock")),
                ("fInitialDriveForce", v.F("fInitialDriveForce")), ("vecInertiaMultiplier", Math.Min(inertia.X, Math.Min(inertia.Y, inertia.Z))),
            })
            {
                if (x <= 0f)
                {
                    flags.Add($"~r~{key} {Show(x)}: invalid");
                }
            }
            if ((int)v["nInitialDriveGears"] < 1)
            {
                flags.Add("~r~nInitialDriveGears " + v["nInitialDriveGears"] + ": invalid");
            }

            foreach (var (key, low, high) in Ranges)
            {
                float x = Get(v, key);
                if (x < low || x > high)
                {
                    flags.Add($"{key} {Show(x)}, vanilla {Show(low)} to {Show(high)}");
                }
            }

            if (cls is VehicleClass c && DriveShares.TryGetValue(c, out var shares))
            {
                string drive = RuleSettings.Drivetrain(v.F("fDriveBiasFront"));
                float share = drive == "FWD" ? shares.Fwd : drive == "AWD" ? shares.Awd : shares.Rwd;
                if (share < 0.1f)
                {
                    flags.Add($"{drive} in {c}: {share * 100f:F0}% of vanilla {c}");
                }
            }
            return flags;
        }

        /// <summary>A rules target key's value: a field, or GripFalloff or YawInertia.</summary>
        public static float Get(HandlingFields.Values v, string key)
        {
            if (key == RuleSettings.GripFalloff)
            {
                float max = v.F("fTractionCurveMax");
                return max > 0f ? v.F("fTractionCurveMin") / max : 0f;
            }
            if (key == RuleSettings.YawInertia)
            {
                return ((Vector3)v["vecInertiaMultiplier"]).Z;
            }
            return v.F(key);
        }

        static string Show(float x) => x.ToString("0.###", Inv);
    }
}
