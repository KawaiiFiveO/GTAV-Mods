using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace DriftPhysics.Tests
{
    public class MergeIniTests
    {
        const string Shipped =
            "[A]\n; X comment\nX = 1\n; Y comment\nY = 2\nZ = 3\n\n[Rules.Car]\nGrip = 1\n\n; B comment\n[B]\nQ = 1\n\n[C]\nW = 1\n";
        const string Installed =
            "[A]\nX = 9\nZ = 7\n\n[Rules.Old]\nGrip = 5\n\n[C]\nW = 4\n";
        const string Merged =
            "[A]\nX = 9\n; Y comment\nY = 2\nZ = 7\n\n[Rules.Old]\nGrip = 5\n\n; B comment\n[B]\nQ = 1\n\n[C]\nW = 4\n";

        [Fact]
        public void AddsMissingKeysAndSectionsOnly()
        {
            // One MSBuild run covers a CRLF file with a byte order mark and a missing file.
            using (var dir = new TempDir())
            {
                byte[] bom = { 0xEF, 0xBB, 0xBF };
                File.WriteAllText(dir.File("shipped.ini"), Shipped);
                File.WriteAllBytes(dir.File("installed.ini"), bom.Concat(Encoding.UTF8.GetBytes(Installed.Replace("\n", "\r\n"))).ToArray());
                string targets = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "MergeIni.targets");
                File.WriteAllText(dir.File("merge.proj"),
                    $"<Project><Import Project=\"{targets}\" /><Target Name=\"Merge\">" +
                    "<MergeIni Shipped=\"shipped.ini\" Installed=\"installed.ini\" SkipPrefixes=\"Rules.;Handling.\" />" +
                    "<MergeIni Shipped=\"shipped.ini\" Installed=\"missing.ini\" />" +
                    "</Target></Project>");

                RunMsBuild(dir.Path, "merge.proj");

                Assert.Equal(bom.Concat(Encoding.UTF8.GetBytes(Merged.Replace("\n", "\r\n"))), File.ReadAllBytes(dir.File("installed.ini")));
                Assert.False(File.Exists(dir.File("missing.ini")));
            }
        }

        static void RunMsBuild(string dir, string project)
        {
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet", $"msbuild {project} -t:Merge -nologo -v:m -nodeReuse:false")
            {
                WorkingDirectory = dir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (Process p = Process.Start(start))
            {
                string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit();
                Assert.True(p.ExitCode == 0, output);
            }
        }
    }
}
