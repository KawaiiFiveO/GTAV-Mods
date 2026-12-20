using Xunit;

namespace DriftPhysics.Tests
{
    public class GearSelectorTests
    {
        const int Top = 6;

        static GearSelector Selector(ReverseMode reverse, int gear)
        {
            var s = new GearSelector { Reverse = reverse };
            s.Update(gear, Top, 0f, 0);
            return s;
        }

        [Fact]
        public void StartsInTheGamesForwardGear()
        {
            Assert.Equal(3, Selector(ReverseMode.Brake, 3).Gear);
            Assert.False(Selector(ReverseMode.Brake, 3).Shifted);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(20f)]
        public void StartsInFirstOverTheGamesReverseUnlessRollingBack(float forwardSpeed)
        {
            var s = new GearSelector();
            Assert.Equal(1, s.Update(0, Top, forwardSpeed, 0));
            s.Reset();
            Assert.Equal(0, s.Update(0, Top, -GearSelector.ReverseSpeed - 1f, 0));
        }

        [Fact]
        public void BrakeModeKeepsFirstOverTheGamesReverseAtSpeed()
        {
            GearSelector s = Selector(ReverseMode.Brake, 1);
            Assert.Equal(1, s.Update(0, Top, GearSelector.ReverseSpeed + 5f, 0));
        }

        [Fact]
        public void HoldsItsGearOverTheGames()
        {
            GearSelector s = Selector(ReverseMode.Brake, 2);
            Assert.Equal(2, s.Update(1, Top, 10f, 0));
            Assert.Equal(2, s.Update(3, Top, 30f, 0));
        }

        [Fact]
        public void ShiftsOneGearAtATimeUpToTheTop()
        {
            GearSelector s = Selector(ReverseMode.Brake, 1);
            for (int gear = 2; gear <= Top; gear++)
            {
                Assert.Equal(gear, s.Update(gear - 1, Top, 10f, 1));
                Assert.True(s.Shifted);
            }
            Assert.Equal(Top, s.Update(Top, Top, 10f, 1));
            Assert.False(s.Shifted);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void DownFromFirstHasNoNeutral(int reverse)
        {
            GearSelector s = Selector((ReverseMode)reverse, 1);
            Assert.Equal(1, s.Update(1, Top, 10f, -1));
            Assert.False(s.Shifted);
        }

        [Fact]
        public void ShiftModeShiftsIntoReverseWhenStopped()
        {
            GearSelector s = Selector(ReverseMode.Shift, 1);
            Assert.Equal(0, s.Update(1, Top, 0.5f, -1));
            Assert.True(s.Shifted);
            Assert.Equal(1, s.Update(0, Top, -2f, 1));
        }

        [Fact]
        public void ShiftModeHoldsOverTheGamesReverse()
        {
            GearSelector s = Selector(ReverseMode.Shift, 1);
            Assert.Equal(1, s.Update(0, Top, 0f, 0));
            s.Update(1, Top, 0.5f, -1);
            Assert.Equal(0, s.Update(1, Top, 0f, 0));
        }

        [Fact]
        public void BrakeModeFollowsTheGamesReverse()
        {
            GearSelector s = Selector(ReverseMode.Brake, 1);
            Assert.Equal(0, s.Update(0, Top, 0f, 0));
            Assert.False(s.Shifted);
            Assert.Equal(1, s.Update(1, Top, 0f, 0));
            Assert.Equal(1, s.Update(1, Top, 0.5f, -1));
        }

        [Fact]
        public void BrakeModeKeepsHigherGearsOverTheGamesReverse()
        {
            GearSelector s = Selector(ReverseMode.Brake, 3);
            Assert.Equal(3, s.Update(0, Top, 0f, 0));
        }

        [Theory]
        [InlineData(0, 1, false)]
        [InlineData(0, 2, true)]
        [InlineData(1, 1, true)]
        [InlineData(1, 3, true)]
        public void HoldsStillOnTheBrakeInGearsWithNoReverse(int reverse, int gear, bool holds)
        {
            GearSelector s = Selector((ReverseMode)reverse, gear);
            Assert.Equal(holds ? StillPedal.Brake : StillPedal.None, s.HoldsStill(0f, 0f, 1f));
            Assert.Equal(StillPedal.None, s.HoldsStill(0f, 1f, 0f));
            Assert.Equal(StillPedal.None, s.HoldsStill(GearSelector.ReverseSpeed + 1f, 0f, 1f));
        }

        [Fact]
        public void ShiftModeReverseHoldsStillOnTheThrottleAndBacksUpOnTheBrake()
        {
            GearSelector s = Selector(ReverseMode.Shift, 1);
            s.Update(1, Top, 0f, -1);
            Assert.Equal(0, s.Gear);
            Assert.Equal(StillPedal.Throttle, s.HoldsStill(0f, 1f, 0f));
            Assert.Equal(StillPedal.None, s.HoldsStill(0f, 0f, 1f));
            Assert.Equal(StillPedal.None, s.HoldsStill(-GearSelector.ReverseSpeed - 1f, 1f, 0f));
        }

        [Fact]
        public void FollowsAReplaysGear()
        {
            GearSelector s = Selector(ReverseMode.Brake, 2);
            s.Follow(4);
            Assert.Equal(4, s.Gear);
            Assert.True(s.Shifted);
            s.Follow(4);
            Assert.False(s.Shifted);
        }

        [Fact]
        public void ResetStartsOverFromTheGamesGear()
        {
            GearSelector s = Selector(ReverseMode.Brake, 4);
            s.Reset();
            Assert.Equal(2, s.Update(2, Top, 10f, 0));
        }
    }
}
