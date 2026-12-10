using System;
using System.Runtime.InteropServices;
using Xunit;

namespace DriftPhysics.Tests
{
    public class HandlingOverrideTests
    {
        const int Offset = 8, Inverse = 12;

        [Fact]
        public void SetWritesValueAndInverseAndRestorePutsBaseBack()
        {
            WithHandling(2f, a =>
            {
                var o = new HandlingOverride(Offset, Inverse);
                o.Track(a);
                o.Set(4f);
                Assert.Equal(4f, Read(a, Offset));
                Assert.Equal(0.25f, Read(a, Inverse));
                o.Restore();
                Assert.Equal(2f, Read(a, Offset));
                Assert.Equal(0.5f, Read(a, Inverse));
            });
        }

        [Fact]
        public void OutsideChangeBecomesBase()
        {
            WithHandling(2f, a =>
            {
                var o = new HandlingOverride(Offset, Inverse);
                o.Track(a);
                o.Set(4f);
                Write(a, Offset, 5f);
                o.Track(a);
                Assert.Equal(5f, o.Base);
            });
        }

        [Fact]
        public void NewHandlingRestoresOld()
        {
            WithHandling(2f, a => WithHandling(3f, b =>
            {
                var o = new HandlingOverride(Offset);
                o.Track(a);
                o.Set(4f);
                o.Track(b);
                Assert.Equal(2f, Read(a, Offset));
                Assert.Equal(3f, o.Base);
            }));
        }

        /// <summary>Runs test on memory with value at Offset and its inverse at Inverse.</summary>
        static void WithHandling(float value, Action<IntPtr> test)
        {
            IntPtr a = Marshal.AllocHGlobal(32);
            try
            {
                Write(a, Offset, value);
                Write(a, Inverse, 1f / value);
                test(a);
            }
            finally
            {
                Marshal.FreeHGlobal(a);
            }
        }

        static float Read(IntPtr a, int at) => BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(a + at)), 0);

        static void Write(IntPtr a, int at, float value) => Marshal.WriteInt32(a + at, BitConverter.ToInt32(BitConverter.GetBytes(value), 0));
    }
}
