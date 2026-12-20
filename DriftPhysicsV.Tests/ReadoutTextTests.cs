using System.Linq;
using DriftPhysics;
using Xunit;

namespace DriftPhysics.Tests
{
    public class ReadoutTextTests
    {
        [Fact]
        public void LinesSplitAtLineBreaks()
        {
            Assert.Equal(new[] { "aura 1.00", "combo 0.50", "" }, ReadoutText.Wrap("aura 1.00~n~combo 0.50~n~", 95));
        }

        [Fact]
        public void LongLinesWrapAtSpacesWithCodesWhole()
        {
            string line = string.Join("   ", Enumerable.Repeat("~r~no core~s~", 12));
            var wrapped = ReadoutText.Wrap(line, ReadoutText.MaxLine);
            Assert.True(wrapped.Count > 1);
            Assert.All(wrapped, l => Assert.True(l.Length <= ReadoutText.MaxLine));
            Assert.All(wrapped, l => Assert.Equal(l.Split('~').Length % 2, 1));
            Assert.Equal(line.Replace(" ", ""), string.Concat(wrapped).Replace(" ", ""));
        }

        [Fact]
        public void WordsLongerThanALineAreCut()
        {
            Assert.Equal(new[] { "abcd", "ef" }, ReadoutText.Wrap("abcdef", 4));
        }
    }
}
