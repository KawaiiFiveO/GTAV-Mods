using System.Linq;
using Xunit;

namespace DriftPhysics.Tests
{
    public class BridgeDataTests
    {
        [Fact]
        public void StartsWithMagicVersionAndFlags()
        {
            byte[] bytes = new BridgeData { Flags = BridgeFlags.DashCam | BridgeFlags.TestDrop }.Encode();
            Assert.Equal(BridgeData.Magic, bytes.Take(3));
            Assert.Equal(BridgeData.Version, bytes[3]);
            Assert.Equal((byte)(BridgeFlags.DashCam | BridgeFlags.TestDrop), bytes[4]);
        }

        [Fact]
        public void FovsInHundredthsHighByteFirst()
        {
            byte[] bytes = new BridgeData { RenderFov = 95f, FisheyeFov = 115.5f }.Encode();
            Assert.Equal(9500, bytes[6] << 8 | bytes[7]);
            Assert.Equal(11550, bytes[8] << 8 | bytes[9]);
        }

        [Theory]
        [InlineData(-5f, 0)]
        [InlineData(float.NaN, 0)]
        [InlineData(1000f, 65535)]
        public void FovOutOfRangeIsHeldToTwoBytes(float fov, int expected)
        {
            byte[] bytes = new BridgeData { RenderFov = fov }.Encode();
            Assert.Equal(expected, bytes[6] << 8 | bytes[7]);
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
        [InlineData(266, 89)]
        public void BlocksHoldThreeBytes(int bytes, int blocks)
        {
            Assert.Equal(blocks, BridgeData.Blocks(bytes));
        }
    }
}
