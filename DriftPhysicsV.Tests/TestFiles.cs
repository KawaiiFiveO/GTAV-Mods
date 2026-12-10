using System;
using System.Globalization;
using System.IO;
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
