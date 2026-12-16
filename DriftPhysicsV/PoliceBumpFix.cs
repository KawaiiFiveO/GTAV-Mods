using System;
using System.Diagnostics;
using System.Linq;

namespace DriftPhysics
{
    /// <summary>
    /// Keeps police from turning the player's front wheels when they bump the car, by blanking the game's two
    /// instructions that do it. The bump itself still pushes the car.
    /// </summary>
    sealed class PoliceBumpFix
    {
        const int ChunkSize = 0x10000, PageSize = 0x1000;
        const byte Nop = 0x90;

        /// <summary>In-game toggle.</summary>
        public bool On = true;
        bool enabled = true;

        bool searched;
        FloatStore[] stores;
        byte[][] originals;
        string report = "not searched";

        /// <summary>The instructions are blanked.</summary>
        public bool Active { get; private set; }
        /// <summary>Not found in this game version, or not writable.</summary>
        public bool Unsupported => searched && stores == null;

        public void Load(IniFile ini)
        {
            enabled = ini.GetValue("PoliceBumpFix", "Enabled", true);
        }

        /// <summary>Each frame; allowed is false in Vanilla mode.</summary>
        public void Update(bool allowed)
        {
            bool wanted = On && enabled && allowed;
            if (wanted && !searched)
            {
                Search();
            }
            if (wanted == Active || stores == null)
            {
                return;
            }
            if (wanted)
            {
                Apply();
            }
            else
            {
                Restore();
            }
        }

        /// <summary>Puts the game's instructions back.</summary>
        public void Restore()
        {
            if (!Active)
            {
                return;
            }
            for (int i = 0; i < stores.Length; i++)
            {
                Memory.TryWriteCode((IntPtr)stores[i].Address, originals[i]);
            }
            Active = false;
        }

        void Apply()
        {
            Active = true;
            foreach (FloatStore store in stores)
            {
                if (!Memory.TryWriteCode((IntPtr)store.Address, Enumerable.Repeat(Nop, store.Length).ToArray()))
                {
                    Restore();
                    stores = null;
                    report += ", not writable";
                    return;
                }
            }
        }

        void Search()
        {
            searched = true;
            Stopwatch time = Stopwatch.StartNew();
            var matches = new PoliceBumpCode.Matches();
            long end = Memory.ModuleEnd;
            for (long at = Memory.ModuleBase; at < end; at += ChunkSize)
            {
                // Chunks overlap, for code across their boundary.
                int size = (int)Math.Min(ChunkSize + PoliceBumpCode.MaxLength, end - at);
                PoliceBumpCode.Scan(Read(at, size), Math.Min(ChunkSize, size), at, matches);
            }
            FloatStore[] found = PoliceBumpCode.Pair(matches);
            report = $"matches {matches.Counts}, {time.ElapsedMilliseconds} ms";
            if (found == null)
            {
                return;
            }
            originals = Array.ConvertAll(found, s => Memory.TryRead((IntPtr)s.Address, s.Length));
            if (originals.Contains(null))
            {
                return;
            }
            stores = found;
            report += string.Concat(found.Select(s => $", +{s.Address - Memory.ModuleBase:X} to {s.Offset:X}"));
        }

        /// <summary>Copies size bytes of the game's image; pages that can't be read are 0.</summary>
        static byte[] Read(long address, int size)
        {
            byte[] all = Memory.TryRead((IntPtr)address, size);
            if (all != null)
            {
                return all;
            }
            all = new byte[size];
            for (int at = 0; at < size; at += PageSize)
            {
                int length = Math.Min(PageSize, size - at);
                Memory.TryRead((IntPtr)(address + at), length)?.CopyTo(all, at);
            }
            return all;
        }

        /// <summary>State, matches by edition, search time, and each instruction's address and vehicle offset, for the Debug menu.</summary>
        public string Report() => (Active ? "active" : Unsupported ? "not supported" : "inactive") + ": " + report;
    }
}
