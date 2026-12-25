using System.IO;
using DriftPhysics;
using Xunit;

namespace DriftPhysics.Tests
{
    public class HeadlightsTests
    {
        [Fact]
        public void ButtonGoesThroughEverySettingInTheGamesOrder()
        {
            Assert.Equal(HeadlightSetting.Low, Headlights.Next(HeadlightSetting.Off));
            Assert.Equal(HeadlightSetting.High, Headlights.Next(HeadlightSetting.Low));
            Assert.Equal(HeadlightSetting.Off, Headlights.Next(HeadlightSetting.High));
        }

        [Theory]
        [InlineData(false, false, "Off")]
        [InlineData(false, true, "Off")]
        [InlineData(true, false, "Low")]
        [InlineData(true, true, "High")]
        public void StartsFromTheCarsLights(bool on, bool high, string setting)
        {
            Assert.Equal(setting, Headlights.From(on, high).ToString());
        }

        [Theory]
        [InlineData("", false, "Low")]
        [InlineData("Keep = true\nSetting = high ", true, "High")]
        [InlineData("Keep = true\nSetting = Off", true, "Off")]
        [InlineData("Setting = 7", false, "Low")]
        [InlineData("Setting = Bright", false, "Low")]
        public void LoadsTheSettingOrLow(string lines, bool keep, string setting)
        {
            using (var dir = new TempDir())
            {
                string path = dir.File("DriftPhysicsV.ini");
                File.WriteAllText(path, "[Headlights]\n" + lines + "\n");
                var lights = new Headlights();
                lights.Load(IniFile.Load(path));
                Assert.Equal(keep, lights.Keep);
                Assert.Equal(setting, lights.Setting.ToString());
            }
        }
    }
}
