using System.Collections.Generic;
using Xunit;

namespace DriftPhysics.Tests
{
    public class OverlayChoicesTests
    {
        [Theory]
        [InlineData(true, true, "Off,Gauge,Minimal,Full")]
        [InlineData(true, false, "Off,Gauge,Minimal")]
        [InlineData(false, true, "Off,Minimal,Full")]
        [InlineData(false, false, "Off,Minimal")]
        public void KeyGoesThroughTheMenusChoices(bool gauge, bool debug, string expected)
        {
            Assert.Equal(expected, string.Join(",", OverlayChoices.All(gauge, debug, OverlayMode.Off)));
            var seen = new List<OverlayMode>();
            OverlayMode shown = OverlayMode.Off;
            do
            {
                seen.Add(shown);
                shown = OverlayChoices.Next(gauge, debug, shown);
            }
            while (shown != OverlayMode.Off && seen.Count < 10);
            Assert.Equal(expected, string.Join(",", seen));
        }

        [Fact]
        public void TheOneShownIsAlwaysAChoice()
        {
            Assert.Contains(OverlayMode.Gauge, OverlayChoices.All(false, false, OverlayMode.Gauge));
            Assert.Equal(OverlayMode.Minimal, OverlayChoices.Next(false, false, OverlayMode.Gauge));
        }

        [Fact]
        public void FullStartsAsMinimalWithoutDebug()
        {
            Assert.Equal(OverlayMode.Minimal, OverlayChoices.AtStart(OverlayMode.Full, false));
            Assert.Equal(OverlayMode.Full, OverlayChoices.AtStart(OverlayMode.Full, true));
            Assert.Equal(OverlayMode.Gauge, OverlayChoices.AtStart(OverlayMode.Gauge, false));
            Assert.Equal(OverlayMode.Off, OverlayChoices.AtStart(OverlayMode.Off, false));
        }
    }
}
