using DriftPhysics;
using Xunit;

namespace DriftPhysics.Tests
{
    public class TwoStepTests
    {
        const float Dt = 1f / 60f;

        [Fact]
        public void BothPedalsAtAStandstillHoldUntilOneIsReleased()
        {
            var t = new TwoStep { On = true };
            Assert.False(t.Update(true, 0f, 1f, 0f, Dt));
            Assert.True(t.Update(true, 0f, 1f, 1f, Dt));
            Assert.True(t.Update(true, 0f, 1f, TwoStep.KeepPedal, Dt));
            Assert.False(t.Update(true, 0f, 1f, 0f, Dt));
        }

        [Fact]
        public void MovingCarsAreNotHeld()
        {
            var t = new TwoStep { On = true };
            Assert.False(t.Update(true, TwoStep.StartSpeed + 0.1f, 1f, 1f, Dt));
            Assert.True(t.Update(true, 0f, 1f, 1f, Dt));
            Assert.True(t.Update(true, TwoStep.StopSpeed - 0.1f, 1f, 1f, Dt));
            Assert.False(t.Update(true, TwoStep.StopSpeed + 0.1f, 1f, 1f, Dt));
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void OffOrUnableDoesNotHold(bool on, bool can)
        {
            Assert.False(new TwoStep { On = on }.Update(can, 0f, 1f, 1f, Dt));
        }

        [Fact]
        public void RevsBounceAroundTheLaunchRevs()
        {
            var t = new TwoStep { On = true };
            float least = 1f, most = 0f;
            for (float s = 0f; s < 2f / TwoStep.BounceRate; s += Dt / 4f)
            {
                t.Update(true, 0f, 1f, 1f, Dt / 4f);
                least = System.Math.Min(least, t.Rpm);
                most = System.Math.Max(most, t.Rpm);
                Assert.InRange(t.Rpm, TwoStep.LaunchRpm - TwoStep.Bounce - 1e-3f, TwoStep.LaunchRpm + TwoStep.Bounce + 1e-3f);
            }
            Assert.True(most - least > TwoStep.Bounce, $"{least} to {most}");
        }
    }
}
