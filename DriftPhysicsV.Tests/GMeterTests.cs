using System;
using Xunit;

namespace DriftPhysics.Tests
{
    public class GMeterTests
    {
        const float Dt = 1f / 60f;

        /// <summary>Runs the meter on a car heading along +Y, right along +X, with velocity at each time, s.</summary>
        static GMeter Run(Func<float, (float x, float y)> velocity, float seconds)
        {
            var g = new GMeter();
            for (float t = 0f; t < seconds; t += Dt)
            {
                var (x, y) = velocity(t);
                g.Update(x, y, 0f, 0f, 1f, 0f, 1f, 0f, 0f, Dt);
            }
            return g;
        }

        [Fact]
        public void SpeedingUpReadsAlongTheCar()
        {
            // Half a g forward, settled after many smoothing times.
            GMeter g = Run(t => (0f, 0.5f * 9.81f * t), GMeter.SmoothTime * 10f);
            Assert.InRange(g.Long, 0.49f, 0.51f);
            Assert.InRange(g.Lat, -0.01f, 0.01f);
        }

        [Fact]
        public void BrakingReadsNegative()
        {
            GMeter g = Run(t => (0f, 40f - 9.81f * t), GMeter.SmoothTime * 10f);
            Assert.InRange(g.Long, -1.01f, -0.99f);
        }

        [Fact]
        public void PushToTheRightReadsPositiveAcross()
        {
            GMeter g = Run(t => (0.8f * 9.81f * t, 20f), GMeter.SmoothTime * 10f);
            Assert.InRange(g.Lat, 0.79f, 0.81f);
            Assert.InRange(g.Long, -0.01f, 0.01f);
        }

        [Fact]
        public void JumpInVelocityStartsAgain()
        {
            var g = new GMeter();
            for (int i = 0; i < 60; i++)
            {
                g.Update(0f, 0.5f * 9.81f * i * Dt, 0f, 0f, 1f, 0f, 1f, 0f, 0f, Dt);
            }
            // A replay's skip: 30 m/s in one frame.
            g.Update(0f, 30f, 0f, 0f, 1f, 0f, 1f, 0f, 0f, Dt);
            Assert.Equal(0f, g.Long);
            Assert.Equal(0f, g.Lat);
        }

        [Fact]
        public void FirstFrameAndPausedFramesReadNothing()
        {
            var g = new GMeter();
            g.Update(0f, 50f, 0f, 0f, 1f, 0f, 1f, 0f, 0f, Dt);
            g.Update(0f, 10f, 0f, 0f, 1f, 0f, 1f, 0f, 0f, 0f);
            Assert.Equal(0f, g.Long);
            Assert.Equal(0f, g.Lat);
        }
    }
}
