using System;
using System.Diagnostics;
using System.IO;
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

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protection);

        [DllImport("kernel32.dll")]
        static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);

        const uint PageExecuteReadWrite = 0x40, MemCommit = 0x1000, MemReserve = 0x2000;
        const int PageSize = 0x1000;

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

        /// <summary>Copies size bytes at address; pages that can't be read are 0.</summary>
        public static byte[] ReadOrZero(long address, int size)
        {
            byte[] all = TryRead((IntPtr)address, size);
            if (all != null)
            {
                return all;
            }
            all = new byte[size];
            for (int at = 0; at < size; at += PageSize)
            {
                int length = Math.Min(PageSize, size - at);
                TryRead((IntPtr)(address + at), length)?.CopyTo(all, at);
            }
            return all;
        }

        /// <summary>Writes the game executable's image, as loaded, to path; pages that can't be read are 0.</summary>
        public static void DumpModule(string path)
        {
            const int Chunk = 1 << 20;
            using (var file = new FileStream(path, FileMode.Create, FileAccess.Write))
            {
                for (long at = ModuleBase; at < ModuleEnd; at += Chunk)
                {
                    byte[] bytes = ReadOrZero(at, (int)Math.Min(Chunk, ModuleEnd - at));
                    file.Write(bytes, 0, bytes.Length);
                }
            }
        }

        /// <summary>
        /// Calls scan with the game executable's image in chunks, which overlap by overlap bytes for code across their
        /// boundary; scan gets a chunk, the count of its bytes where matches start, and its address.
        /// </summary>
        public static void ScanModule(int overlap, Action<byte[], int, long> scan)
        {
            const int Chunk = 0x10000;
            for (long at = ModuleBase; at < ModuleEnd; at += Chunk)
            {
                int size = (int)Math.Min(Chunk + overlap, ModuleEnd - at);
                scan(ReadOrZero(at, size), Math.Min(Chunk, size), at);
            }
        }

        /// <summary>
        /// Allocates size bytes of executable memory within a rel32's reach of all of the game executable, for calls into
        /// it; zero when there's none free.
        /// </summary>
        public static IntPtr AllocNearModule(int size)
        {
            const long Granularity = 0x10000, Reach = 0x7FF00000;
            long below = (ModuleBase & ~(Granularity - 1)) - Granularity;
            long above = (ModuleEnd + Granularity - 1) & ~(Granularity - 1);
            for (; below > ModuleEnd - Reach || above < ModuleBase + Reach; below -= Granularity, above += Granularity)
            {
                foreach (long at in new[] { below, above })
                {
                    if (at > ModuleEnd - Reach && at < ModuleBase + Reach)
                    {
                        IntPtr p = VirtualAlloc((IntPtr)at, (UIntPtr)(uint)size, MemCommit | MemReserve, PageExecuteReadWrite);
                        if (p != IntPtr.Zero)
                        {
                            return p;
                        }
                    }
                }
            }
            return IntPtr.Zero;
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
