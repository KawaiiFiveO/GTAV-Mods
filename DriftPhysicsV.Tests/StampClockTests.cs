using System;
using Xunit;

namespace DriftPhysics.Tests
{
    public class StampClockTests
    {
        const float Dt = 1f / 60f;

        static void Run(StampClock clock, float seconds, Func<float, float> speed, Action<float> each = null)
        {
            for (float t = 0f; t < seconds; t += Dt)
            {
                clock.Update(speed(t), Dt);
                each?.Invoke(t);
            }
        }

        [Fact]
        public void TicksAtItsRate()
        {
            var clock = new StampClock { Rate = 2f };
            int ticks = 0;
            Run(clock, 5f, t => 10f, t => ticks += clock.Ticked ? 1 : 0);
            Assert.InRange(ticks, 10, 11);
        }

        [Fact]
        public void SpeedLagsTheCar()
        {
            var clock = new StampClock { Rate = 1f, Lag = 1f };
            // Steps from 0 to 20 m/s at 3 s.
            float changedAt = -1f;
            Run(clock, 8f, t => t < 3f ? 0f : 20f, t =>
            {
                if (changedAt < 0f && clock.Speed > 0f)
                {
                    changedAt = t;
                }
            });
            Assert.True(changedAt >= 3f + clock.Lag - 0.05f, $"changed at {changedAt} s");
            Assert.Equal(20f, clock.Speed, 3);
        }

        [Fact]
        public void HoldsBetweenTicks()
        {
            var clock = new StampClock { Rate = 1f, Lag = 0f };
            clock.Update(5f, Dt);
            Assert.True(clock.Ticked);
            clock.Update(100f, Dt);
            Assert.False(clock.Ticked);
            Assert.Equal(5f, clock.Speed);
        }

        [Fact]
        public void RestartStartsOver()
        {
            var clock = new StampClock();
            Run(clock, 3f, t => 15f);
            clock.Restart();
            clock.Update(5f, Dt);
            Assert.True(clock.Ticked);
            Assert.Equal(0f, clock.Elapsed);
            Assert.Equal(5f, clock.Speed);
        }

        [Fact]
        public void SlowMotionSlowsTheTime()
        {
            var clock = new StampClock();
            for (int i = 0; i < 120; i++)
            {
                clock.Update(0f, Dt * 0.25f);
            }
            // From the first frame, which starts the time.
            Assert.Equal(119 * Dt * 0.25f, clock.Elapsed, 4);
        }
    }
}
