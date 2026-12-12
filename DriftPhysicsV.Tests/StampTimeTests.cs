using System;
using Xunit;

namespace DriftPhysics.Tests
{
    public class StampTimeTests
    {
        [Fact]
        public void RunsFromTheGameClockPastMidnight()
        {
            DateTime t = StampTime.At(new DateTime(2025, 6, 29, 15, 0, 0), 23, 59, 50, 15.7f);
            Assert.Equal(new DateTime(2025, 6, 30, 0, 0, 5), t);
        }
    }
}
