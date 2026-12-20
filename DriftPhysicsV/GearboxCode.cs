using System;
using System.Collections.Generic;
using System.Linq;

namespace DriftPhysics
{
    /// <summary>A call instruction in the game's gearbox, and the function it calls.</summary>
    struct GearCall
    {
        public long Address, Target;
    }

    /// <summary>
    /// Finds the game's calls to its check of whether a car's gear change is blocked, before an upshift, a downshift, and
    /// two kickdowns; and writes code that answers blocked for one car only. Legacy only.
    /// </summary>
    static class GearboxCode
    {
        // mov rcx, rdi (the car); call check; test al, al; and the skip over the gear change.
        static readonly short[] Up = CodePattern.Parse("48 8B CF E8 ?? ?? ?? ?? 84 C0 75 0A 66 01 2B");
        static readonly short[] Down = CodePattern.Parse("48 8B CF E8 ?? ?? ?? ?? 84 C0 75 0A 66 FF 0B");
        static readonly short[] Kickdown = CodePattern.Parse("48 8B CF E8 ?? ?? ?? ?? 84 C0 0F 85 ?? ?? ?? ?? F3 0F 10 0D ?? ?? ?? ?? 48 0F BF 03");
        const int CallAt = 3, CallLength = 5;

        /// <summary>Longest code searched for, in bytes.</summary>
        public static readonly int MaxLength = Kickdown.Length;

        /// <summary>Stub's size, and where in it the blocked car's address is.</summary>
        public const int StubLength = 32, StubCarAt = 24;
        const int StubJumpAt = 12, StubJumpEnd = 17;

        public sealed class Matches
        {
            internal readonly List<GearCall> Up = new List<GearCall>(), Down = new List<GearCall>(), Kickdown = new List<GearCall>();

            public string Counts => $"{Up.Count}/{Down.Count}/{Kickdown.Count}";
        }

        /// <summary>Adds the matches that start in the first count bytes of code, which is at address in the game.</summary>
        public static void Scan(byte[] code, int count, long address, Matches matches)
        {
            for (int i = 0; i < count; i++)
            {
                if (code[i] != 0x48)
                {
                    continue;
                }
                Add(code, i, Up, address, matches.Up);
                Add(code, i, Down, address, matches.Down);
                Add(code, i, Kickdown, address, matches.Kickdown);
            }
        }

        /// <summary>The upshift's, downshift's, and two kickdowns' calls, all to one function; null for other counts or targets.</summary>
        public static GearCall[] Calls(Matches matches)
        {
            if (matches.Up.Count != 1 || matches.Down.Count != 1 || matches.Kickdown.Count != 2)
            {
                return null;
            }
            GearCall[] calls = { matches.Up[0], matches.Down[0], matches.Kickdown[0], matches.Kickdown[1] };
            return calls.All(c => c.Target == calls[0].Target) ? calls : null;
        }

        /// <summary>A call at from to to; null out of a rel32's reach.</summary>
        public static byte[] Call(long from, long to)
        {
            return Rel32(to - (from + CallLength), out int rel) ? new byte[] { 0xE8 }.Concat(BitConverter.GetBytes(rel)).ToArray() : null;
        }

        /// <summary>
        /// Code for address that answers blocked, 1 in al, for the car whose address is at StubCarAt, and otherwise jumps to
        /// check; null when check is out of reach.
        /// </summary>
        public static byte[] Stub(long address, long check)
        {
            if (!Rel32(check - (address + StubJumpEnd), out int jump))
            {
                return null;
            }
            var stub = new byte[StubLength];
            // cmp rcx, [rip + car]; jne jump; mov al, 1; ret
            new byte[] { 0x48, 0x3B, 0x0D }.CopyTo(stub, 0);
            BitConverter.GetBytes(StubCarAt - 7).CopyTo(stub, 3);
            new byte[] { 0x75, 0x03, 0xB0, 0x01, 0xC3, 0xE9 }.CopyTo(stub, 7);
            BitConverter.GetBytes(jump).CopyTo(stub, StubJumpAt + 1);
            for (int i = StubJumpEnd; i < StubCarAt; i++)
            {
                stub[i] = 0xCC;
            }
            return stub;
        }

        /// <summary>
        /// The game's check, from a call's target and the target's first StubLength bytes: the target, or where it jumps
        /// when it's a stub, left by a script instance that didn't unload.
        /// </summary>
        public static long Unwrap(long target, byte[] code)
        {
            bool stub = code.Length >= StubLength && code[0] == 0x48 && code[1] == 0x3B && code[2] == 0x0D && code[StubJumpAt] == 0xE9;
            return stub ? target + StubJumpEnd + BitConverter.ToInt32(code, StubJumpAt + 1) : target;
        }

        static void Add(byte[] code, int at, short[] pattern, long address, List<GearCall> found)
        {
            if (CodePattern.IsAt(code, at, pattern))
            {
                long call = address + at + CallAt;
                found.Add(new GearCall { Address = call, Target = call + CallLength + BitConverter.ToInt32(code, at + CallAt + 1) });
            }
        }

        static bool Rel32(long value, out int rel)
        {
            rel = (int)value;
            return value >= int.MinValue && value <= int.MaxValue;
        }
    }
}
