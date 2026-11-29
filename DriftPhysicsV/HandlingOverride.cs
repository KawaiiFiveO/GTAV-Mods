using System;
using System.Runtime.InteropServices;

namespace DriftPhysics
{
    /// <summary>
    /// One CHandlingData float that a module changes each frame, with its stored inverse when it has one.
    /// Keeps the handling's own value and puts it back on Restore, on a change of handling, and on a script reload.
    /// </summary>
    sealed class HandlingOverride
    {
        readonly int offset, inverseOffset;
        IntPtr handling;
        int baseBits, baseInverseBits, writtenBits;

        /// <param name="inverseOffset">Offset of the stored 1 / value, or -1.</param>
        public HandlingOverride(int offset, int inverseOffset = -1)
        {
            this.offset = offset;
            this.inverseOffset = inverseOffset;
        }

        /// <summary>The handling's own value.</summary>
        public float Base => ToFloat(baseBits);

        /// <summary>Follows the player's handling; call each frame before Set.</summary>
        public void Track(IntPtr address)
        {
            if (address != handling)
            {
                Restore();
                handling = address;
                ReadBase();
            }
            else if (Read(offset) != writtenBits)
            {
                // Changed by the handling editor or another script: that is the new base.
                ReadBase();
            }
        }

        public void Set(float value)
        {
            Write(ToBits(value), inverseOffset >= 0 ? ToBits(1f / value) : 0);
        }

        /// <summary>Writes the handling's own value back, and keeps following it.</summary>
        public void Reset()
        {
            Write(baseBits, baseInverseBits);
        }

        /// <summary>Writes the handling's own value back, and stops following it.</summary>
        public void Restore()
        {
            if (handling != IntPtr.Zero)
            {
                Reset();
                handling = IntPtr.Zero;
            }
        }

        void ReadBase()
        {
            baseBits = Read(offset);
            baseInverseBits = inverseOffset >= 0 ? Read(inverseOffset) : 0;
            writtenBits = baseBits;
        }

        void Write(int bits, int inverseBits)
        {
            if (handling == IntPtr.Zero || bits == writtenBits)
            {
                return;
            }
            Marshal.WriteInt32(handling + offset, bits);
            if (inverseOffset >= 0)
            {
                Marshal.WriteInt32(handling + inverseOffset, inverseBits);
            }
            writtenBits = bits;
        }

        int Read(int at) => Marshal.ReadInt32(handling + at);

        static float ToFloat(int bits) => BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
        static int ToBits(float value) => BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
    }
}
