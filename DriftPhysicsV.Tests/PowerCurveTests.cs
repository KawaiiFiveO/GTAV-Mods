using DriftPhysics;
using Xunit;

namespace DriftPhysics.Tests
{
    public class PowerCurveTests
    {
        const float Dt = 1f / 60f;

        static void Run(PowerCurve c, PowerSettings s, float revs, float throttle, float seconds)
        {
            for (float t = 0f; t < seconds - Dt / 2f; t += Dt)
            {
                c.Update(s, revs, throttle, true, Dt);
            }
        }

        [Fact]
        public void WithoutTurboTorqueFollowsRevs()
        {
            var s = new PowerSettings();
            var c = new PowerCurve();
            Assert.Equal(s.LowRevTorque, c.Update(s, PowerCurve.IdleRevs, 1f, false, Dt), 4);
            Assert.Equal(1f, c.Update(s, s.PeakRevs, 1f, false, Dt), 4);
            Assert.Equal(s.HighRevTorque, c.Update(s, 1f, 1f, false, Dt), 4);
            float last = 0f;
            for (float revs = PowerCurve.IdleRevs; revs <= s.PeakRevs; revs += 0.01f)
            {
                float torque = c.Update(s, revs, 1f, false, Dt);
                Assert.True(torque >= last, $"{torque} at {revs} revs, below {last}");
                last = torque;
            }
        }

        [Fact]
        public void TurboBuildsBoostInSpoolTime()
        {
            var s = new PowerSettings();
            var c = new PowerCurve();
            Assert.Equal(s.OffBoostTorque, c.Update(s, s.BoostRevs, 0f, true, Dt), 4);
            Run(c, s, s.BoostRevs, 1f, s.SpoolTime - 2f * Dt);
            Assert.True(c.Boost < 1f, $"{c.Boost} before SpoolTime");
            Run(c, s, s.BoostRevs, 1f, 3f * Dt);
            Assert.Equal(1f, c.Boost);
            Assert.Equal(s.BoostTorque, c.Torque, 4);
        }

        [Fact]
        public void NoBoostBelowItsRevs()
        {
            var s = new PowerSettings();
            var c = new PowerCurve();
            Run(c, s, s.BoostRevs - PowerCurve.BoostBuild - 0.01f, 1f, s.SpoolTime * 2f);
            Assert.Equal(0f, c.Boost);
            Assert.Equal(s.OffBoostTorque, c.Torque, 4);
        }

        [Fact]
        public void LiftDropsBoostInDropTime()
        {
            var s = new PowerSettings();
            var c = new PowerCurve();
            Run(c, s, 1f, 1f, s.SpoolTime * 2f);
            Assert.Equal(1f, c.Boost);
            Run(c, s, 1f, 0f, s.DropTime - 2f * Dt);
            Assert.True(c.Boost > 0f, $"{c.Boost} before DropTime");
            Run(c, s, 1f, 0f, 3f * Dt);
            Assert.Equal(0f, c.Boost);
        }
    }
}
