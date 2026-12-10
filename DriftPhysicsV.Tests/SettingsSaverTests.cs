using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace DriftPhysics.Tests
{
    public class SettingsSaverTests
    {
        [Theory]
        [InlineData("[Car]\r\nSpeed = 1.0 // fast\r\n", "Car", "Speed", "2.0", "[Car]\r\nSpeed = 2.0 // fast\r\n")]
        [InlineData("[car]\nspeed=1\n", "Car", "Speed", "2", "[car]\nspeed=2\n")]
        [InlineData("[A]\nX =\n", "A", "X", "2", "[A]\nX = 2\n")]
        [InlineData("[A]\nX = 1\nX = 1\n", "A", "X", "2", "[A]\nX = 2\nX = 1\n")]
        [InlineData("[A]\nX = 1\n[B]\nX = 1\n", "B", "X", "2", "[A]\nX = 1\n[B]\nX = 2\n")]
        public void ReplacesValue(string text, string section, string name, string value, string expected)
        {
            Assert.Equal(expected, SettingsSaver.Replace(text, section, name, value));
        }

        [Theory]
        [InlineData("[A]\nY = 1\n; X = 5\n\n[B]\n", "[A]\nY = 1\nX = 2\n; X = 5\n\n[B]\n")]
        [InlineData("[A]\n[B]\n", "[A]\nX = 2\n[B]\n")]
        [InlineData("[A]\nY = 1", "[A]\nY = 1\nX = 2\n")]
        public void AddsKeyAfterSectionsLastSetting(string text, string expected)
        {
            Assert.Equal(expected, SettingsSaver.Replace(text, "A", "X", "2"));
        }

        [Theory]
        [InlineData("[A]\nY = 1\n", "[A]\nY = 1\n\n[B]\nX = 2\n")]
        [InlineData("[A]\r\nY = 1", "[A]\r\nY = 1\r\n\r\n[B]\r\nX = 2\r\n")]
        [InlineData("", "[B]\r\nX = 2\r\n")]
        public void AddsSection(string text, string expected)
        {
            Assert.Equal(expected, SettingsSaver.Replace(text, "B", "X", "2"));
        }

        [Fact]
        public void KeepsUtf8ByteOrderMark()
        {
            byte[] bom = { 0xEF, 0xBB, 0xBF };
            byte[] after = Save(bom.Concat(Encoding.UTF8.GetBytes("[A]\r\nX = 1\r\n")).ToArray(), s => s.Set("A", "X", "2"));
            Assert.Equal(bom.Concat(Encoding.UTF8.GetBytes("[A]\r\nX = 2\r\n")), after);
        }

        [Fact]
        public void KeepsCodePageText()
        {
            Encoding latin1 = Encoding.GetEncoding(28591);
            byte[] after = Save(latin1.GetBytes("; café\n[A]\nX = 1\n"), s => s.Set("A", "X", "2"));
            Assert.Equal(latin1.GetBytes("; café\n[A]\nX = 2\n"), after);
        }

        [Fact]
        public void LastChangeWins()
        {
            byte[] after = Save(Encoding.UTF8.GetBytes("[A]\nX = 1\n"), s =>
            {
                s.Set("A", "X", "2");
                s.Set("A", "X", true);
            });
            Assert.Equal("[A]\nX = true\n", Encoding.UTF8.GetString(after));
        }

        [Fact]
        public void OffLeavesFile()
        {
            byte[] before = Encoding.UTF8.GetBytes("[A]\nX = 1\n");
            byte[] after = Save(before, s =>
            {
                s.On = false;
                s.Set("A", "X", "2");
            });
            Assert.Equal(before, after);
        }

        [Fact]
        public void CreatesMissingFile()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File("DriftPhysicsV.ini");
                var saver = new SettingsSaver(path);
                saver.Set("A", "X", "2");
                saver.Flush();
                Assert.Equal("[A]\r\nX = 2\r\n", File.ReadAllText(path));
                Assert.Null(saver.Error);
            }
        }

        /// <summary>File's bytes after changes made through a saver and flushed.</summary>
        static byte[] Save(byte[] before, System.Action<SettingsSaver> changes)
        {
            using (var dir = new TempDir())
            {
                string path = dir.File("DriftPhysicsV.ini");
                File.WriteAllBytes(path, before);
                var saver = new SettingsSaver(path);
                changes(saver);
                saver.Flush();
                Assert.Null(saver.Error);
                return File.ReadAllBytes(path);
            }
        }
    }
}
