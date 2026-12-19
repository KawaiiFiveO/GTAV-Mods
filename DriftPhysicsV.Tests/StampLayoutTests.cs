using System.Drawing;
using Xunit;

namespace DriftPhysics.Tests
{
    public class StampLayoutTests
    {
        const float Advance = 0.01f, Baseline = 0.98f, Cap = 0.015f;

        static RectangleF Area(string[] lines, params float[] lefts) => StampLayout.TextArea(lines, lefts, Advance, Baseline, Cap);

        [Fact]
        public void TextAreaSpansEveryLine()
        {
            RectangleF area = Area(new[] { "025MPH", "LABEL", "09:38" }, 0.1f, 0.4f, 0.8f);
            Assert.Equal(0.1f, area.Left, 4);
            Assert.Equal(0.85f, area.Right, 4);
            Assert.True(area.Top < Baseline - Cap && area.Bottom > Baseline);
        }

        [Fact]
        public void EmptyLinesAreLeftOut()
        {
            RectangleF area = Area(new[] { "", "LABEL", "" }, 0.1f, 0.4f, 0.9f);
            Assert.Equal(0.4f, area.Left, 4);
            Assert.Equal(0.45f, area.Right, 4);
        }

        [Fact]
        public void NoTextHasNoArea()
        {
            Assert.Equal(RectangleF.Empty, Area(new[] { "", "", "" }, 0.1f, 0.5f, 0.9f));
        }

        [Fact]
        public void TextPastTheScreenIsNarrowerThanAStrip()
        {
            RectangleF area = Area(new[] { new string('0', 200) }, -0.5f);
            Assert.Equal(0f, area.Left);
            Assert.Equal(StampLayout.WidestText, area.Width);
        }
    }
}
