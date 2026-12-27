using System;
using Xunit;

namespace DriftPhysics.Tests
{
    public class DriftLampTests
    {
        const float Dt = 1f / 120f;

        /// <summary>Runs the lamp for seconds; returns the lowest and highest light in the last second of it.</summary>
        static (float Low, float High) Run(DriftLampState lamp, float seconds, bool drift, DriftBoostResult boost = default)
        {
            float low = 1f, high = 0f;
            int frames = (int)Math.Round(seconds / Dt);
            for (int i = 0; i < frames; i++)
            {
                lamp.Update(Dt, drift, boost);
                Assert.InRange(lamp.Light, 0f, 1f);
                Assert.InRange(lamp.Gold, 0f, 1f);
                if ((frames - i) * Dt <= 1f)
                {
                    low = Math.Min(low, lamp.Light);
                    high = Math.Max(high, lamp.Light);
                }
            }
            return (low, high);
        }

        [Fact]
        public void IsOffWithNoDrift()
        {
            var lamp = new DriftLampState();
            Assert.Equal((0f, 0f), Run(lamp, 1f, false));
            Assert.Equal(0f, lamp.Bar);
        }

        [Fact]
        public void FlashesBlueWhileDrifting()
        {
            var lamp = new DriftLampState();
            var (low, high) = Run(lamp, 2f, true, new DriftBoostResult { Charge = 0.6f });
            Assert.True(high > 0.95f && low < 0.5f, $"{low} to {high}");
            Assert.Equal(0f, lamp.Gold);
            Assert.Equal(0.6f, lamp.Bar);
        }

        [Fact]
        public void IsSteadyGoldDuringTheBoost()
        {
            var lamp = new DriftLampState();
            Run(lamp, 1f, true, new DriftBoostResult { Charge = 1f });
            var boost = new DriftBoostResult { Left = 0.8f, Torque = 0.1f };
            Run(lamp, 0.3f, false, boost);
            Assert.Equal((1f, 1f), Run(lamp, 0.5f, false, boost));
            Assert.Equal(1f, lamp.Gold);
            Assert.Equal(0.8f, lamp.Bar);
        }

        [Fact]
        public void StaysLitBetweenTheDriftAndItsBoost()
        {
            var lamp = new DriftLampState();
            Run(lamp, 1f, true, new DriftBoostResult { Charge = 1f });
            var (low, _) = Run(lamp, 0.5f, false, new DriftBoostResult { Charge = 1f });
            Assert.True(low >= DriftLampState.PulseLow - 1e-3f, $"{low}");
            Assert.Equal(0f, lamp.Gold);
            Run(lamp, 1f, false);
            Assert.Equal(0f, lamp.Light);
        }

        [Fact]
        public void GoesOutInGoldAfterTheBoost()
        {
            var lamp = new DriftLampState();
            Run(lamp, 0.5f, false, new DriftBoostResult { Left = 1f });
            lamp.Update(Dt, false, default);
            Assert.True(lamp.Light > 0f && lamp.Gold == 1f, $"light {lamp.Light}, gold {lamp.Gold}");
        }
    }
}
