using DriftPhysics;
using Xunit;

namespace DriftPhysics.Tests
{
    public class GaugeDialTests
    {
        [Fact]
        public void IdleAndLimiterLandOnTheirMarks()
        {
            Assert.Equal(0f, GaugeDial.Of(0f), 4);
            Assert.Equal(GaugeDial.Idle, GaugeDial.Of(PowerCurve.IdleRevs), 4);
            Assert.Equal(GaugeTextures.Redline, GaugeDial.Of(1f), 4);
        }

        [Fact]
        public void RisesWithRpmAndStaysOnTheDial()
        {
            float last = GaugeDial.Of(-0.1f);
            Assert.Equal(0f, last);
            for (float rpm = 0f; rpm <= 1.2f; rpm += 0.01f)
            {
                float dial = GaugeDial.Of(rpm);
                Assert.True(dial >= last, $"{dial} at RPM {rpm}, below {last}");
                Assert.True(dial <= GaugeTextures.Redline, $"{dial} at RPM {rpm}");
                last = dial;
            }
        }
    }
}
