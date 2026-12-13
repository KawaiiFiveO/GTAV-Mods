using Xunit;

namespace DriftPhysics.Tests
{
    public class TaillightGlowTests
    {
        [Theory]
        [InlineData((int)GlowCars.All, true, true)]
        [InlineData((int)GlowCars.All, false, true)]
        [InlineData((int)GlowCars.Others, true, false)]
        [InlineData((int)GlowCars.Others, false, true)]
        public void OthersLeavesOutTheCameraCar(int cars, bool cameraCar, bool lit)
        {
            Assert.Equal(lit, TaillightGlow.Lights((GlowCars)cars, cameraCar));
        }

        [Fact]
        public void DarkWithTheLightsOffOrByDay()
        {
            Assert.Equal(0f, TaillightGlow.Scale(0f, false, 1f, 2.5f));
            Assert.Equal(0f, TaillightGlow.Scale(1f, true, 1f, 2.5f));
        }

        [Fact]
        public void FullAtNightAndBrakeScaleWhileBraking()
        {
            Assert.Equal(1f, TaillightGlow.Scale(0f, true, 0f, 2.5f), 4);
            Assert.Equal(2.5f, TaillightGlow.Scale(0f, true, 1f, 2.5f), 4);
        }

        [Fact]
        public void GrowsWithBrakeAndNight()
        {
            float last = 0f;
            for (float brake = 0f; brake <= 1f; brake += 0.05f)
            {
                float s = TaillightGlow.Scale(0f, true, brake, 2.5f);
                Assert.True(s >= last, $"{s} at brake {brake} after {last}");
                last = s;
            }
            Assert.InRange(TaillightGlow.Scale(0.5f, true, 0f, 2.5f), 0.49f, 0.51f);
        }
    }
}
