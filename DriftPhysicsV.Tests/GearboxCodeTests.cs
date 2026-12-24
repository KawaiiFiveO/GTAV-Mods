using System;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using Xunit;

namespace DriftPhysics.Tests
{
    public class GearboxCodeTests
    {
        const long Address = 0x7FF700000000;
        const int UpAt = 0x100, DownAt = 0x400, FirstKickdownAt = 0x700, SecondKickdownAt = 0xA00, CheckAt = 0x1000;

        // Legacy 3725's code at each call, with the call's rel32 left out.
        const string Up = "48 8B CF E8 {0} 84 C0 75 0A 66 01 2B C7 43 54 CD CC CC 3D";
        const string Down = "48 8B CF E8 {0} 84 C0 75 0A 66 FF 0B C7 43 54 CD CC CC 3D";
        const string Kickdown = "48 8B CF E8 {0} 84 C0 0F 85 51 05 00 00 F3 0F 10 0D 67 E7 AC 00 48 0F BF 03";

        /// <summary>The pattern at at, calling target.</summary>
        static (int, byte[]) At(int at, string pattern, int target)
        {
            string rel = BitConverter.ToString(BitConverter.GetBytes(target - (at + 3 + 5))).Replace('-', ' ');
            return (at, Array.ConvertAll(string.Format(CultureInfo.InvariantCulture, pattern, rel).Split(' '), b => Convert.ToByte(b, 16)));
        }

        static GearSite[] Find(params (int At, byte[] Bytes)[] parts)
        {
            var code = new byte[0x2000];
            foreach (var (at, bytes) in parts)
            {
                bytes.CopyTo(code, at);
            }
            var matches = new GearboxCode.Matches();
            GearboxCode.Scan(code, code.Length, Address, matches);
            return GearboxCode.Sites(matches);
        }

        static (int, byte[])[] All(int downTarget = CheckAt) => new[]
        {
            At(UpAt, Up, CheckAt), At(DownAt, Down, downTarget), At(FirstKickdownAt, Kickdown, CheckAt), At(SecondKickdownAt, Kickdown, CheckAt),
        };

        [Fact]
        public void FindsTheFourCalls()
        {
            GearSite[] calls = Find(All());
            Assert.Equal(new[] { UpAt, DownAt, FirstKickdownAt, SecondKickdownAt }.Select(a => Address + a + 3), calls.Select(c => c.Address));
            Assert.All(calls, c => Assert.Equal(Address + CheckAt, c.Target));
        }

        [Fact]
        public void MissingOrExtraMatchesFindNothing()
        {
            Assert.Null(Find(All().Take(3).ToArray()));
            Assert.Null(Find(All().Append(At(0x1400, Up, CheckAt)).ToArray()));
        }

        [Fact]
        public void CallsToDifferentFunctionsFindNothing()
        {
            Assert.Null(Find(All(CheckAt + 0x40)));
        }

        [Fact]
        public void CallReachesItsTarget()
        {
            byte[] call = GearboxCode.Call(Address, Address + CheckAt);
            Assert.Equal(0xE8, call[0]);
            Assert.Equal(Address + CheckAt, Address + 5 + BitConverter.ToInt32(call, 1));
            Assert.Null(GearboxCode.Call(Address, Address + 0x100000000));
        }

        [Fact]
        public void StubFindsItsCarAndUnwrapsToTheCheck()
        {
            long stub = Address - 0x10000, check = Address + CheckAt;
            byte[] code = GearboxCode.Stub(stub, check);
            Assert.Equal(GearboxCode.StubLength, code.Length);
            // cmp rcx, [rip + rel32]: rel32 is from the next instruction, 7 bytes on.
            Assert.Equal(GearboxCode.StubCarAt, 7 + BitConverter.ToInt32(code, 3));
            Assert.Equal(check, GearboxCode.Unwrap(stub, code));
        }

        [Fact]
        public void TheGameCheckUnwrapsToItself()
        {
            byte[] check = Array.ConvertAll("48 89 5C 24 08 57 48 83 EC 20 48 8B F9 48 8B 89 60 09 00 00 33 DB 48 85 C9 74 0A 8D 53 08 E8 51".Split(' '), b => Convert.ToByte(b, 16));
            Assert.Equal(Address, GearboxCode.Unwrap(Address, check));
        }

        [Fact]
        public void StubOutOfReachIsNull()
        {
            Assert.Null(GearboxCode.Stub(Address - 0x100000000, Address));
        }

        // Enhanced 1.0.1158.13's code at each check, with the call's rel32 left out.
        const string EnhancedUp = "41 80 BF 87 08 00 00 00 75 18 48 85 DB 74 06 F6 43 3D 04 75 0D 66 41 FF 45 00";
        const string EnhancedKickdown = "41 80 BF 87 08 00 00 00 0F 85 67 04 00 00 48 85 DB 74 0A F6 43 3D 04 0F 85 58 04 00 00 49 0F BF 4D 00";
        const string EnhancedDown = "4C 89 F9 E8 {0} 84 C0 75 0D 66 41 FF 4D 00";

        static byte[] Hex(string text) => Array.ConvertAll(text.Split(' '), b => Convert.ToByte(b, 16));

        static (int, byte[])[] AllEnhanced() => new[]
        {
            (UpAt, Hex(EnhancedUp)), At(DownAt, EnhancedDown, CheckAt), (FirstKickdownAt, Hex(EnhancedKickdown)), (SecondKickdownAt, Hex(EnhancedKickdown)),
        };

        [Fact]
        public void FindsEnhancedsComparisonsAndCall()
        {
            GearSite[] sites = Find(AllEnhanced());
            Assert.Equal(new[] { UpAt, DownAt + 3, FirstKickdownAt, SecondKickdownAt }.Select(a => Address + a), sites.Select(s => s.Address));
            Assert.Equal(new[] { false, true, false, false }, sites.Select(s => s.IsCall));
            Assert.Equal(Address + CheckAt, sites[1].Target);
            Assert.Null(Find(AllEnhanced().Skip(1).ToArray()));
        }

        [Fact]
        public void CodeThatMatchesBothEditionsFindsNothing()
        {
            Assert.Null(Find(All().Concat(AllEnhanced().Select(p => (p.Item1 + 0x1100, p.Item2))).ToArray()));
        }

        [Fact]
        public void HookedCodeIsFoundAgainAndRestored()
        {
            long stub = Address - 0x10000;
            var hooked = AllEnhanced();
            GearSite[] sites = Find(hooked);
            for (int i = 0; i < sites.Length; i++)
            {
                byte[] original = GearboxCode.Original(sites[i], Address + CheckAt), hook = GearboxCode.Hook(sites[i], stub);
                Assert.Equal(original.Length, hook.Length);
                int at = (int)(sites[i].Address - Address) - hooked[i].Item1;
                Assert.Equal(original, hooked[i].Item2.Skip(at).Take(original.Length));
                hook.CopyTo(hooked[i].Item2, at);
            }
            GearSite[] again = Find(hooked);
            Assert.Equal(sites.Select(s => s.Address), again.Select(s => s.Address));
            Assert.Equal(stub, again[1].Target);
        }

        [DllImport("kernel32.dll")]
        static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protection);

        [DllImport("kernel32.dll")]
        static extern bool VirtualFree(IntPtr address, UIntPtr size, uint type);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        delegate int Ask(IntPtr car);

        /// <summary>Runs the stubs on the processor, for the blocked car and another, each blocked by the game or not.</summary>
        [Fact]
        public void StubsBlockOneCarAndAskTheGameForOthers()
        {
            Assert.Equal(8, IntPtr.Size);
            const int CheckFunction = 0x100, AskCall = 0x200, AskCompare = 0x300, FirstCar = 0x1000, SecondCar = 0x2000, Flag = 0x887;
            IntPtr memory = VirtualAlloc(IntPtr.Zero, (UIntPtr)0x3000u, 0x3000, 0x40);
            Assert.NotEqual(IntPtr.Zero, memory);
            try
            {
                long start = memory.ToInt64();
                void Put(int at, params byte[][] parts) => Marshal.Copy(parts.SelectMany(b => b).ToArray(), 0, memory + at, parts.Sum(b => b.Length));
                Put(0, GearboxCode.Stub(start, start + CheckFunction));
                // As the game's check: cmp byte ptr [rcx + 0x887], 0; setne al; ret
                Put(CheckFunction, Hex("80 B9 87 08 00 00 00 0F 95 C0 C3"));
                // The downshift's: sub rsp, 28h; call stub; movzx eax, al; add rsp, 28h; ret
                Put(AskCall, Hex("48 83 EC 28"), GearboxCode.Hook(new GearSite { Address = start + AskCall + 4, Target = 1 }, start), Hex("0F B6 C0 48 83 C4 28 C3"));
                // An upshift's: push r15; mov r15, rcx; the hooked comparison; setne al; movzx eax, al; pop r15; ret
                Put(AskCompare, Hex("41 57 49 89 CF"), GearboxCode.Hook(new GearSite { Address = start + AskCompare + 5 }, start), Hex("0F 95 C0 0F B6 C0 41 5F C3"));
                IntPtr first = memory + FirstCar, second = memory + SecondCar;
                foreach (int at in new[] { AskCall, AskCompare })
                {
                    var ask = Marshal.GetDelegateForFunctionPointer<Ask>(memory + at);
                    foreach (byte flag in new byte[] { 0, 1 })
                    {
                        Marshal.WriteByte(first + Flag, flag);
                        Marshal.WriteByte(second + Flag, flag);
                        Marshal.WriteInt64(memory + GearboxCode.StubCarAt, first.ToInt64());
                        Assert.Equal(1, ask(first));
                        Assert.Equal(flag, ask(second));
                        // No car, as with Manual off.
                        Marshal.WriteInt64(memory + GearboxCode.StubCarAt, 0);
                        Assert.Equal(flag, ask(first));
                    }
                }
            }
            finally
            {
                VirtualFree(memory, UIntPtr.Zero, 0x8000);
            }
        }
    }
}
