using Xunit;

namespace DriftPhysics.Tests
{
    public class StabilityAssistTests
    {
        [Theory]
        [InlineData("0")]
        [InlineData("-30")]
        public void FullSpeedStaysAboveZero(string text)
        {
            IniFileTests.WithIni("[StabilityAssist]\nFullSpeed = " + text + "\n",
                ini => Assert.True(StabilityAssistSettings.Read(ini, "StabilityAssist", "", null).FullSpeed > 0f));
        }
    }
}
