using DriftPhysics;
using Xunit;

namespace DriftPhysics.Tests
{
    public class WiperClockTests
    {
        const float Dt = 1f / 60f;

        /// <summary>Runs the clock; returns the strokes started and the highest position.</summary>
        static (int strokes, float top) Run(WiperClock c, WiperSetting setting, float rain, float speed, float seconds)
        {
            int strokes = 0;
            float top = 0f, last = c.Position;
            for (float t = 0f; t < seconds - Dt / 2f; t += Dt)
            {
                c.Update(setting, rain, speed, Dt);
                Assert.InRange(c.Position, 0f, 1f);
                if (last == 0f && c.Position > 0f)
                {
                    strokes++;
                }
                top = System.Math.Max(top, c.Position);
                last = c.Position;
            }
            return (strokes, top);
        }

        [Fact]
        public void HighWipesAboutOnceASecond()
        {
            var (strokes, top) = Run(new WiperClock(), WiperSetting.High, 0f, 0f, 10f);
            float period = 2f * WiperClock.HighStroke + WiperClock.HighPause;
            Assert.InRange(strokes, (int)(10f / period) - 1, (int)(10f / period) + 1);
            Assert.True(top > 0.99f, $"top {top}");
        }

        [Fact]
        public void IntermittentPausesBetweenWipes()
        {
            var (strokes, _) = Run(new WiperClock(), WiperSetting.Intermittent, 0f, 0f, 2f * WiperClock.IntermittentPause);
            Assert.InRange(strokes, 2, 3);
        }

        [Fact]
        public void OffFinishesTheStrokeAndParks()
        {
            var c = new WiperClock();
            Run(c, WiperSetting.High, 0f, 0f, WiperClock.HighStroke);
            Assert.True(c.Position > 0.5f, $"{c.Position} mid-stroke");
            c.Update(WiperSetting.Off, 0f, 0f, Dt);
            Assert.True(c.Position > 0f, "stopped mid-stroke");
            Run(c, WiperSetting.Off, 0f, 0f, 2f * WiperClock.HighStroke);
            Assert.Equal(0f, c.Position);
            Assert.Equal(WiperSetting.Off, c.Running);
            Assert.Equal(0, Run(c, WiperSetting.Off, 0f, 0f, 5f).strokes);
        }

        [Fact]
        public void SpeedSlowsTheSweepAndKeepsThePause()
        {
            var c = new WiperClock { Speed = 0.5f };
            var (strokes, top) = Run(c, WiperSetting.High, 0f, 0f, 10f);
            float period = 2f * WiperClock.HighStroke / 0.5f + WiperClock.HighPause;
            Assert.InRange(strokes, (int)(10f / period) - 1, (int)(10f / period) + 1);
            Assert.True(top > 0.99f, $"top {top}");
        }

        [Theory]
        [InlineData((int)WiperSide.Auto, false, false)]
        [InlineData((int)WiperSide.Auto, true, true)]
        [InlineData((int)WiperSide.Normal, true, false)]
        [InlineData((int)WiperSide.Mirrored, false, true)]
        public void MirroredBySettingAndDriversSide(int side, bool driverOnRight, bool mirrored)
        {
            Assert.Equal(mirrored, WiperClock.Mirrored((WiperSide)side, driverOnRight));
        }

        [Theory]
        [InlineData(0f, 0f, (int)WiperSetting.Off)]
        [InlineData(WiperClock.AutoIntermittent, 0f, (int)WiperSetting.Intermittent)]
        [InlineData(WiperClock.AutoLow, 0f, (int)WiperSetting.Low)]
        [InlineData(WiperClock.AutoHigh, 0f, (int)WiperSetting.High)]
        [InlineData(WiperClock.AutoLow, WiperClock.AutoFast + 1f, (int)WiperSetting.High)]
        [InlineData(0f, WiperClock.AutoFast + 1f, (int)WiperSetting.Off)]
        public void AutoFollowsRainAndSpeed(float rain, float speed, int mode)
        {
            Assert.Equal((WiperSetting)mode, WiperClock.AutoMode(rain, speed));
        }
    }
}
