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

        [Fact]
        public void DriftBoostIsAFloorForSlidePower()
        {
            var power = new SlidePower { DriftBoost = 1f };
            Assert.Equal(2f, power.Combine(1f), 4);
            Assert.Equal(2f, power.Combine(1.5f), 4);
            Assert.Equal(3f, power.Combine(3f), 4);
        }

        [Fact]
        public void NitroAddsToDriftBoostUpToTheCap()
        {
            var power = new SlidePower { DriftBoost = 1f, Nitro = 1.5f };
            Assert.Equal(2.5f, power.Combine(1f), 4);
            power.DriftBoost = power.MaxTorqueMultiplier;
            Assert.Equal(power.MaxTorqueMultiplier, power.Combine(1f), 4);
        }

        [Fact]
        public void PowerScaleAndRealisticPowerScaleDriftBoost()
        {
            var power = new SlidePower { DriftBoost = 1f, PowerScale = 0.5f, Power = 0.8f };
            Assert.Equal(0.8f * 1.5f, power.Combine(1f), 4);
        }
    }
}
