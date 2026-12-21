using System;
using System.Collections.Generic;
using System.Linq;

namespace DriftPhysics
{
    /// <summary>
    /// A place in the game's gearbox where it checks whether a car's gear change is blocked: a call to the check, or, with no
    /// Target, the check's comparison in place.
    /// </summary>
    struct GearSite
    {
        public long Address;
        /// <summary>The function a call calls; 0 for a comparison.</summary>
        public long Target;

        public bool IsCall => Target != 0;
    }

    /// <summary>
    /// Finds where the game checks whether a car's gear change is blocked, before an upshift, a downshift, and two kickdowns;
    /// and writes code that answers blocked for one car only. Legacy calls the check at each; Enhanced calls it before the
    /// downshift, and has its comparison in place at the others.
    /// </summary>
    static class GearboxCode
    {
        // Legacy: mov rcx, rdi (the car); call check; test al, al; and the skip over the gear change.
        static readonly short[] Up = CodePattern.Parse("48 8B CF E8 ?? ?? ?? ?? 84 C0 75 0A 66 01 2B");
        static readonly short[] Down = CodePattern.Parse("48 8B CF E8 ?? ?? ?? ?? 84 C0 75 0A 66 FF 0B");
        static readonly short[] Kickdown = CodePattern.Parse("48 8B CF E8 ?? ?? ?? ?? 84 C0 0F 85 ?? ?? ?? ?? F3 0F 10 0D ?? ?? ?? ?? 48 0F BF 03");
        // Enhanced: mov rcx, r15 (the car); call check; test al, al; and the skip over dec word ptr [r13], the gear.
        static readonly short[] EnhancedDown = CodePattern.Parse("4C 89 F9 E8 ?? ?? ?? ?? 84 C0 75 ?? 66 41 FF 4D 00");
        /// <summary>Enhanced's comparison, cmp byte ptr [r15 + 0x887], 0: the car's shifts are blocked when it isn't 0.</summary>
        static readonly byte[] Compare = { 0x41, 0x80, 0xBF, 0x87, 0x08, 0x00, 0x00, 0x00 };
        // What follows it: the skip; test rbx, rbx and a bit of the handling, with another skip; and inc word ptr [r13], or
        // movsx rcx, word ptr [r13].
        static readonly short[] AfterUp = CodePattern.Parse("75 ?? 48 85 DB 74 ?? F6 43 3D 04 75 ?? 66 41 FF 45 00");
        static readonly short[] AfterKickdown = CodePattern.Parse("0F 85 ?? ?? ?? ?? 48 85 DB 74 ?? F6 43 3D 04 0F 85 ?? ?? ?? ?? 49 0F BF 4D 00");
        const int CallAt = 3, CallLength = 5;
        /// <summary>nop dword ptr [rax], which fills the comparison's place after a call.</summary>
        static readonly byte[] Filler = { 0x0F, 0x1F, 0x00 };

        /// <summary>Longest code searched for, in bytes.</summary>
        public static readonly int MaxLength = Math.Max(Kickdown.Length, Compare.Length + AfterKickdown.Length);

        /// <summary>
        /// Size of the two stubs together; where in them the blocked car's address is; and where the second starts, which
        /// stands in for a comparison.
        /// </summary>
        public const int StubLength = 64, StubCarAt = 24, CompareStubAt = 32;
        const int StubJumpAt = 12, StubJumpEnd = 17;

        public sealed class Matches
        {
            internal readonly List<GearSite> Up = new List<GearSite>(), Down = new List<GearSite>(), Kickdown = new List<GearSite>();
            internal readonly List<GearSite> EnhancedUp = new List<GearSite>(), EnhancedDown = new List<GearSite>(), EnhancedKickdown = new List<GearSite>();

            public string Counts => $"{Up.Count}/{Down.Count}/{Kickdown.Count} Legacy, {EnhancedUp.Count}/{EnhancedDown.Count}/{EnhancedKickdown.Count} Enhanced";
        }

        /// <summary>Adds the matches that start in the first count bytes of code, which is at address in the game.</summary>
        public static void Scan(byte[] code, int count, long address, Matches matches)
        {
            for (int i = 0; i < count; i++)
            {
                switch (code[i])
                {
                    case 0x48:
                        AddCall(code, i, Up, address, matches.Up);
                        AddCall(code, i, Down, address, matches.Down);
                        AddCall(code, i, Kickdown, address, matches.Kickdown);
                        break;
                    case 0x4C:
                        AddCall(code, i, EnhancedDown, address, matches.EnhancedDown);
                        break;
                    case 0x41:
                    case 0xE8:
                        if (IsCompare(code, i))
                        {
                            AddCompare(code, i, AfterUp, address, matches.EnhancedUp);
                            AddCompare(code, i, AfterKickdown, address, matches.EnhancedKickdown);
                        }
                        break;
                }
            }
        }

        /// <summary>
        /// The upshift's, downshift's, and two kickdowns' sites of the one edition that matches, with every call to one
        /// function; null for other counts or targets.
        /// </summary>
        public static GearSite[] Sites(Matches m)
        {
            GearSite[] legacy = Sites(m.Up, m.Down, m.Kickdown), enhanced = Sites(m.EnhancedUp, m.EnhancedDown, m.EnhancedKickdown);
            return legacy == null ? enhanced : enhanced == null ? legacy : null;
        }

        static GearSite[] Sites(List<GearSite> up, List<GearSite> down, List<GearSite> kickdown)
        {
            if (up.Count != 1 || down.Count != 1 || kickdown.Count != 2)
            {
                return null;
            }
            GearSite[] sites = { up[0], down[0], kickdown[0], kickdown[1] };
            return sites.Where(s => s.IsCall).All(s => s.Target == down[0].Target) ? sites : null;
        }

        /// <summary>The game's own code at a site, with its calls to check.</summary>
        public static byte[] Original(GearSite site, long check) => site.IsCall ? Call(site.Address, check) : (byte[])Compare.Clone();

        /// <summary>The code that sends a site through the stubs at stub; null out of reach.</summary>
        public static byte[] Hook(GearSite site, long stub) => site.IsCall ? Call(site.Address, stub) : Call(site.Address, stub + CompareStubAt)?.Concat(Filler).ToArray();

        /// <summary>A call at from to to; null out of a rel32's reach.</summary>
        public static byte[] Call(long from, long to)
        {
            return Rel32(to - (from + CallLength), out int rel) ? new byte[] { 0xE8 }.Concat(BitConverter.GetBytes(rel)).ToArray() : null;
        }

        /// <summary>
        /// Two stubs for address, for the car whose address is at StubCarAt. The first, for calls with the car in rcx, answers
        /// blocked, 1 in al, for that car, and otherwise jumps to check. The second, at CompareStubAt, for comparisons with the
        /// car in r15, answers not equal for that car, and otherwise makes the game's comparison. Null when check is out of
        /// reach.
        /// </summary>
        public static byte[] Stub(long address, long check)
        {
            if (!Rel32(check - (address + StubJumpEnd), out int jump))
            {
                return null;
            }
            byte[] stub = Enumerable.Repeat((byte)0xCC, StubLength).ToArray();
            // cmp rcx, [rip + car]; jne jump; mov al, 1; ret; jump: jmp check
            new byte[] { 0x48, 0x3B, 0x0D }.CopyTo(stub, 0);
            BitConverter.GetBytes(StubCarAt - 7).CopyTo(stub, 3);
            new byte[] { 0x75, 0x03, 0xB0, 0x01, 0xC3, 0xE9 }.CopyTo(stub, 7);
            BitConverter.GetBytes(jump).CopyTo(stub, StubJumpAt + 1);
            BitConverter.GetBytes(0L).CopyTo(stub, StubCarAt);
            // cmp r15, [rip + car]; jne compare; test rsp, rsp, which is never 0; ret; compare: the comparison; ret
            new byte[] { 0x4C, 0x3B, 0x3D }.CopyTo(stub, CompareStubAt);
            BitConverter.GetBytes(StubCarAt - (CompareStubAt + 7)).CopyTo(stub, CompareStubAt + 3);
            new byte[] { 0x75, 0x04, 0x48, 0x85, 0xE4, 0xC3 }.CopyTo(stub, CompareStubAt + 7);
            Compare.CopyTo(stub, CompareStubAt + 13);
            stub[CompareStubAt + 13 + Compare.Length] = 0xC3;
            return stub;
        }

        /// <summary>
        /// The game's check, from a call's target and the target's first bytes, as many as a stub's jump needs: the target, or
        /// where it jumps when it's a stub, left by a script instance that didn't unload.
        /// </summary>
        public static long Unwrap(long target, byte[] code)
        {
            bool stub = code.Length >= StubJumpEnd && code[0] == 0x48 && code[1] == 0x3B && code[2] == 0x0D && code[StubJumpAt] == 0xE9;
            return stub ? target + StubJumpEnd + BitConverter.ToInt32(code, StubJumpAt + 1) : target;
        }

        static void AddCall(byte[] code, int at, short[] pattern, long address, List<GearSite> found)
        {
            if (CodePattern.IsAt(code, at, pattern))
            {
                long call = address + at + CallAt;
                found.Add(new GearSite { Address = call, Target = call + CallLength + BitConverter.ToInt32(code, at + CallAt + 1) });
            }
        }

        static void AddCompare(byte[] code, int at, short[] after, long address, List<GearSite> found)
        {
            if (CodePattern.IsAt(code, at + Compare.Length, after))
            {
                found.Add(new GearSite { Address = address + at });
            }
        }

        /// <summary>Enhanced's comparison is at at, or a call in its place, left by a script instance that didn't unload.</summary>
        static bool IsCompare(byte[] code, int at)
        {
            if (at + Compare.Length > code.Length)
            {
                return false;
            }
            bool call = code[at] == 0xE8;
            for (int i = call ? CallLength : 1; i < Compare.Length; i++)
            {
                if (code[at + i] != (call ? Filler[i - CallLength] : Compare[i]))
                {
                    return false;
                }
            }
            return true;
        }

        static bool Rel32(long value, out int rel)
        {
            rel = (int)value;
            return value >= int.MinValue && value <= int.MaxValue;
        }
    }
}
