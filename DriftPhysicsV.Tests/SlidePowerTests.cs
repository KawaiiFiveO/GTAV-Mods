using System;
using DriftPhysics;
using Xunit;

namespace DriftPhysics.Tests
{
    public class SlidePowerTests
    {
        [Fact]
        public void SlideDeadZoneShiftsSlidePower()
        {
            var s = new SlidePowerSettings();
            float speed = 10f;
            GTA.Math.Vector3 At(float degrees) => new GTA.Math.Vector3(
                speed * (float)Math.Sin(degrees * Math.PI / 180.0), speed * (float)Math.Cos(degrees * Math.PI / 180.0), 0f);
            const float dead = 5f;
            // A straight launch's slide angle adds nothing.
            Assert.True(SlidePower.Compute(s, At(3f), 0f).Multiplier > 1f);
            Assert.Equal(1f, SlidePower.Compute(s, At(3f), dead).Multiplier);
            // Past the dead zone, the same curve.
            Assert.Equal(SlidePower.Compute(s, At(10f), 0f).Multiplier, SlidePower.Compute(s, At(10f + dead), dead).Multiplier, 3);
        }
    }
}
