using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using GTA;

namespace DriftPhysics
{
    /// <summary>Handling names, and the handling fields that telemetry shows.</summary>
    static class HandlingInfo
    {
        /// <summary>CHandlingData offset of the handling name's hash. Checked by each handling dump.</summary>
        public const int NameHashOffset = 0x8;

        /// <summary>CHandlingData offset of the rear drive bias, 2(1 − fDriveBiasFront); see references/gta5-handling-memory.md.</summary>
        const int DriveBiasRearOffset = 0x4C;

        /// <summary>Fields the handling layer changes, in handling.meta units.</summary>
        public static readonly (string Name, Func<HandlingData, float> Get)[] Fields =
        {
            ("fMass", h => h.Mass),
            ("fInitialDragCoeff", DragCoeff),
            ("fDownforceModifier", h => h.DownForceModifier),
            ("vecCentreOfMassOffset.z", h => h.CenterOfMassOffset.Z),
            ("vecInertiaMultiplier.x", h => h.InertiaMultiplier.X),
            ("vecInertiaMultiplier.y", h => h.InertiaMultiplier.Y),
            ("vecInertiaMultiplier.z", h => h.InertiaMultiplier.Z),
            ("fDriveBiasFront", DriveBiasFront),
            ("fInitialDriveForce", h => h.InitialDriveForce),
            ("fDriveInertia", h => h.DriveInertia),
            ("fClutchChangeRateScaleUpShift", h => h.ClutchChangeRateScaleUpShift),
            ("fClutchChangeRateScaleDownShift", h => h.ClutchChangeRateScaleDownShift),
            ("fInitialDriveMaxFlatVel", MaxFlatVel),
            ("fBrakeForce", h => h.BrakeForce),
            ("fBrakeBiasFront", h => h.BrakeBiasFront / 2f),
            ("fHandBrakeForce", h => h.HandBrakeForce),
            ("fSteeringLock", h => Degrees(h.SteeringLock)),
            ("fTractionCurveMax", h => h.TractionCurveMax),
            ("fTractionCurveMin", h => h.TractionCurveMin),
            ("fTractionCurveLateral", h => Degrees(h.TractionCurveLateral)),
            ("fTractionBiasFront", h => h.TractionBiasFront / 2f),
            ("fTractionBiasFront.rear", TractionBiasFromRear),
            ("fTractionLossMult", h => h.TractionLossMultiplier),
            ("fLowSpeedTractionLossMult", h => h.LowSpeedTractionLossMultiplier),
        };

        // Memory to handling.meta units.

        public static float DragCoeff(HandlingData h) => h.InitialDragCoefficient * 10000f;

        /// <summary>km/h.</summary>
        public static float MaxFlatVel(HandlingData h) => h.InitialDriveMaxFlatVelocity * 3.6f;

        public static float Degrees(float radians) => radians * (180f / (float)Math.PI);

        /// <summary>CHandlingData offset of the rear traction bias, 2(1 − fTractionBiasFront).</summary>
        const int TractionBiasRearOffset = 0xB4;

        /// <summary>fTractionBiasFront as the rear field stores it; equals fTractionBiasFront unless the rear field was changed.</summary>
        public static float TractionBiasFromRear(HandlingData h) => 1f - ReadFloat(h, TractionBiasRearOffset) / 2f;

        public static float ReadFloat(HandlingData h, int offset)
        {
            return BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(h.MemoryAddress + offset)), 0);
        }

        /// <summary>Stored as front 2v and rear 2(1 − v), except front 0 and rear 1 for rear-wheel drive.</summary>
        public static float DriveBiasFront(HandlingData h)
        {
            float front = h.DriveBiasFront;
            if (front == 0f)
            {
                return 0f;
            }
            int bits = Marshal.ReadInt32(h.MemoryAddress + DriveBiasRearOffset);
            float rear = BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
            return rear == 0f ? 1f : front / 2f;
        }

        static readonly Dictionary<int, string> names = new Dictionary<int, string>();

        /// <summary>Collects known handling names: INI sections, vanilla-handlings.txt, and vanilla model names.</summary>
        public static void LoadNames(Config config, string dataDir)
        {
            names.Clear();
            foreach (string name in Enum.GetNames(typeof(VehicleHash)))
            {
                Add(name);
            }
            string vanilla = Path.Combine(dataDir, "vanilla-handlings.txt");
            if (File.Exists(vanilla))
            {
                foreach (string line in File.ReadAllLines(vanilla))
                {
                    Add(line.Trim());
                }
            }
            // Added last, so the user's spelling wins.
            foreach (string name in config.HandlingSections)
            {
                Add(name);
            }
        }

        static void Add(string name)
        {
            if (name.Length > 0 && !name.StartsWith(";", StringComparison.Ordinal))
            {
                names[Joaat(name)] = name.ToUpperInvariant();
            }
        }

        /// <summary>Jenkins one-at-a-time hash of the lowercase name, as the game hashes names.</summary>
        public static int Joaat(string text)
        {
            uint h = 0;
            foreach (char c in text.ToLowerInvariant())
            {
                h += (byte)c;
                h += h << 10;
                h ^= h >> 6;
            }
            h += h << 3;
            h ^= h >> 11;
            h += h << 15;
            return unchecked((int)h);
        }

        public static int NameHash(HandlingData handling)
        {
            return Marshal.ReadInt32(handling.MemoryAddress + NameHashOffset);
        }

        /// <summary>The handling's name when known, else its hash in hex.</summary>
        public static string Name(HandlingData handling)
        {
            int hash = NameHash(handling);
            return names.TryGetValue(hash, out string name) ? name : "0x" + hash.ToString("X8", CultureInfo.InvariantCulture);
        }

        /// <summary>The handling's name when known, else its hash in hex.</summary>
        public static string Name(Vehicle vehicle, HandlingData handling)
        {
            int hash = NameHash(handling);
            if (names.TryGetValue(hash, out string name))
            {
                return name;
            }
            // Add-on handlings are often named like the model's game name.
            string display = vehicle.DisplayName;
            if (!string.IsNullOrEmpty(display) && Joaat(display) == hash)
            {
                Add(display);
                return names[hash];
            }
            return "0x" + hash.ToString("X8", CultureInfo.InvariantCulture);
        }

        /// <summary>Model name for vanilla cars, else the game name from vehicles.meta.</summary>
        public static string ModelName(Vehicle vehicle)
        {
            var hash = (VehicleHash)vehicle.Model.Hash;
            return Enum.IsDefined(typeof(VehicleHash), hash) ? hash.ToString().ToUpperInvariant() : vehicle.DisplayName;
        }
    }
}
