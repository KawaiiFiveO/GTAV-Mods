using Xunit;

namespace DriftPhysics.Tests
{
    public class DriftSetTests
    {
        [Theory]
        [InlineData("0")]
        [InlineData("-1")]
        public void FwdGripScaleStaysAboveZero(string text)
        {
            IniFileTests.WithIni("[DriftSet]\nFwdGripScale = " + text + "\n",
                ini => Assert.True(DriftSetSettings.Read(ini, "DriftSet", "", null).FwdGripScale > 0f));
        }
    }
}
