// Replay files: takes saved to and loaded from scripts/DriftPhysics/replays/. Milestone 6 of
// references/car-camera-plan.md.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>A replay file in the list: its path, and from its header, the take's length and car.</summary>
    sealed class ReplayFileInfo
    {
        public string Path, Name, Car;
        public float Length;

        /// <summary>As the menu shows it.</summary>
        public override string ToString() => $"{Name}  {Length:0.0} s  {Car}";
    }

    /// <summary>
    /// Takes as binary files: a header with a tag, the format version, the frame count, the take's length, and the look of
    /// the car it was recorded in; then the frames.
    /// </summary>
    static class ReplayFiles
    {
        const string Extension = ".dpvreplay";
        const uint Tag = 0x52565044; // "DPVR"
        public const int Version = 2;
        /// <summary>Bytes of a frame in version 1; version 2 adds its gear.</summary>
        const int FrameSize = 77;
        /// <summary>Names of Windows devices, which no file can have, with any extension.</summary>
        static readonly Regex Reserved = new Regex(@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(COM|LPT)[0-9¹²³]) *(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        /// <summary>Files the menu lists, newest first.</summary>
        public const int Listed = 20;

        /// <summary>Name of a file saved now, with no name given: the date and time.</summary>
        public static string DefaultName() => DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture);

        /// <summary>
        /// Saves a take under name, cleaned of characters a file name can't have, or the date and time when none is left or
        /// Windows reserves the name; a number is added when the name is taken. Returns the file's name without its extension.
        /// </summary>
        public static string Save(string dir, string name, List<ReplayFrame> take, VehicleLook look)
        {
            Directory.CreateDirectory(dir);
            name = new string((name ?? "").Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray()).Trim().TrimEnd('.');
            if (name.Length == 0 || Reserved.IsMatch(name))
            {
                name = DefaultName();
            }
            string path = Path.Combine(dir, name + Extension);
            for (int n = 2; File.Exists(path); n++)
            {
                path = Path.Combine(dir, $"{name} {n}{Extension}");
            }
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write(Tag);
                w.Write(Version);
                w.Write(take.Count);
                w.Write(take[take.Count - 1].Time);
                w.Write(look != null);
                look?.Write(w);
                foreach (ReplayFrame f in take)
                {
                    w.Write(f.Time);
                    Write(w, f.Position);
                    Write(w, f.Velocity);
                    w.Write(f.Rotation.X); w.Write(f.Rotation.Y); w.Write(f.Rotation.Z); w.Write(f.Rotation.W);
                    Write(w, f.Spin);
                    w.Write(f.Steer); w.Write(f.Throttle); w.Write(f.Brake); w.Write(f.SteerAngle); w.Write(f.NitroLevel);
                    w.Write((byte)((f.Handbrake ? 1 : 0) | (f.Nitro ? 2 : 0)));
                    w.Write((sbyte)f.Gear);
                }
            }
            return Path.GetFileNameWithoutExtension(path);
        }

        /// <summary>The newest files, by the time they were written, with their headers; unreadable ones are left out.</summary>
        public static List<ReplayFileInfo> List(string dir)
        {
            var list = new List<ReplayFileInfo>();
            if (!Directory.Exists(dir))
            {
                return list;
            }
            foreach (FileInfo file in new DirectoryInfo(dir).GetFiles("*" + Extension).OrderByDescending(f => f.LastWriteTimeUtc))
            {
                try
                {
                    using (var r = new BinaryReader(file.OpenRead()))
                    {
                        ReadHeader(r, out _, out float length, out VehicleLook look);
                        list.Add(new ReplayFileInfo
                        {
                            Path = file.FullName,
                            Name = Path.GetFileNameWithoutExtension(file.Name),
                            Length = length,
                            Car = look?.Name ?? "",
                        });
                    }
                }
                catch (Exception)
                {
                    continue;
                }
                if (list.Count == Listed)
                {
                    break;
                }
            }
            return list;
        }

        /// <summary>
        /// Loads a take; throws InvalidDataException with a message for the player when the file isn't a take, and
        /// EndOfStreamException when it is cut short.
        /// </summary>
        public static List<ReplayFrame> Load(string path, out VehicleLook look)
        {
            using (var r = new BinaryReader(File.OpenRead(path)))
            {
                int version, count;
                try
                {
                    version = ReadHeader(r, out count, out _, out look);
                }
                catch (Exception e) when (e is FormatException || e is OutOfMemoryException || e is ArgumentException)
                {
                    // BinaryReader.ReadString throws these for a damaged length.
                    throw new InvalidDataException("the file is damaged.", e);
                }
                if (count < 0)
                {
                    throw new InvalidDataException("the file is damaged.");
                }
                if (count > (r.BaseStream.Length - r.BaseStream.Position) / (version >= 2 ? FrameSize + 1 : FrameSize))
                {
                    throw new EndOfStreamException();
                }
                var take = new List<ReplayFrame>(count);
                for (int i = 0; i < count; i++)
                {
                    var f = new ReplayFrame
                    {
                        Time = r.ReadSingle(),
                        Position = ReadVector(r),
                        Velocity = ReadVector(r),
                        Rotation = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
                        Spin = ReadVector(r),
                        Steer = r.ReadSingle(),
                        Throttle = r.ReadSingle(),
                        Brake = r.ReadSingle(),
                        SteerAngle = r.ReadSingle(),
                        NitroLevel = r.ReadSingle(),
                    };
                    byte flags = r.ReadByte();
                    f.Handbrake = (flags & 1) != 0;
                    f.Nitro = (flags & 2) != 0;
                    f.Gear = version >= 2 ? r.ReadSByte() : -1;
                    take.Add(f);
                }
                if (take.Count < 2)
                {
                    throw new InvalidDataException("the file has no take.");
                }
                return take;
            }
        }

        /// <summary>Reads the header; returns the format version.</summary>
        static int ReadHeader(BinaryReader r, out int count, out float length, out VehicleLook look)
        {
            if (r.ReadUInt32() != Tag)
            {
                throw new InvalidDataException("not a replay file.");
            }
            int version = r.ReadInt32();
            if (version > Version)
            {
                throw new InvalidDataException("the file is from a newer DriftPhysicsV.");
            }
            count = r.ReadInt32();
            length = r.ReadSingle();
            look = r.ReadBoolean() ? VehicleLook.Read(r) : null;
            return version;
        }

        static void Write(BinaryWriter w, Vector3 v)
        {
            w.Write(v.X); w.Write(v.Y); w.Write(v.Z);
        }

        static Vector3 ReadVector(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
    }
}
