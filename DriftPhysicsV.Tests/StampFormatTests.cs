using System;
using Xunit;

namespace DriftPhysics.Tests
{
    public class StampFormatTests
    {
        [Theory]
        [InlineData(0f, false, "000KM/H")]
        [InlineData(25f / 2.236936f, true, "025MPH")]
        [InlineData(100f / 3.6f, false, "100KM/H")]
        [InlineData(500f, false, "999KM/H")]
        [InlineData(-3f, true, "000MPH")]
        public void SpeedIsZeroPaddedWithItsUnit(float speed, bool mph, string text)
        {
            Assert.Equal(text, StampFormat.SpeedText(speed, mph));
        }

        [Theory]
        [InlineData(0f, "N 000\u00b0")]
        [InlineData(315f, "NE 045\u00b0")]
        [InlineData(90f, "W 270\u00b0")]
        [InlineData(180f, "S 180\u00b0")]
        [InlineData(0.3f, "N 000\u00b0")]
        [InlineData(-45f, "NE 045\u00b0")]
        public void CompassTurnsTheGamesHeadingClockwise(float heading, string text)
        {
            Assert.Equal(text, StampFormat.CompassText(heading));
        }

        [Fact]
        public void NorthAndEastRaiseLatitudeAndLongitude()
        {
            StampFormat.LatLon(0f, 0f, out double lat0, out double lon0);
            StampFormat.LatLon(1000f, 1000f, out double lat, out double lon);
            Assert.True(lat > lat0 && lon > lon0);
            Assert.Equal(1000.0 / 111320.0, lat - lat0, 9);
        }

        [Theory]
        [InlineData("pt-BR")]
        [InlineData("th-TH")]
        public void TextIsTheSameInEveryCulture(string culture)
        {
            var format = new StampFormat { Compass = StampPlace.Right, Coordinates = StampPlace.Left };
            var time = new DateTime(2025, 6, 29, 21, 38, 22);
            string[] expected = format.Lines(10f, 0f, 0f, 0f, time);
            Culture.Run(culture, () => Assert.Equal(expected, format.Lines(10f, 0f, 0f, 0f, time)));
            Assert.Equal("N 000\u00b0  06/29/2025 09:38:22 PM", expected[2]);
            Assert.Equal("036KM/H  N34.05220 W118.24370", expected[0]);
        }

        [Fact]
        public void DateOrderAnd24HourTime()
        {
            var time = new DateTime(2025, 6, 29, 21, 38, 22);
            Assert.Equal("29/06/2025 21:38:22", new StampFormat { DateOrder = StampDateOrder.DMY, Hour12 = false }.DateTimeText(time));
            Assert.Equal("2025/06/29 09:38:22 PM", new StampFormat { DateOrder = StampDateOrder.YMD }.DateTimeText(time));
        }

        [Fact]
        public void DefaultLayoutIsSpeedLabelAndDateTime()
        {
            string[] lines = new StampFormat().Lines(0f, 0f, 0f, 0f, new DateTime(2025, 6, 29, 9, 0, 0));
            Assert.Equal(new[] { "000KM/H", "DPV V180R", "06/29/2025 09:00:00 AM" }, lines);
        }

        [Fact]
        public void FieldsSharingAPlaceKeepTheirOrder()
        {
            var format = new StampFormat { Label = StampPlace.Left, DateTime = StampPlace.Off };
            string[] lines = format.Lines(0f, 0f, 0f, 0f, DateTime.Today);
            Assert.Equal("000KM/H  DPV V180R", lines[0]);
            Assert.Equal("", lines[1]);
            Assert.Equal("", lines[2]);
        }

        [Fact]
        public void EveryStampCharacterIsInTheAtlas()
        {
            var format = new StampFormat { Compass = StampPlace.Left, Coordinates = StampPlace.Left, Mph = false };
            foreach (string line in format.Lines(30f, 123f, -2000f, 3000f, new DateTime(2025, 1, 2, 3, 4, 5)))
            {
                foreach (char ch in line)
                {
                    Assert.True(GaugeTextures.StampChars.IndexOf(ch) >= 0, $"'{ch}' in {line}");
                }
            }
        }
    }
}
