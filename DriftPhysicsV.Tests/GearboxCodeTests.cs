using System;
using System.Linq;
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
            return (at, Array.ConvertAll(string.Format(pattern, rel).Split(' '), b => Convert.ToByte(b, 16)));
        }

        static GearCall[] Find(params (int At, byte[] Bytes)[] parts)
        {
            var code = new byte[0x2000];
            foreach (var (at, bytes) in parts)
            {
                bytes.CopyTo(code, at);
            }
            var matches = new GearboxCode.Matches();
            GearboxCode.Scan(code, code.Length, Address, matches);
            return GearboxCode.Calls(matches);
        }

        static (int, byte[])[] All(int downTarget = CheckAt) => new[]
        {
            At(UpAt, Up, CheckAt), At(DownAt, Down, downTarget), At(FirstKickdownAt, Kickdown, CheckAt), At(SecondKickdownAt, Kickdown, CheckAt),
        };

        [Fact]
        public void FindsTheFourCalls()
        {
            GearCall[] calls = Find(All());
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
    }
}
