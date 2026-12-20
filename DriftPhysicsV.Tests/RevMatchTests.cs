using Xunit;

namespace DriftPhysics.Tests
{
    public class RevMatchTests
    {
        const float Dt = 1f / 60f;

        /// <summary>Revs at the end of the blip.</summary>
        static float Finish(RevMatch match)
        {
            float rpm = float.NaN;
            for (float t = 0f; match.Active && t < 1f; t += Dt)
            {
                rpm = match.Update(Dt);
            }
            return rpm;
        }

        [Fact]
        public void DownshiftRisesToTheLowerGearsRevsInBlipTime()
        {
            var match = new RevMatch();
            Assert.True(match.Start(0.5f, 1.38f, 1.96f));
            float first = match.Update(Dt);
            Assert.InRange(first, 0.5f, 0.5f * 1.96f / 1.38f);
            for (float t = Dt; t < RevMatch.BlipTime - Dt; t += Dt)
            {
                Assert.True(match.Active, $"{t} s");
                match.Update(Dt);
            }
            Assert.Equal(0.5f * 1.96f / 1.38f, Finish(match), 4);
            Assert.False(match.Active);
            Assert.True(float.IsNaN(match.Update(Dt)));
        }

        [Fact]
        public void UpshiftsAreNotMatched()
        {
            var match = new RevMatch();
            Assert.False(match.Start(0.9f, 1.96f, 1.38f));
            Assert.False(match.Active);
        }

        [Fact]
        public void BlipStopsAtTheRevLimiter()
        {
            var match = new RevMatch();
            match.Start(0.8f, 1f, 3.33f);
            Assert.Equal(RevMatch.MaxRpm, Finish(match));
        }

        [Fact]
        public void SecondDownshiftStartsFromTheFirstsTarget()
        {
            var match = new RevMatch();
            match.Start(0.4f, 1f, 1.38f);
            float rpm = match.Update(Dt);
            match.Start(rpm, 1.38f, 1.96f);
            Assert.Equal(0.4f * 1.96f, Finish(match), 4);
        }
    }
}
