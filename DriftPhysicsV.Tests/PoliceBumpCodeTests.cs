using System;
using Xunit;

namespace DriftPhysics.Tests
{
    public class PoliceBumpCodeTests
    {
        const long Address = 0x140001000;
        const int FirstAt = 100, SecondAt = 400;

        // movss [rdi+offset], xmm0, and a jump over mulss to movss [rdi+offset], xmm6.
        static byte[] LegacyFirst(int offset) => Join("F3 0F 11 87", offset, "45 84 ED 74 25 E8 01 02 03 04 84 C0");
        static byte[] LegacySecond(int offset, string register = "B7") => Join("EB 08 F3 0F 59 35 11 22 33 00 F3 0F 11 " + register, offset, "90");
        // movss [r13+offset], xmm1 and xmm6.
        static byte[] EnhancedFirst(int offset) => Join("F3 41 0F 11 8D", offset, "80 3D");
        static byte[] EnhancedSecond(int offset) => Join("F3 41 0F 11 B5", offset, "F3 0F");

        static byte[] Join(string before, int offset, string after)
        {
            string middle = BitConverter.ToString(BitConverter.GetBytes(offset)).Replace('-', ' ');
            return Array.ConvertAll((before + " " + middle + " " + after).Split(' '), b => Convert.ToByte(b, 16));
        }

        static byte[] Code(params (int At, byte[] Bytes)[] parts)
        {
            var code = new byte[0x3000];
            foreach (var (at, bytes) in parts)
            {
                bytes.CopyTo(code, at);
            }
            return code;
        }

        static FloatStore[] Find(byte[] code)
        {
            var matches = new PoliceBumpCode.Matches();
            PoliceBumpCode.Scan(code, code.Length, Address, matches);
            return PoliceBumpCode.Pair(matches);
        }

        [Fact]
        public void FindsLegacyStores()
        {
            FloatStore[] found = Find(Code((FirstAt, LegacyFirst(0x9A0)), (SecondAt, LegacySecond(0x9A4))));
            Assert.Equal(new[] { Address + FirstAt, Address + SecondAt + 10 }, Array.ConvertAll(found, s => s.Address));
            Assert.All(found, s => Assert.Equal((7, 8), (s.Register, s.Length)));
            Assert.Equal(new[] { 0x9A0, 0x9A4 }, Array.ConvertAll(found, s => s.Offset));
        }

        [Fact]
        public void FindsEnhancedStores()
        {
            FloatStore[] found = Find(Code((FirstAt, EnhancedFirst(0x1A38)), (SecondAt, EnhancedSecond(0x1A3C))));
            Assert.Equal(new[] { Address + FirstAt, Address + SecondAt }, Array.ConvertAll(found, s => s.Address));
            Assert.All(found, s => Assert.Equal((13, 9), (s.Register, s.Length)));
        }

        [Fact]
        public void StrayMatchesAreLeftOut()
        {
            FloatStore[] found = Find(Code((FirstAt, LegacyFirst(0x9A0)), (SecondAt, LegacySecond(0x9A4)),
                (600, LegacyFirst(0x500)), (700, LegacySecond(0x700)), (800, LegacySecond(0x9A4, "B3")), (0x2000, LegacySecond(0x9A4))));
            Assert.Equal(Address + FirstAt, found[0].Address);
            Assert.Equal(Address + SecondAt + 10, found[1].Address);
        }

        [Fact]
        public void NoPairOrTwoPairsGiveNothing()
        {
            Assert.Null(Find(Code()));
            Assert.Null(Find(Code((FirstAt, LegacyFirst(0x9A0)))));
            Assert.Null(Find(Code((FirstAt, LegacyFirst(0x9A0)), (SecondAt, LegacySecond(0x9A0)))));
            Assert.Null(Find(Code((FirstAt, LegacyFirst(0x9A0)), (SecondAt, LegacySecond(0x9A4)), (600, LegacySecond(0x99C)))));
        }

        [Fact]
        public void MatchAcrossChunksIsFoundOnce()
        {
            byte[] code = Code((FirstAt, EnhancedFirst(0x1A38)), (SecondAt, EnhancedSecond(0x1A3C)));
            foreach (int chunk in new[] { FirstAt, FirstAt + 1, FirstAt + 5, SecondAt + 8 })
            {
                var matches = new PoliceBumpCode.Matches();
                for (int at = 0; at < code.Length; at += chunk)
                {
                    var part = new byte[Math.Min(chunk + PoliceBumpCode.MaxLength, code.Length - at)];
                    Array.Copy(code, at, part, 0, part.Length);
                    PoliceBumpCode.Scan(part, Math.Min(chunk, part.Length), Address + at, matches);
                }
                Assert.True(PoliceBumpCode.Pair(matches) != null, $"chunks of {chunk}: {matches.Counts}");
            }
        }
    }
}
