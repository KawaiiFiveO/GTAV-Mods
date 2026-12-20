using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace DriftPhysics
{
    /// <summary>
    /// Stops the game's gearbox from shifting one car, by sending its calls to the blocked-shift check through a stub that
    /// answers blocked for that car. Other cars shift as before.
    /// </summary>
    sealed class GearboxHook
    {
        bool searched;
        GearCall[] calls;
        byte[][] originals, hooks;
        IntPtr stub;
        string report = "not searched";

        /// <summary>The calls go through the stub.</summary>
        public bool Active { get; private set; }
        /// <summary>Not found in this game version, or not writable.</summary>
        public bool Unsupported => searched && calls == null;

        /// <summary>Finds the calls, once; false when they're not found.</summary>
        public bool Prepare()
        {
            if (!searched)
            {
                Search();
            }
            return calls != null;
        }

        /// <summary>Each frame: hooks the calls while wanted, with car's shifts blocked; car is zero for none.</summary>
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

        /// <summary>Puts the game's calls back.</summary>
        public void Restore()
        {
            if (!Active)
            {
                return;
            }
            Marshal.WriteInt64(stub + GearboxCode.StubCarAt, 0);
            for (int i = 0; i < calls.Length; i++)
            {
                Memory.TryWriteCode((IntPtr)calls[i].Address, originals[i]);
            }
            Active = false;
        }

        void Apply()
        {
            Active = true;
            for (int i = 0; i < calls.Length; i++)
            {
                if (!Memory.TryWriteCode((IntPtr)calls[i].Address, hooks[i]))
                {
                    Restore();
                    calls = null;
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
            GearCall[] found = GearboxCode.Calls(matches);
            report = $"matches {matches.Counts}, {time.ElapsedMilliseconds} ms";
            if (found == null)
            {
                return;
            }
            byte[] start = Memory.TryRead((IntPtr)found[0].Target, GearboxCode.StubLength);
            if (start == null)
            {
                return;
            }
            long check = GearboxCode.Unwrap(found[0].Target, start);
            stub = Memory.AllocNearModule(GearboxCode.StubLength);
            byte[] code = stub == IntPtr.Zero ? null : GearboxCode.Stub(stub.ToInt64(), check);
            byte[][] toStub = found.Select(c => GearboxCode.Call(c.Address, stub.ToInt64())).ToArray();
            byte[][] toCheck = found.Select(c => GearboxCode.Call(c.Address, check)).ToArray();
            if (code == null || toStub.Contains(null) || toCheck.Contains(null))
            {
                report += ", no memory in reach";
                return;
            }
            Marshal.Copy(code, 0, stub, code.Length);
            // Calls straight to the check, which also undoes an earlier instance's stub.
            originals = toCheck;
            hooks = toStub;
            calls = found;
            report += $", check +{check - Memory.ModuleBase:X}" + string.Concat(found.Select(c => $", +{c.Address - Memory.ModuleBase:X}"));
        }

        /// <summary>State, match counts, search time, and the check's and calls' addresses, for the Debug menu.</summary>
        public string Report() => (Active ? "active" : Unsupported ? "not supported" : "inactive") + ": " + report;
    }
}
