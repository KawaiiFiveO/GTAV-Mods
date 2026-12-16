using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DriftPhysics
{
    /// <summary>Reads game memory without crashing on unreadable addresses, and writes game code.</summary>
    static class Memory
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, IntPtr size, out IntPtr read);

        [DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint protection, out uint previous);

        [DllImport("kernel32.dll")]
        static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);

        const uint PageExecuteReadWrite = 0x40;

        static readonly IntPtr Self = GetCurrentProcess();

        static long moduleStart, moduleEnd;

        /// <summary>Copies size bytes at address; null when any of them can't be read.</summary>
        public static byte[] TryRead(IntPtr address, int size)
        {
            if (address == IntPtr.Zero || size <= 0)
            {
                return null;
            }
            var buffer = new byte[size];
            bool ok = ReadProcessMemory(Self, address, buffer, (IntPtr)size, out IntPtr read);
            return ok && read.ToInt64() == size ? buffer : null;
        }

        /// <summary>Reads size bytes in 16-byte lines; a line that can't be read is null.</summary>
        public static byte[][] ReadLines(IntPtr address, int size)
        {
            var lines = new byte[(size + 15) / 16][];
            for (int i = 0; i < lines.Length; i++)
            {
                lines[i] = TryRead(address + i * 16, 16);
            }
            return lines;
        }

        public static bool TryReadPointer(IntPtr address, out IntPtr value)
        {
            byte[] b = TryRead(address, 8);
            value = b == null ? IntPtr.Zero : (IntPtr)BitConverter.ToInt64(b, 0);
            return b != null;
        }

        /// <summary>Writes over the game's code; false when it can't be made writable.</summary>
        public static bool TryWriteCode(IntPtr address, byte[] bytes)
        {
            var size = (UIntPtr)(uint)bytes.Length;
            if (!VirtualProtect(address, size, PageExecuteReadWrite, out uint previous))
            {
                return false;
            }
            Marshal.Copy(bytes, 0, address, bytes.Length);
            VirtualProtect(address, size, previous, out _);
            FlushInstructionCache(Self, address, size);
            return true;
        }

        public static long ModuleBase
        {
            get { InitModule(); return moduleStart; }
        }

        public static long ModuleEnd
        {
            get { InitModule(); return moduleEnd; }
        }

        /// <summary>True when the address is inside the game executable's image, where vtables live.</summary>
        public static bool IsInModule(IntPtr address)
        {
            InitModule();
            long a = address.ToInt64();
            return a >= moduleStart && a < moduleEnd;
        }

        static void InitModule()
        {
            if (moduleEnd != 0)
            {
                return;
            }
            ProcessModule main = Process.GetCurrentProcess().MainModule;
            moduleStart = main.BaseAddress.ToInt64();
            moduleEnd = moduleStart + main.ModuleMemorySize;
        }
    }
}
