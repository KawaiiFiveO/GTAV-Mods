using System.IO;
using Xunit;

namespace DriftPhysics.Tests
{
    public class IniFileTests
    {
        const string Text = "[A]\nScale = 1.5\nBad = fast\nCount = 3\nOn = true\nList = 10.5, 11\n";

        [Theory]
        [InlineData("en-US")]
        [InlineData("pt-BR")]
        [InlineData("de-DE")]
        public void ReadsDecimalsInAnyCulture(string culture)
        {
            Culture.Run(culture, () => WithIni(Text, ini =>
            {
                Assert.Equal(1.5f, ini.GetValue("A", "Scale", 0f));
                Assert.Equal(1.5, ini.GetValue("A", "Scale", 0.0));
            }));
        }

        [Fact]
        public void FallsBackWhenMissingOrUnreadable()
        {
            WithIni(Text, ini =>
            {
                Assert.Equal(2f, ini.GetValue("A", "Bad", 2f));
                Assert.Equal(2f, ini.GetValue("A", "Missing", 2f));
                Assert.Equal(2f, ini.GetValue("Missing", "Scale", 2f));
            });
        }

        [Theory]
        [InlineData("NaN")]
        [InlineData("Infinity")]
        [InlineData("-Infinity")]
        public void FallsBackWhenNotFinite(string text)
        {
            WithIni("[A]\nScale = " + text + "\n", ini =>
            {
                Assert.Equal(2f, ini.GetValue("A", "Scale", 2f));
                Assert.Equal(2.0, ini.GetValue("A", "Scale", 2.0));
            });
        }

        [Fact]
        public void ReadsOtherTypes()
        {
            WithIni(Text, ini =>
            {
                Assert.Equal(3, ini.GetValue("A", "Count", 0));
                Assert.True(ini.GetValue("A", "On", false));
                Assert.Equal("10.5, 11", ini.GetValue("A", "List", ""));
            });
        }

        internal static void WithIni(string text, System.Action<IniFile> test)
        {
            using (var dir = new TempDir())
            {
                string path = dir.File("DriftPhysicsV.ini");
                File.WriteAllText(path, text);
                test(IniFile.Load(path));
            }
        }
    }
}
