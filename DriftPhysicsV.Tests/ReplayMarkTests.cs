using DriftPhysics;
using Xunit;

namespace DriftPhysics.Tests
{
    public class ReplayMarkTests
    {
        [Theory]
        [InlineData("pt-BR")]
        [InlineData("de-DE")]
        [InlineData("th-TH")]
        public void FormatParsesBack(string culture)
        {
            Culture.Run(culture, () =>
            {
                var mark = new ReplayMark(-1234.56f, 2345.67f, 31.25f, 271.5f);
                string text = mark.Format();
                Assert.True(ReplayMark.TryParse(text, out ReplayMark back), text);
                Assert.Equal(mark.X, back.X, 2);
                Assert.Equal(mark.Y, back.Y, 2);
                Assert.Equal(mark.Z, back.Z, 2);
                Assert.Equal(mark.Heading, back.Heading, 1);
            });
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("1, 2, 3")]
        [InlineData("1, 2, 3, 4, 5")]
        [InlineData("1, two, 3, 4")]
        [InlineData("1, 2, NaN, 4")]
        [InlineData("1, 2, 3, Infinity")]
        public void RejectsOtherText(string text)
        {
            Assert.False(ReplayMark.TryParse(text, out _));
        }

        [Fact]
        public void ReadsSpacesAndDecimalPoints()
        {
            Assert.True(ReplayMark.TryParse(" -10.5 ,20,  3.25,90 ", out ReplayMark mark));
            Assert.Equal(-10.5f, mark.X);
            Assert.Equal(20f, mark.Y);
            Assert.Equal(3.25f, mark.Z);
            Assert.Equal(90f, mark.Heading);
        }
    }
}
