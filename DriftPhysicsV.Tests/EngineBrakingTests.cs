using Xunit;

namespace DriftPhysics.Tests
{
    public class EngineBrakingTests
    {
        const float Top = 20f, Max = 4.9f;

        [Theory]
        [InlineData(0f)]
        [InlineData(10f)]
        [InlineData(Top)]
        public void NoneUpToTheGearsTopSpeed(float speed)
        {
            Assert.Equal(0f, EngineBraking.Decel(speed, Top, 1f, Max));
        }

        [Fact]
        public void RisesPastTheTopSpeedToTheMost()
        {
            float last = 0f;
            for (float over = 0.05f; over < EngineBraking.FullOver; over += 0.05f)
            {
                float decel = EngineBraking.Decel(Top * (1f + over), Top, 1f, Max);
                Assert.True(decel > last && decel < Max, $"{over} over: {decel}");
                last = decel;
            }
            Assert.Equal(Max, EngineBraking.Decel(Top * (1f + EngineBraking.FullOver), Top, 1f, Max), 4);
            Assert.Equal(Max, EngineBraking.Decel(Top * 3f, Top, 1f, Max));
        }

        [Fact]
        public void ClutchScalesIt()
        {
            Assert.Equal(Max / 2f, EngineBraking.Decel(Top * 3f, Top, 0.5f, Max));
            Assert.Equal(0f, EngineBraking.Decel(Top * 3f, Top, 0f, Max));
        }

        [Fact]
        public void UnknownTopSpeedBrakesNothing()
        {
            Assert.Equal(0f, EngineBraking.Decel(50f, 0f, 1f, Max));
            Assert.Equal(0f, EngineBraking.Decel(50f, float.NaN, 1f, Max));
        }
    }
}
