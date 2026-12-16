using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DriftPhysics
{
    /// <summary>A movss instruction that stores a float in a vehicle's memory.</summary>
    struct FloatStore
    {
        public long Address;
        public int Length;
        /// <summary>Register with the vehicle's address, 0 to 15, and the float's offset from it.</summary>
        public int Register, Offset;
    }

    /// <summary>
    /// Finds the game's two instructions that turn the player's front wheels when police bump the car: they store a
    /// steering bias and how long it lasts, in neighboring floats of the vehicle.
    /// </summary>
    static class PoliceBumpCode
    {
        /// <summary>One edition's code around each instruction: the first at its start, the second at SecondAt.</summary>
        sealed class Edition
        {
            public short[] First, Second;
            public int SecondAt;
        }

        static readonly Edition[] Editions =
        {
            // Legacy
            new Edition
            {
                First = Parse("F3 0F 11 ?? ?? ?? 00 00 45 ?? ?? 74 ?? E8 ?? ?? ?? ?? 84"),
                Second = Parse("EB 08 F3 0F 59 35 ?? ?? ?? 00 F3 0F 11 ?? ?? ?? 00 00"), SecondAt = 10,
            },
            // Enhanced
            new Edition
            {
                First = Parse("F3 41 0F 11 8D ?? ?? 00 00 80"),
                Second = Parse("F3 41 0F 11 B5 ?? ?? 00 00 F3"),
            },
        };

        /// <summary>Longest code searched for, in bytes.</summary>
        public static readonly int MaxLength = Editions.Max(e => Math.Max(e.First.Length, e.Second.Length));

        /// <summary>Farthest the two instructions can be apart, in bytes.</summary>
        const int MaxApart = 0x1000;

        /// <summary>Matches found so far, by edition.</summary>
        public sealed class Matches
        {
            internal readonly List<FloatStore>[] First = Editions.Select(_ => new List<FloatStore>()).ToArray();
            internal readonly List<FloatStore>[] Second = Editions.Select(_ => new List<FloatStore>()).ToArray();

            public string Counts => string.Join(", ", Editions.Select((_, i) => First[i].Count + "/" + Second[i].Count));
        }

        /// <summary>Adds the matches that start in the first count bytes of code, which is at address in the game.</summary>
        public static void Scan(byte[] code, int count, long address, Matches matches)
        {
            for (int i = 0; i < count; i++)
            {
                if (code[i] != 0xF3 && code[i] != 0xEB)
                {
                    continue;
                }
                for (int e = 0; e < Editions.Length; e++)
                {
                    Edition edition = Editions[e];
                    Add(code, i, edition.First, 0, address, matches.First[e]);
                    Add(code, i, edition.Second, edition.SecondAt, address, matches.Second[e]);
                }
            }
        }

        /// <summary>
        /// The one pair of matches that are near each other and store neighboring floats of the same vehicle; null with
        /// none, or more than one.
        /// </summary>
        public static FloatStore[] Pair(Matches matches)
        {
            FloatStore[] found = null;
            for (int e = 0; e < Editions.Length; e++)
            {
                foreach (FloatStore a in matches.First[e])
                {
                    foreach (FloatStore b in matches.Second[e])
                    {
                        if (a.Register != b.Register || Math.Abs(a.Offset - b.Offset) != sizeof(float) || Math.Abs(a.Address - b.Address) > MaxApart)
                        {
                            continue;
                        }
                        if (found != null)
                        {
                            return null;
                        }
                        found = new[] { a, b };
                    }
                }
            }
            return found;
        }

        static void Add(byte[] code, int at, short[] pattern, int storeAt, long address, List<FloatStore> found)
        {
            if (at + pattern.Length > code.Length)
            {
                return;
            }
            for (int k = 0; k < pattern.Length; k++)
            {
                if (pattern[k] >= 0 && pattern[k] != code[at + k])
                {
                    return;
                }
            }
            if (TryDecode(code, at + storeAt, out FloatStore store))
            {
                store.Address = address + at + storeAt;
                found.Add(store);
            }
        }

        /// <summary>Reads a movss [register + 32-bit offset], xmm instruction; false for any other.</summary>
        static bool TryDecode(byte[] code, int at, out FloatStore store)
        {
            store = default;
            int i = at + 1;
            bool rex = (code[i] & 0xF0) == 0x40;
            int high = rex && (code[i] & 1) != 0 ? 8 : 0;
            if (rex)
            {
                i++;
            }
            byte modRm = code[i + 2];
            // Mode 2 has a 32-bit offset; register 4 stands for an extra address byte.
            if (code[at] != 0xF3 || code[i] != 0x0F || code[i + 1] != 0x11 || modRm >> 6 != 2 || (modRm & 7) == 4)
            {
                return false;
            }
            store.Register = (modRm & 7) + high;
            store.Offset = BitConverter.ToInt32(code, i + 3);
            store.Length = i + 7 - at;
            return true;
        }

        /// <summary>Hex bytes separated by spaces; ?? is any byte, -1 in the result.</summary>
        static short[] Parse(string pattern)
        {
            return pattern.Split(' ').Select(b => b == "??" ? (short)-1 : short.Parse(b, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
        }
    }
}
