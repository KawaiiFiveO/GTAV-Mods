using System;
using Xunit;

namespace DriftPhysics.Tests
{
    public class StampExportTests
    {
        [Theory]
        [InlineData(0.0, "00:00:00,000")]
        [InlineData(61.25, "00:01:01,250")]
        [InlineData(3723.0004, "01:02:03,000")]
        public void SrtTimes(double seconds, string text)
        {
            Assert.Equal(text, StampExport.SrtTime(seconds));
        }

        [Fact]
        public void SrtCueHasNumberTimesAndText()
        {
            Assert.Equal("3\r\n00:00:02,000 --> 00:00:03,000\r\n025MPH   DPV V180R\r\n\r\n", StampExport.SrtCue(3, 2.0, 3.0, "025MPH   DPV V180R"));
        }

        [Fact]
        public void TextLeavesOutEmptyParts()
        {
            Assert.Equal("a   c", StampExport.Text(new[] { "a", "", "c" }));
        }

        [Theory]
        [InlineData("pt-BR")]
        [InlineData("th-TH")]
        public void CsvRowMatchesItsHeaderInEveryCulture(string culture)
        {
            Culture.Run(culture, () =>
            {
                string row = StampExport.CsvRow(new DateTime(2025, 6, 29, 21, 38, 22, 500), 1.5, new DateTime(2025, 6, 29, 9, 0, 0),
                    10f, 315f, 100f, -50f, 9.5f, new StampDrive(3, 0.8125f, 1f, 0.25f, 0.5f, -1.25f));
                Assert.Equal(StampExport.CsvHeader.Split(',').Length, row.Split(',').Length);
                Assert.StartsWith("2025-06-29T21:38:22.500,1.500,2025-06-29,09:00:00,36.00,22.37,45.0,NE,", row);
                Assert.EndsWith(",34.20,3,0.813,1.00,0.25,0.50,-1.25", row);
            });
        }
    }
}
