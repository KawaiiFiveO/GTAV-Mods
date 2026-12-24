using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace DriftPhysics.Tests
{
    /// <summary>Empty folder in the temp folder, deleted with its files on Dispose.</summary>
    sealed class TempDir : IDisposable
    {
        public readonly string Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DriftPhysicsV.Tests", Guid.NewGuid().ToString("N"));

        public TempDir()
        {
            Directory.CreateDirectory(Path);
        }

        public string File(string name) => System.IO.Path.Combine(Path, name);

        public void Dispose()
        {
            Directory.Delete(Path, true);
        }
    }

    /// <summary>CHandlingData block outside the game, filled from handling.meta values; freed on Dispose.</summary>
    sealed class FakeHandling : IDisposable
    {
        public readonly IntPtr Address = Marshal.AllocHGlobal(HandlingFields.BlockSize);

        /// <param name="set">Fields other than those of a plain rear-wheel drive car.</param>
        public FakeHandling(params (string Name, float Value)[] set)
        {
            var block = new HandlingFields.Block(new byte[HandlingFields.BlockSize]);
            HandlingFields.Values values = HandlingFields.Read(block);
            foreach (var (name, value) in new[]
            {
                ("fMass", 1500f), ("fDownforceModifier", 1f), ("fDriveBiasFront", 0f), ("fInitialDriveForce", 0.3f),
                ("fClutchChangeRateScaleUpShift", 2f), ("fClutchChangeRateScaleDownShift", 3f), ("fBrakeForce", 1f), ("fBrakeBiasFront", 0.5f),
                ("fSteeringLock", 40f), ("fTractionCurveMax", 2.5f), ("fTractionCurveMin", 2f), ("fTractionCurveLateral", 20f),
                ("fTractionBiasFront", 0.5f),
            }.Concat(set))
            {
                values[name] = value;
            }
            foreach (string name in Written.Concat(set.Select(s => s.Name)))
            {
                HandlingFields.All[name].Write(block, values);
            }
            Marshal.Copy(block.Bytes, 0, Address, block.Bytes.Length);
        }

        static readonly string[] Written =
        {
            "fMass", "fDownforceModifier", "fDriveBiasFront", "fInitialDriveForce", "fClutchChangeRateScaleUpShift", "fClutchChangeRateScaleDownShift",
            "fBrakeForce", "fBrakeBiasFront", "fSteeringLock", "fTractionCurveMax", "fTractionCurveMin", "fTractionCurveLateral", "fTractionBiasFront",
        };

        /// <summary>The field in memory, in handling.meta units.</summary>
        public float this[string name] => HandlingFields.Read(new HandlingFields.Block(Bytes)).F(name);

        public byte[] Bytes
        {
            get
            {
                var bytes = new byte[HandlingFields.BlockSize];
                Marshal.Copy(Address, bytes, 0, bytes.Length);
                return bytes;
            }
        }

        public void Dispose()
        {
            Marshal.FreeHGlobal(Address);
        }
    }

    static class Culture
    {
        /// <summary>Runs action with the thread's culture set to name, such as pt-BR, where "1.5" is not a decimal.</summary>
        public static void Run(string name, Action action)
        {
            CultureInfo old = Thread.CurrentThread.CurrentCulture;
            Thread.CurrentThread.CurrentCulture = new CultureInfo(name);
            try
            {
                action();
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = old;
            }
        }
    }
}
