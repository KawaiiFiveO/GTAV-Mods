using System;
using System.Drawing;
using System.Linq;
using Xunit;

namespace DriftPhysics.Tests
{
    public class HudAreasTests
    {
        static readonly float[] Two = { 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.1f, 0.05f };

        [Fact]
        public void ReadsEachPanel()
        {
            RectangleF[] panels = HudAreas.Panels(Two, 100, 100);
            Assert.Equal(2, panels.Length);
            Assert.Equal(0.1f, panels[0].X, 4);
            Assert.Equal(0.2f, panels[0].Y, 4);
            Assert.Equal(0.3f, panels[0].Width, 4);
            Assert.Equal(0.4f, panels[0].Height, 4);
            Assert.Equal(0.5f, panels[1].X, 4);
            Assert.Equal(0.05f, panels[1].Height, 4);
        }

        [Fact]
        public void PanelsEndSoonAfterTheirFrame()
        {
            for (int age = 0; age <= HudAreas.MaxAge; age++)
            {
                Assert.Equal(2, HudAreas.Panels(Two, 100, 100 + age).Length);
            }
            Assert.Empty(HudAreas.Panels(Two, 100, 101 + HudAreas.MaxAge));
            Assert.Empty(HudAreas.Panels(Two, int.MaxValue, int.MinValue));
        }

        [Fact]
        public void OtherDataGivesNone()
        {
            Assert.Empty(HudAreas.Panels(null, null, 0));
            Assert.Empty(HudAreas.Panels(Two, null, 0));
            Assert.Empty(HudAreas.Panels(Two, 100L, 100));
            Assert.Empty(HudAreas.Panels(Two.Select(v => (double)v).ToArray(), 100, 100));
            Assert.Empty(HudAreas.Panels(Two.Take(7).ToArray(), 100, 100));
            Assert.Empty(HudAreas.Panels(Array.Empty<float>(), 100, 100));
        }

        [Fact]
        public void ReadsNoMoreThanTheBridgeHolds()
        {
            float[] many = Enumerable.Repeat(Two, BridgeData.MaxPanels).SelectMany(v => v).ToArray();
            Assert.Equal(BridgeData.MaxPanels, HudAreas.Panels(many, 100, 100).Length);
        }

        [Theory]
        [InlineData(-0.1f, 0.9f, 0.3f, 0.5f, 0f, 0.9f, 0.2f, 0.1f)]
        [InlineData(0.5f, 0.5f, -0.1f, 0.1f, 0f, 0f, 0f, 0f)]
        [InlineData(1.5f, 0f, 0.1f, 0.1f, 0f, 0f, 0f, 0f)]
        [InlineData(float.NaN, 0f, 0.1f, 0.1f, 0f, 0f, 0f, 0f)]
        [InlineData(0f, 0f, 0.1f, float.NaN, 0f, 0f, 0f, 0f)]
        public void KeepsThePartOnTheScreen(float left, float top, float width, float height, float x, float y, float w, float h)
        {
            RectangleF panel = HudAreas.Panels(new[] { left, top, width, height }, 100, 100).Single();
            Assert.Equal(x, panel.X, 4);
            Assert.Equal(y, panel.Y, 4);
            Assert.Equal(w, panel.Width, 4);
            Assert.Equal(h, panel.Height, 4);
        }

        [Fact]
        public void GaugeIsCenteredInItsArea()
        {
            RectangleF area = HudAreas.Around(640f, 580f, 72f, 1280f, 720f);
            Assert.Equal(0.5f, area.X + area.Width / 2f, 4);
            Assert.Equal(580f / 720f, area.Y + area.Height / 2f, 4);
            Assert.Equal(0.2f, area.Height, 4);
            Assert.Equal(area.Height * 720f, area.Width * 1280f, 2);
        }
    }
}
