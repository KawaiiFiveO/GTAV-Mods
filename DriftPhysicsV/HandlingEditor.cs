using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using GTA;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>
    /// Changes single handling fields in game, to check which fields reach a car already spawned.
    /// Input forms:
    ///   DriveBiasFront=0.15   a ScriptHookVDotNet HandlingData property; vectors as x,y,z
    ///   0x48=0.15             float at a CHandlingData offset
    ///   0x48:i=5              int at an offset
    ///   0x128:x=440010        hex at an offset, as handling.meta flags are written
    ///   v0x8A0=0.785          float at an offset of the vehicle (CVehicle), for this car only
    ///   wSteeringLimitMultiplier=1.25   a ScriptHookVDotNet VehicleWheel property, on the steered wheels
    ///   w0x1C0=0.785          float at an offset of each steered wheel (CWheel)
    ///   reset                 restore every field changed since the script started
    /// The script also takes several statements separated by ;, and respawn, which replaces the car.
    /// </summary>
    sealed class HandlingEditor
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // Original 4 bytes per changed (handling, offset), and original property values per (handling, property).
        readonly Dictionary<(IntPtr, int), int> rawOriginals = new Dictionary<(IntPtr, int), int>();
        // Original 4 bytes per changed vehicle offset, with the vehicle, so a deleted car is skipped on reset.
        readonly Dictionary<(IntPtr, int), (Vehicle Vehicle, int Bits)> vehicleOriginals = new Dictionary<(IntPtr, int), (Vehicle, int)>();
        readonly Dictionary<(IntPtr, string), (Vehicle Vehicle, VehicleWheel Wheel, object Value)> wheelOriginals =
            new Dictionary<(IntPtr, string), (Vehicle, VehicleWheel, object)>();
        readonly Dictionary<(IntPtr, string), (HandlingData Handling, object Value)> propertyOriginals =
            new Dictionary<(IntPtr, string), (HandlingData, object)>();

        public string Last = "";

        /// <summary>Applies one input line to the handling; returns a message for the player.</summary>
        public string Apply(Vehicle vehicle, HandlingData handling, string input)
        {
            input = (input ?? "").Trim();
            if (input.Length == 0)
            {
                return null;
            }
            if (input.Equals("reset", StringComparison.OrdinalIgnoreCase))
            {
                return Reset();
            }

            int eq = input.IndexOf('=');
            if (eq <= 0)
            {
                return "Expected Field=value";
            }
            string field = input.Substring(0, eq).Trim();
            string value = input.Substring(eq + 1).Trim();

            if (field.StartsWith("v0x", StringComparison.OrdinalIgnoreCase))
            {
                return ApplyVehicle(vehicle, field.Substring(1), value);
            }
            if (field.Length > 1 && (field[0] == 'w' || field[0] == 'W'))
            {
                return ApplyWheels(vehicle, field.Substring(1), value);
            }
            return field.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? ApplyRaw(handling, field, value)
                : ApplyProperty(handling, field, value);
        }

        string ApplyProperty(HandlingData handling, string field, string value)
        {
            PropertyInfo p = typeof(HandlingData).GetProperty(field, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (p == null || !p.CanWrite)
            {
                return "No writable HandlingData property " + field;
            }

            object parsed;
            try
            {
                if (p.PropertyType == typeof(Vector3))
                {
                    string[] parts = value.Split(',');
                    parsed = new Vector3(F(parts[0]), F(parts[1]), F(parts[2]));
                }
                else
                {
                    parsed = Convert.ChangeType(value, p.PropertyType, Inv);
                }
            }
            catch (Exception)
            {
                return "Can't read " + value + " as " + p.PropertyType.Name;
            }

            object old = p.GetValue(handling);
            var key = (handling.MemoryAddress, p.Name);
            if (!propertyOriginals.ContainsKey(key))
            {
                propertyOriginals[key] = (handling, old);
            }
            p.SetValue(handling, parsed);
            return p.Name + ": " + Show(old) + " -> " + Show(p.GetValue(handling));
        }

        string ApplyRaw(HandlingData handling, string field, string value)
        {
            char type = 'f';
            int colon = field.IndexOf(':');
            if (colon > 0)
            {
                type = char.ToLowerInvariant(field[colon + 1]);
                field = field.Substring(0, colon);
            }
            if (!int.TryParse(field.Substring(2), NumberStyles.HexNumber, Inv, out int offset)
                || offset < 0x10 || offset > HandlingDump.MainSize - 4 || offset % 4 != 0)
            {
                return "Offset must be a multiple of 4 from 0x10 to 0x" + (HandlingDump.MainSize - 4).ToString("X", CultureInfo.InvariantCulture);
            }

            int bits;
            switch (type)
            {
                case 'f' when float.TryParse(value, NumberStyles.Float, Inv, out float f):
                    bits = BitConverter.ToInt32(BitConverter.GetBytes(f), 0);
                    break;
                case 'i' when int.TryParse(value, NumberStyles.Integer, Inv, out int i):
                    bits = i;
                    break;
                case 'x' when uint.TryParse(value, NumberStyles.HexNumber, Inv, out uint x):
                    bits = unchecked((int)x);
                    break;
                default:
                    return "Can't read " + value + " as " + type;
            }

            IntPtr address = handling.MemoryAddress + offset;
            int old = Marshal.ReadInt32(address);
            var key = (handling.MemoryAddress, offset);
            if (!rawOriginals.ContainsKey(key))
            {
                rawOriginals[key] = old;
            }
            Marshal.WriteInt32(address, bits);
            return "0x" + offset.ToString("X", CultureInfo.InvariantCulture) + ": " + Raw(old, type) + " -> " + Raw(bits, type);
        }

        string ApplyVehicle(Vehicle vehicle, string field, string value)
        {
            if (!int.TryParse(field.Substring(2), NumberStyles.HexNumber, Inv, out int offset)
                || offset < 0x10 || offset > HandlingDump.VehicleScanSize - 4 || offset % 4 != 0)
            {
                return "Vehicle offset must be a multiple of 4 from 0x10 to 0x" + (HandlingDump.VehicleScanSize - 4).ToString("X", CultureInfo.InvariantCulture);
            }
            if (!float.TryParse(value, NumberStyles.Float, Inv, out float f))
            {
                return "Can't read " + value + " as f";
            }
            IntPtr address = vehicle.MemoryAddress + offset;
            int old = Marshal.ReadInt32(address);
            var key = (vehicle.MemoryAddress, offset);
            if (!vehicleOriginals.ContainsKey(key))
            {
                vehicleOriginals[key] = (vehicle, old);
            }
            int bits = BitConverter.ToInt32(BitConverter.GetBytes(f), 0);
            Marshal.WriteInt32(address, bits);
            return "v0x" + offset.ToString("X", CultureInfo.InvariantCulture) + ": " + Raw(old, 'f') + " -> " + Raw(bits, 'f');
        }

        string ApplyWheels(Vehicle vehicle, string field, string value)
        {
            bool raw = field.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            int offset = 0;
            PropertyInfo p = null;
            if (raw)
            {
                if (!int.TryParse(field.Substring(2), NumberStyles.HexNumber, Inv, out offset)
                    || offset < 0 || offset > HandlingDump.WheelScanSize - 4 || offset % 4 != 0)
                {
                    return "Wheel offset must be a multiple of 4 up to 0x" + (HandlingDump.WheelScanSize - 4).ToString("X", CultureInfo.InvariantCulture);
                }
            }
            else
            {
                p = typeof(VehicleWheel).GetProperty(field, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (p == null || !p.CanWrite)
                {
                    return "No writable VehicleWheel property " + field;
                }
            }
            if (!float.TryParse(value, NumberStyles.Float, Inv, out float f) && (p == null || p.PropertyType != typeof(bool)))
            {
                return "Can't read " + value;
            }

            var changes = new List<string>();
            foreach (VehicleWheel wheel in vehicle.Wheels.GetAllWheels())
            {
                if (!wheel.IsSteeringWheel)
                {
                    continue;
                }
                string name = raw ? "0x" + offset.ToString("X", CultureInfo.InvariantCulture) : p.Name;
                var key = (wheel.MemoryAddress, name);
                if (raw)
                {
                    IntPtr address = wheel.MemoryAddress + offset;
                    float old = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(address)), 0);
                    if (!wheelOriginals.ContainsKey(key))
                    {
                        wheelOriginals[key] = (vehicle, wheel, old);
                    }
                    Marshal.WriteInt32(address, BitConverter.ToInt32(BitConverter.GetBytes(f), 0));
                    changes.Add(wheel.BoneId + " " + old.ToString("G6", Inv));
                }
                else
                {
                    object old = p.GetValue(wheel);
                    if (!wheelOriginals.ContainsKey(key))
                    {
                        wheelOriginals[key] = (vehicle, wheel, old);
                    }
                    p.SetValue(wheel, Convert.ChangeType(value, p.PropertyType, Inv));
                    changes.Add(wheel.BoneId + " " + Show(old));
                }
            }
            return changes.Count == 0
                ? "No steered wheels"
                : "w" + field + " -> " + value + " (was " + string.Join(", ", changes) + ")";
        }

        string Reset()
        {
            foreach (var entry in wheelOriginals)
            {
                (Vehicle v, VehicleWheel wheel, object old) = entry.Value;
                if (!v.Exists() || wheel.MemoryAddress != entry.Key.Item1)
                {
                    continue;
                }
                if (entry.Key.Item2.StartsWith("0x", StringComparison.Ordinal))
                {
                    int offset = int.Parse(entry.Key.Item2.Substring(2), NumberStyles.HexNumber, Inv);
                    Marshal.WriteInt32(entry.Key.Item1 + offset, BitConverter.ToInt32(BitConverter.GetBytes((float)old), 0));
                }
                else
                {
                    typeof(VehicleWheel).GetProperty(entry.Key.Item2).SetValue(wheel, old);
                }
            }
            int wheelCount = wheelOriginals.Count;
            wheelOriginals.Clear();
            foreach (var entry in vehicleOriginals)
            {
                Vehicle v = entry.Value.Vehicle;
                if (v.Exists() && v.MemoryAddress == entry.Key.Item1)
                {
                    Marshal.WriteInt32(entry.Key.Item1 + entry.Key.Item2, entry.Value.Bits);
                }
            }
            int count = propertyOriginals.Count + rawOriginals.Count + vehicleOriginals.Count + wheelCount;
            vehicleOriginals.Clear();
            foreach (var entry in rawOriginals)
            {
                Marshal.WriteInt32(entry.Key.Item1 + entry.Key.Item2, entry.Value);
            }
            foreach (var entry in propertyOriginals)
            {
                typeof(HandlingData).GetProperty(entry.Key.Item2).SetValue(entry.Value.Handling, entry.Value.Value);
            }
            rawOriginals.Clear();
            propertyOriginals.Clear();
            return "Restored " + count + " handling field" + (count == 1 ? "" : "s");
        }

        static float F(string s) => float.Parse(s.Trim(), NumberStyles.Float, Inv);

        static string Show(object value)
        {
            return value is Vector3 v
                ? string.Format(Inv, "{0:G5},{1:G5},{2:G5}", v.X, v.Y, v.Z)
                : Convert.ToString(value, Inv);
        }

        static string Raw(int bits, char type)
        {
            switch (type)
            {
                case 'i': return bits.ToString(Inv);
                case 'x': return bits.ToString("X", CultureInfo.InvariantCulture);
                default: return BitConverter.ToSingle(BitConverter.GetBytes(bits), 0).ToString("G6", Inv);
            }
        }
    }
}
