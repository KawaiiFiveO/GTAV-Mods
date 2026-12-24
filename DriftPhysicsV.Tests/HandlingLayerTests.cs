using System;
using System.IO;
using Xunit;

namespace DriftPhysics.Tests
{
    public class HandlingLayerTests
    {
        const float DriftLock = 65f;
        static readonly HandlingLayer.Weighting Heavy = new HandlingLayer.Weighting { BrakeMost = 0.2f, Clutch = 0.5f };

        [Fact]
        public void HeavyWhileAnAssistHoldsTheLockKeepsADriftTune()
        {
            using (var handling = new FakeHandling(("fSteeringLock", DriftLock)))
            {
                byte[] loaded = handling.Bytes;
                var layer = new HandlingLayer(new[] { handling.Address });
                Apply(layer);
                Assert.Equal(HandlingPolicy.None, layer.PolicyOf(handling.Address));

                layer.Keep(handling.Address);
                var steeringLock = new HandlingOverride(0x80, 0x84);
                steeringLock.Track(handling.Address);
                steeringLock.Set(30f * MathUtil.Rad);
                layer.Weigh(handling.Address, Heavy);

                // Reload settings: the assists let go, then the policies apply again.
                steeringLock.Restore();
                Apply(layer);
                Assert.Equal(HandlingPolicy.None, layer.PolicyOf(handling.Address));

                layer.RestoreAll();
                Assert.Equal(loaded, handling.Bytes);
            }
        }

        [Fact]
        public void HeavyLimitsBrakesAndClutchAndGoesBack()
        {
            using (var handling = new FakeHandling())
            {
                byte[] loaded = handling.Bytes;
                float up = handling["fClutchChangeRateScaleUpShift"], down = handling["fClutchChangeRateScaleDownShift"];
                var layer = new HandlingLayer(new[] { handling.Address });

                layer.Weigh(handling.Address, Heavy);
                Assert.Equal(Heavy.BrakeMost, handling["fBrakeForce"]);
                Assert.Equal(up * Heavy.Clutch, handling["fClutchChangeRateScaleUpShift"]);
                Assert.Equal(down * Heavy.Clutch, handling["fClutchChangeRateScaleDownShift"]);

                layer.Weigh(handling.Address, HandlingLayer.Weighting.None);
                Assert.Equal(loaded, handling.Bytes);
            }
        }

        [Fact]
        public void HeavyFollowsThePlayerToAnotherHandling()
        {
            using (var first = new FakeHandling())
            using (var second = new FakeHandling())
            {
                byte[] loaded = first.Bytes;
                var layer = new HandlingLayer(new[] { first.Address, second.Address });
                layer.Weigh(first.Address, Heavy);
                layer.Weigh(second.Address, Heavy);
                Assert.Equal(loaded, first.Bytes);
                Assert.Equal(Heavy.BrakeMost, second["fBrakeForce"]);
            }
        }

        /// <summary>Applies the policies of an INI with no settings, where vanilla handlings get the rules.</summary>
        static void Apply(HandlingLayer layer)
        {
            using (var dir = new TempDir())
            {
                string path = dir.File("DriftPhysicsV.ini");
                File.WriteAllText(path, "");
                layer.Apply(Config.Load(path));
            }
        }
    }
}
