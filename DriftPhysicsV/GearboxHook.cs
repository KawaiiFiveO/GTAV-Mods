using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace DriftPhysics
{
    /// <summary>
    /// Stops the game's gearbox from shifting one car, by sending its blocked-shift checks through stubs that answer blocked
    /// for that car. Other cars shift as before.
    /// </summary>
    sealed class GearboxHook
    {
        bool searched;
        GearSite[] sites;
        byte[][] originals, hooks;
        IntPtr stub;
        string report = "not searched";

        /// <summary>The checks go through the stubs.</summary>
        public bool Active { get; private set; }
        /// <summary>Not found in this game version, or not writable.</summary>
        public bool Unsupported => searched && sites == null;

        /// <summary>Finds the checks, once; false when they're not found.</summary>
        public bool Prepare()
        {
            if (!searched)
            {
                Search();
            }
            return sites != null;
        }

        /// <summary>Each frame: hooks the checks while wanted, with car's shifts blocked; car is zero for none.</summary>
        public void Update(bool wanted, IntPtr car)
        {
            if (wanted && !Prepare())
            {
                return;
            }
            if (wanted && !Active)
            {
                Apply();
            }
            else if (!wanted)
            {
                Restore();
            }
            if (Active)
            {
                Marshal.WriteInt64(stub + GearboxCode.StubCarAt, car.ToInt64());
            }
        }

        /// <summary>Puts the game's code back.</summary>
        public void Restore()
        {
            if (!Active)
            {
                return;
            }
            Marshal.WriteInt64(stub + GearboxCode.StubCarAt, 0);
            for (int i = 0; i < sites.Length; i++)
            {
                Memory.TryWriteCode((IntPtr)sites[i].Address, originals[i]);
            }
            Active = false;
        }

        void Apply()
        {
            Active = true;
            for (int i = 0; i < sites.Length; i++)
            {
                if (!Memory.TryWriteCode((IntPtr)sites[i].Address, hooks[i]))
                {
                    Restore();
                    sites = null;
                    report += ", not writable";
                    return;
                }
            }
        }

        void Search()
        {
            searched = true;
            Stopwatch time = Stopwatch.StartNew();
            var matches = new GearboxCode.Matches();
            Memory.ScanModule(GearboxCode.MaxLength, (code, count, at) => GearboxCode.Scan(code, count, at, matches));
            GearSite[] found = GearboxCode.Sites(matches);
            report = $"matches {matches.Counts}, {time.ElapsedMilliseconds} ms";
            if (found == null)
            {
                return;
            }
            long target = found.First(s => s.IsCall).Target;
            byte[] start = Memory.TryRead((IntPtr)target, GearboxCode.StubLength);
            if (start == null)
            {
                return;
            }
            long check = GearboxCode.Unwrap(target, start);
            stub = Memory.AllocNearModule(GearboxCode.StubLength);
            byte[] code = stub == IntPtr.Zero ? null : GearboxCode.Stub(stub.ToInt64(), check);
            byte[][] hooked = found.Select(s => GearboxCode.Hook(s, stub.ToInt64())).ToArray();
            byte[][] unhooked = found.Select(s => GearboxCode.Original(s, check)).ToArray();
            if (code == null || hooked.Contains(null) || unhooked.Contains(null))
            {
                report += ", no memory in reach";
                return;
            }
            Marshal.Copy(code, 0, stub, code.Length);
            // The game's own code, which also undoes an earlier instance's hooks.
            originals = unhooked;
            hooks = hooked;
            sites = found;
            report += $", check +{check - Memory.ModuleBase:X}" + string.Concat(found.Select(c => $", +{c.Address - Memory.ModuleBase:X}"));
        }

        /// <summary>State, match counts, search time, and the check's and sites' addresses, for the Debug menu.</summary>
        public string Report() => (Active ? "active" : Unsupported ? "not supported" : "inactive") + ": " + report;
    }
}
