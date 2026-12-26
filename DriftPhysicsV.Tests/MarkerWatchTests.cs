using DriftPhysics;
using Xunit;

namespace DriftPhysics.Tests
{
    public class MarkerWatchTests
    {
        /// <summary>Frames with a marker in each, from a count.</summary>
        static int Seen(MarkerWatch watch, int frames, int count)
        {
            for (int i = 0; i < frames; i++)
            {
                watch.Update(true, ++count);
            }
            return count;
        }

        [Fact]
        public void EffectsRunAtTheMarkerOnceTheBridgeIsBeforeIt()
        {
            var watch = new MarkerWatch();
            watch.Update(true, 5);
            Assert.Equal(MarkerMode.Watch, watch.Mode);
            int count = 5, frames = 0;
            while (!watch.BeforeHud && frames++ < 10 * MarkerWatch.FramesOn)
            {
                watch.Update(true, ++count);
            }
            Assert.Equal(MarkerWatch.FramesOn, frames);
            // Frames drawn with the bridge at the end are still under way.
            Assert.Equal(MarkerMode.Watch, watch.Mode);
            count = Seen(watch, MarkerWatch.Lead, count);
            Assert.True(watch.BeforeHud);
            Assert.Equal(MarkerMode.Run, watch.Mode);
        }

        [Fact]
        public void WithoutMarkersEffectsStayAtTheEnd()
        {
            var watch = new MarkerWatch();
            for (int i = 0; i < 10 * MarkerWatch.FramesOn; i++)
            {
                watch.Update(true, 7);
                Assert.False(watch.BeforeHud);
                Assert.Equal(MarkerMode.Watch, watch.Mode);
            }
        }

        [Fact]
        public void ShortGapsChangeNothingAndLongOnesTurnItOff()
        {
            var watch = new MarkerWatch();
            watch.Update(true, 0);
            int count = Seen(watch, MarkerWatch.FramesOn + MarkerWatch.Lead + 1, 0);
            for (int i = 1; i < MarkerWatch.FramesOff; i++)
            {
                watch.Update(true, count);
                Assert.True(watch.Mode == MarkerMode.Run, $"missed {i}");
            }
            watch.Update(true, count);
            Assert.False(watch.BeforeHud);
            Assert.Equal(MarkerMode.Watch, watch.Mode);
            Seen(watch, MarkerWatch.FramesOn + MarkerWatch.Lead + 1, count);
            Assert.Equal(MarkerMode.Run, watch.Mode);
        }

        [Fact]
        public void EveryOtherFrameCountsAsSeen()
        {
            var watch = new MarkerWatch();
            for (int i = 0; i < 2 * (MarkerWatch.FramesOn + MarkerWatch.Lead + 1); i++)
            {
                watch.Update(true, i / 2);
            }
            Assert.Equal(MarkerMode.Run, watch.Mode);
        }

        [Fact]
        public void OffAtOnceWhenNotWanted()
        {
            var watch = new MarkerWatch();
            watch.Update(true, 0);
            int count = Seen(watch, MarkerWatch.FramesOn + MarkerWatch.Lead + 1, 0);
            watch.Update(false, count);
            Assert.False(watch.BeforeHud);
            Assert.Equal(MarkerMode.Off, watch.Mode);
            // Markers of another script's time don't count.
            watch.Update(false, count + 100);
            watch.Update(true, count + 100);
            Assert.Equal(MarkerMode.Watch, watch.Mode);
            Assert.False(watch.BeforeHud);
        }
    }
}
