using System.Drawing;
using System.Linq;
using Xunit;

namespace DriftPhysics.Tests
{
    public class BridgeDataTests
    {
        const int Header = 6;

        static int Field(byte[] bytes, int index) => bytes[Header + 2 * index] << 8 | bytes[Header + 2 * index + 1];

        [Fact]
        public void StartsWithMagicVersionAndFlags()
        {
            byte[] bytes = new BridgeData { Flags = BridgeFlags.DashCam | BridgeFlags.Effects }.Encode();
            Assert.Equal(BridgeData.Magic, bytes.Take(3));
            Assert.Equal(BridgeData.Version, bytes[3]);
            Assert.Equal((byte)(BridgeFlags.DashCam | BridgeFlags.Effects), bytes[4]);
        }

        [Theory]
        [InlineData(0f, 0)]
        [InlineData(0.5f, 128)]
        [InlineData(1f, 255)]
        [InlineData(2f, 255)]
        [InlineData(float.NaN, 0)]
        public void DropFocusInTheHeadersLastByte(float focus, int value)
        {
            Assert.Equal(value, new BridgeData { DropFocus = focus }.Encode()[5]);
        }

        [Fact]
        public void HoldsEveryField()
        {
            Assert.Equal(Header + 2 * BridgeData.Fields, new BridgeData().Encode().Length);
        }

        [Fact]
        public void FovsInHundredthsHighByteFirst()
        {
            byte[] bytes = new BridgeData { RenderFov = 95f, FisheyeFov = 115.5f }.Encode();
            Assert.Equal(9500, Field(bytes, 0));
            Assert.Equal(11550, Field(bytes, 1));
        }

        [Fact]
        public void SharesSpanTheFullRange()
        {
            byte[] bytes = new BridgeData { Darkness = 1f, LampClip = 0.5f, Glare = 0f }.Encode();
            Assert.Equal(65535, Field(bytes, 2));
            Assert.InRange(Field(bytes, 3), 32767, 32768);
            Assert.Equal(0, Field(bytes, 4));
        }

        [Fact]
        public void SignedValuesAreCenteredOn32768()
        {
            byte[] bytes = new BridgeData { SideSpeed = -10f, AccelForward = 0f, AccelSide = 1.5f }.Encode();
            Assert.Equal(32768 - 1000, Field(bytes, 6));
            Assert.Equal(32768, Field(bytes, 7));
            Assert.Equal(32768 + 1500, Field(bytes, 8));
        }

        [Fact]
        public void CameraPitchThenNightLook()
        {
            byte[] bytes = new BridgeData { CameraPitch = -4.5f, NightLook = 0.5f }.Encode();
            Assert.Equal(32768 - 450, Field(bytes, 17));
            Assert.InRange(Field(bytes, 18), 32767, 32768);
        }

        [Fact]
        public void LooksRainOnTheScreenAndLookFlags()
        {
            byte[] bytes = new BridgeData
            {
                ClearDay = 1f, RainyDay = 0.5f, Night = 0.25f, NightClouds = 1f, ScreenRain = ScreenLook.MostRain, LookFlags = LookFlags.FadedBlacks,
            }.Encode();
            Assert.Equal(65535, Field(bytes, 19));
            Assert.InRange(Field(bytes, 20), 32767, 32768);
            Assert.InRange(Field(bytes, 21), 16383, 16384);
            Assert.Equal(65535, Field(bytes, 22));
            Assert.Equal((int)(ScreenLook.MostRain * 10000f), Field(bytes, 23));
            Assert.Equal((int)LookFlags.FadedBlacks, Field(bytes, 24));
        }

        [Fact]
        public void PanelsThenTheGaugeLast()
        {
            var panels = Enumerable.Range(1, BridgeData.MaxPanels + 1).Select(i => new RectangleF(0.1f * i, 0f, 0f, 1f)).ToArray();
            byte[] bytes = new BridgeData { Panels = panels, Gauge = new RectangleF(0f, 0f, 0f, 0.5f) }.Encode();
            Assert.Equal(6 + 2 * BridgeData.Fields, bytes.Length);
            for (int i = 0; i < BridgeData.MaxPanels; i++)
            {
                Assert.InRange(Field(bytes, 25 + 4 * i), 65535 * 0.1f * (i + 1) - 1f, 65535 * 0.1f * (i + 1) + 1f);
                Assert.Equal(65535, Field(bytes, 28 + 4 * i));
            }
            Assert.InRange(Field(bytes, BridgeData.Fields - 1), 32767, 32768);
        }

        [Theory]
        [InlineData(-5f, 0)]
        [InlineData(float.NaN, 0)]
        [InlineData(1000f, 65535)]
        public void OutOfRangeIsHeldToTwoBytes(float fov, int expected)
        {
            Assert.Equal(expected, Field(new BridgeData { RenderFov = fov }.Encode(), 0));
        }

        [Fact]
        public void TestBridgeAddsEveryByteInOrder()
        {
            byte[] plain = new BridgeData().Encode();
            byte[] ramp = new BridgeData { Flags = BridgeFlags.TestBridge }.Encode();
            Assert.Equal(plain.Length + 256, ramp.Length);
            for (int i = 0; i < 256; i++)
            {
                Assert.Equal(i, ramp[plain.Length + i]);
            }
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(3, 1)]
        [InlineData(4, 2)]
        [InlineData(296, 99)]
        public void BlocksHoldThreeBytes(int bytes, int blocks)
        {
            Assert.Equal(blocks, BridgeData.Blocks(bytes));
        }
    }
}
