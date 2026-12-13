using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>
    /// Writes a car's CHandlingData block, and its sub-handling blocks, to a text file for tools/handling_dump.py.
    /// </summary>
    static class HandlingDump
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Bytes dumped from CHandlingData; more than the struct, so its end is visible.</summary>
        public const int MainSize = 0x200;
        /// <summary>Bytes dumped from each sub-handling object (CCarHandlingData and others).</summary>
        public const int SubSize = 0x100;
        /// <summary>Bytes of the vehicle (CVehicle) searched for copies of handling values.</summary>
        public const int VehicleScanSize = 0x4000;
        /// <summary>Bytes of each wheel (CWheel) searched for copies of handling values.</summary>
        public const int WheelScanSize = 0x400;
        /// <summary>CHandlingData offset of the SubHandlingData atArray in build 3725.</summary>
        public const int SubHandlingOffset = 0x158;

        /// <summary>Writes the dump; lockCopies lists vehicle offsets that hold the handling's steering lock.</summary>
        public static string Write(VehicleState s, string dumpDir, out string lockCopies)
        {
            HandlingData h = s.Handling;
            IntPtr address = h.MemoryAddress;
            var sb = new StringBuilder();

            sb.AppendLine("# DriftPhysicsV handling dump. Read with tools/handling_dump.py.");
            sb.AppendLine("game_version = " + Game.FileVersion);
            sb.AppendLine("model = " + s.ModelName);
            sb.AppendLine("model_hash = 0x" + s.Vehicle.Model.Hash.ToString("X8", CultureInfo.InvariantCulture));
            sb.AppendLine("handling = " + s.HandlingName);
            sb.AppendLine("handling_hash = 0x" + HandlingInfo.NameHash(h).ToString("X8", CultureInfo.InvariantCulture) + " (offset 0x" + HandlingInfo.NameHashOffset.ToString("X", CultureInfo.InvariantCulture) + ")");
            sb.AppendLine("address = 0x" + address.ToInt64().ToString("X", CultureInfo.InvariantCulture));
            sb.AppendLine("module_base = 0x" + Memory.ModuleBase.ToString("X", CultureInfo.InvariantCulture));
            sb.AppendLine();

            // What ScriptHookVDotNet reads, for comparing its units with handling.meta.
            sb.AppendLine("[api]");
            foreach (PropertyInfo p in typeof(HandlingData).GetProperties())
            {
                Type type = p.PropertyType;
                if (p.GetIndexParameters().Length > 0 || p.Name == "MemoryAddress"
                    || !(type == typeof(float) || type == typeof(int) || type == typeof(Vector3)))
                {
                    continue;
                }
                object value = p.GetValue(h);
                string text = value is Vector3 v
                    ? string.Format(Inv, "{0:R},{1:R},{2:R}", v.X, v.Y, v.Z)
                    : Convert.ToString(value, Inv);
                sb.AppendLine(p.Name + " = " + text);
            }
            sb.AppendLine();

            AppendBlock(sb, "main", address, MainSize, null);

            // Copies of the steering lock in the vehicle, which the game takes when the car spawns.
            float lockRad = h.SteeringLock;
            sb.AppendLine("[vehicle address=0x" + s.Vehicle.MemoryAddress.ToInt64().ToString("X", CultureInfo.InvariantCulture) + "]");
            foreach (PropertyInfo p in typeof(Vehicle).GetProperties())
            {
                if (p.PropertyType != typeof(float) || p.GetIndexParameters().Length > 0)
                {
                    continue;
                }
                try
                {
                    sb.AppendLine(p.Name + " = " + ((float)p.GetValue(s.Vehicle)).ToString("R", Inv));
                }
                catch (Exception)
                {
                    sb.AppendLine(p.Name + " = ?");
                }
            }
            sb.AppendLine("top_speed_limit = " + VehicleState.ReadTopSpeedLimit(s.Vehicle).ToString("R", Inv) + " m/s");
            sb.AppendLine("estimated_max_speed = "
                + Function.Call<float>(Hash.GET_VEHICLE_ESTIMATED_MAX_SPEED, s.Vehicle).ToString("R", Inv) + " m/s");
            var copies = new List<string>();
            AppendMatches(sb, copies, s.Vehicle.MemoryAddress, VehicleScanSize, "v", "steering_lock_rad", lockRad);
            AppendMatches(sb, copies, s.Vehicle.MemoryAddress, VehicleScanSize, "v", "steering_lock_deg", lockRad / MathUtil.Rad);
            AppendMatches(sb, copies, s.Vehicle.MemoryAddress, VehicleScanSize, "v", "steering_lock_inverse", 1f / lockRad);
            sb.AppendLine();

            // The wheels, which may keep their own steering limit from spawn.
            foreach (VehicleWheel wheel in s.Vehicle.Wheels.GetAllWheels())
            {
                sb.AppendLine("[wheel index=" + wheel.ScriptIndex + " bone=" + wheel.BoneId + " address=0x" + wheel.MemoryAddress.ToInt64().ToString("X", CultureInfo.InvariantCulture)
                    + " steering=" + wheel.IsSteeringWheel + " driving=" + wheel.IsDrivingWheel + "]");
                sb.AppendLine("SteeringLimitMultiplier = " + wheel.SteeringLimitMultiplier.ToString("R", Inv));
                if (wheel.IsSteeringWheel)
                {
                    string prefix = wheel.BoneId.ToString().Replace("Wheel", "").Replace("Left", "L").Replace("Right", "R").Replace("Front", "F").Replace("Rear", "R") + ":w";
                    AppendMatches(sb, copies, wheel.MemoryAddress, WheelScanSize, prefix, "steering_lock_rad", lockRad);
                    AppendMatches(sb, copies, wheel.MemoryAddress, WheelScanSize, prefix, "steering_lock_deg", lockRad / MathUtil.Rad);
                    AppendMatches(sb, copies, wheel.MemoryAddress, WheelScanSize, prefix, "steering_lock_inverse", 1f / lockRad);
                }
                sb.AppendLine();
            }
            lockCopies = copies.Count == 0 ? "none" : string.Join(", ", copies);

            // Raw vehicle and steered-wheel memory, for comparing dumps of cars spawned with different handling.
            AppendBlock(sb, "vehicle", s.Vehicle.MemoryAddress, VehicleScanSize, null);
            foreach (VehicleWheel wheel in s.Vehicle.Wheels.GetAllWheels())
            {
                if (wheel.IsSteeringWheel)
                {
                    AppendBlock(sb, "wheel_" + wheel.BoneId, wheel.MemoryAddress, WheelScanSize, null);
                }
            }

            // SubHandlingData is an atArray (pointer, u16 count, u16 capacity) inside CHandlingData.
            int arrayOffset = FindSubHandlingArray(address, out IntPtr items, out int count);
            if (arrayOffset < 0)
            {
                sb.AppendLine("# SubHandlingData array not found.");
            }
            else
            {
                sb.AppendLine("# SubHandlingData array at main+0x" + arrayOffset.ToString("X", CultureInfo.InvariantCulture) + ", " + count + " slots");
                for (int i = 0; i < count; i++)
                {
                    Memory.TryReadPointer(items + i * 8, out IntPtr sub);
                    if (sub == IntPtr.Zero)
                    {
                        sb.AppendLine("[block sub" + i + " null]");
                        sb.AppendLine();
                        continue;
                    }
                    Memory.TryReadPointer(sub, out IntPtr vtable);
                    string extra = "vtable_rva=0x" + (vtable.ToInt64() - Memory.ModuleBase).ToString("X", CultureInfo.InvariantCulture);
                    AppendBlock(sb, "sub" + i, sub, SubSize, extra);
                }
            }

            Directory.CreateDirectory(dumpDir);
            string file = Safe(s.HandlingName) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", Inv) + ".txt";
            string path = Path.Combine(dumpDir, file);
            File.WriteAllText(path, sb.ToString());
            return path;
        }

        /// <summary>Lists offsets in size bytes at address whose float is within 1e-4 of value; adds them to copies.</summary>
        static void AppendMatches(StringBuilder sb, List<string> copies, IntPtr address, int size, string prefix, string name, float value)
        {
            var found = new List<string>();
            byte[][] lines = Memory.ReadLines(address, size);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i] == null)
                {
                    continue;
                }
                for (int j = 0; j < 16; j += 4)
                {
                    float f = BitConverter.ToSingle(lines[i], j);
                    if (Math.Abs(f - value) < 1e-4f)
                    {
                        found.Add(prefix + "0x" + (i * 16 + j).ToString("X", CultureInfo.InvariantCulture));
                    }
                }
            }
            sb.AppendLine(name + " = " + value.ToString("R", Inv) + " at " + (found.Count == 0 ? "none" : string.Join(", ", found)));
            if (found.Count > 0)
            {
                copies.Add(name.Replace("steering_", "") + " " + string.Join(" ", found));
            }
        }

        static void AppendBlock(StringBuilder sb, string name, IntPtr address, int size, string extra)
        {
            sb.Append("[block ").Append(name)
              .Append(" address=0x").Append(address.ToInt64().ToString("X", CultureInfo.InvariantCulture))
              .Append(" size=0x").Append(size.ToString("X", CultureInfo.InvariantCulture));
            if (extra != null)
            {
                sb.Append(' ').Append(extra);
            }
            sb.AppendLine("]");

            byte[][] lines = Memory.ReadLines(address, size);
            for (int i = 0; i < lines.Length; i++)
            {
                sb.Append((i * 16).ToString("X4", CultureInfo.InvariantCulture)).Append(':');
                for (int j = 0; j < 16; j++)
                {
                    sb.Append(' ').Append(lines[i] == null ? "??" : lines[i][j].ToString("X2", CultureInfo.InvariantCulture));
                }
                sb.AppendLine();
            }
            sb.AppendLine();
        }

        /// <summary>
        /// Finds the SubHandlingData atArray: at its known offset, else by shape, a pointer to 1 to 8 slots, each
        /// null or an object whose first qword is a vtable in the game executable, at least one not null.
        /// Returns its offset in CHandlingData, or -1.
        /// </summary>
        static int FindSubHandlingArray(IntPtr handling, out IntPtr items, out int count)
        {
            items = IntPtr.Zero;
            count = 0;
            byte[] block = Memory.TryRead(handling, MainSize);
            if (block == null)
            {
                return -1;
            }

            // Known offset: any readable array of 1 to 8 slots, all null included.
            {
                var ptr = (IntPtr)BitConverter.ToInt64(block, SubHandlingOffset);
                int n = BitConverter.ToUInt16(block, SubHandlingOffset + 8);
                int capacity = BitConverter.ToUInt16(block, SubHandlingOffset + 10);
                if (n >= 1 && n <= 8 && capacity >= n && Memory.TryRead(ptr, n * 8) != null)
                {
                    items = ptr;
                    count = n;
                    return SubHandlingOffset;
                }
            }

            // Elsewhere, by shape, for other game builds.
            for (int off = 0x10; off + 12 <= block.Length; off += 8)
            {
                var ptr = (IntPtr)BitConverter.ToInt64(block, off);
                int n = BitConverter.ToUInt16(block, off + 8);
                int capacity = BitConverter.ToUInt16(block, off + 10);
                if (ptr == IntPtr.Zero || n < 1 || n > 8 || capacity < n || capacity > 16)
                {
                    continue;
                }
                byte[] slots = Memory.TryRead(ptr, n * 8);
                if (slots == null)
                {
                    continue;
                }
                int objects = 0;
                bool valid = true;
                for (int i = 0; i < n && valid; i++)
                {
                    var sub = (IntPtr)BitConverter.ToInt64(slots, i * 8);
                    if (sub == IntPtr.Zero)
                    {
                        continue;
                    }
                    valid = Memory.TryReadPointer(sub, out IntPtr vtable) && Memory.IsInModule(vtable);
                    objects++;
                }
                if (valid && objects > 0)
                {
                    items = ptr;
                    count = n;
                    return off;
                }
            }
            return -1;
        }

        static string Safe(string name)
        {
            var sb = new StringBuilder();
            foreach (char c in name)
            {
                sb.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
            }
            return sb.ToString();
        }
    }
}
