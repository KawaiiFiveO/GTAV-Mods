using Xunit;

namespace DriftPhysics.Tests
{
    public class PadComboTests
    {
        /// <summary>Feeds frames of two buttons' states, first then last; returns the last frame's Counts.</summary>
        static bool Run(bool ordered, params (bool First, bool Last)[] frames)
        {
            var combo = new PadCombo();
            bool counts = false;
            foreach (var (first, last) in frames)
            {
                counts = combo.Update(new[] { first, last }, ordered);
            }
            return counts;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FirstThenLastCounts(bool ordered)
        {
            Assert.True(Run(ordered, (true, false), (true, true)));
        }

        [Fact]
        public void LastThenFirstCountsOnlyUnordered()
        {
            Assert.True(Run(false, (false, true), (true, true)));
            Assert.False(Run(true, (false, true), (true, true)));
        }

        [Fact]
        public void PressingLastAgainCounts()
        {
            Assert.True(Run(true, (false, true), (true, true), (true, false), (true, true)));
        }

        [Fact]
        public void BothInOneFrameCount()
        {
            Assert.True(Run(true, (false, false), (true, true)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ReleasingAnyButtonStops(bool ordered)
        {
            Assert.False(Run(ordered, (true, false), (true, true), (false, true)));
            Assert.False(Run(true, (true, false), (true, true), (false, true), (true, true)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ButtonsStayTakenUntilReleased(bool ordered)
        {
            var combo = new PadCombo();
            combo.Update(new[] { true, false }, ordered);
            Assert.False(combo.Taken(1));
            combo.Update(new[] { true, true }, ordered);
            combo.Update(new[] { false, true }, ordered);
            Assert.False(combo.Counts);
            Assert.True(combo.Taken(1));
            Assert.False(combo.Taken(0));
            combo.Update(new[] { false, false }, ordered);
            Assert.False(combo.Taken(1));
        }

        [Fact]
        public void ButtonsHeldBeforeAnOrderedComboArentTaken()
        {
            var combo = new PadCombo();
            combo.Update(new[] { false, true }, true);
            combo.Update(new[] { true, true }, true);
            Assert.False(combo.Taken(0));
            Assert.False(combo.Taken(1));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void LastButtonIsBlockedBeforeItsPressCompletesTheCombo(bool ordered)
        {
            var combo = new PadCombo();
            bool[] firstHeld = { true, false };
            combo.Update(firstHeld, ordered);
            Assert.True(combo.Blocks(firstHeld, 1, ordered));
            bool[] both = { true, true };
            combo.Update(both, ordered);
            Assert.True(combo.Blocks(both, 1, ordered));
        }

        [Fact]
        public void LastButtonHeldFirstIsntBlockedInOrder()
        {
            var combo = new PadCombo();
            combo.Update(new[] { false, true }, true);
            bool[] both = { true, true };
            combo.Update(both, true);
            Assert.False(combo.Blocks(both, 1, true));
            Assert.True(combo.Blocks(both, 1, false));
        }

        [Fact]
        public void FirstButtonIsntBlockedBeforeItsPressInOrder()
        {
            var combo = new PadCombo();
            bool[] lastHeld = { false, true };
            combo.Update(lastHeld, true);
            Assert.False(combo.Blocks(lastHeld, 0, true));
            Assert.True(combo.Blocks(lastHeld, 0, false));
        }

        [Fact]
        public void SingleButtonIsAlwaysBlocked()
        {
            var combo = new PadCombo();
            bool[] up = { false };
            combo.Update(up, true);
            Assert.True(combo.Blocks(up, 0, true));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SingleButtonCountsWhileHeld(bool ordered)
        {
            var combo = new PadCombo();
            Assert.True(combo.Update(new[] { true }, ordered));
            Assert.True(combo.Update(new[] { true }, ordered));
            Assert.False(combo.Update(new[] { false }, ordered));
        }
    }
}
