using System;
using System.Linq;
using Xunit;

namespace DriftPhysics.Tests
{
    public class StabilityAssistTests
    {
        const int FrontOffset = 0xB0, RearOffset = 0xB4;
        static readonly StabilityAssistSettings Defaults = new StabilityAssistSettings();
        static readonly GripBalanceSettings Balance = new GripBalanceSettings();
        static readonly EdgeSettings Edge = new EdgeSettings();
        /// <summary>One part alone, with the others off.</summary>
        const string StabilityOnly = "[GripBalance]\nEnabled = false\n[Edge]\nEnabled = false\n",
            BalanceOnly = "[StabilityAssist]\nEnabled = false\n[Edge]\nEnabled = false\n",
            EdgeOnly = "[StabilityAssist]\nEnabled = false\n[GripBalance]\nEnabled = false\n";

        static StabilityAssist New(string ini) => DrivenCar.Load(new StabilityAssist(), (m, file) => m.Load(file), ini);

        static float Bias(FakeHandling h, int offset) => BitConverter.ToSingle(h.Bytes, offset);

        [Theory]
        [InlineData("0")]
        [InlineData("-30")]
        public void FullSpeedStaysAboveZero(string text)
        {
            using (var h = new FakeHandling())
            {
                StabilityAssist assist = New("[StabilityAssist]\nFullSpeed = " + text + "\n");
                VehicleState car = DrivenCar.Moving(0f, 0f, h);
                assist.Update(car, true, 0f, 0f, false);
                Assert.Equal(1f, assist.Player.GripFactor);
                DrivenCar.Move(car, 20f, 30f);
                car.Gear = 0;
                assist.Update(car, true, 0f, 0f, false);
                Assert.InRange(assist.Player.GripFactor, 1f, 1f + Defaults.MaxBoost);
                Assert.InRange(Bias(h, RearOffset), 0f, 10f);
            }
        }

        [Fact]
        public void HittingACarRaisesRearGripForAWhile()
        {
            using (var h = new FakeHandling())
            {
                StabilityAssist assist = New(StabilityOnly);
                float own = Bias(h, RearOffset);
                VehicleState car = DrivenCar.Moving(20f, 10f, h);
                assist.Update(car, true, 0f, 0f, false);
                Assert.Equal(own, Bias(h, RearOffset));

                car.HitVehicle = true;
                assist.Update(car, true, 0f, 0f, false);
                car.HitVehicle = false;
                DrivenCar.Run(car, 0.7f, () => assist.Update(car, true, 0f, 0f, false));
                Assert.Equal(1f, assist.Player.Pulse);
                Assert.InRange(Bias(h, RearOffset), own * 1.001f, own * (1f + Defaults.MaxBoost) + 1e-4f);

                DrivenCar.Run(car, 1.5f, () => assist.Update(car, true, 0f, 0f, false));
                Assert.Equal(own, Bias(h, RearOffset));
            }
        }

        [Fact]
        public void HandbrakeFadesTheBoostToHalf()
        {
            using (var h = new FakeHandling())
            {
                StabilityAssist assist = New(StabilityOnly);
                VehicleState car = DrivenCar.Moving(20f, 40f, h);
                car.Gear = 0;
                assist.Update(car, true, 0f, 0f, false);
                float full = assist.Player.GripFactor - 1f;
                car.HandbrakeInput = true;
                DrivenCar.Run(car, 0.2f, () => assist.Update(car, true, 0f, 0f, false));
                Assert.Equal(full / 2f, assist.Player.GripFactor - 1f, 4);
            }
        }

        [Fact]
        public void HandbrakeTakesTheBoostAwayOnASmallSlide()
        {
            using (var h = new FakeHandling())
            {
                StabilityAssist assist = New(StabilityOnly);
                VehicleState car = DrivenCar.Moving(20f, 10f, h);
                car.Gear = 0;
                assist.Update(car, true, 0f, 0f, false);
                Assert.True(assist.Player.GripFactor > 1f);
                car.HandbrakeInput = true;
                assist.Update(car, true, 0f, 0f, false);
                Assert.Equal(1f, assist.Player.GripFactor);
            }
        }

        [Fact]
        public void UndersteerBuildsFrontGripAndLosesItAfter()
        {
            using (var h = new FakeHandling())
            {
                StabilityAssist assist = New(BalanceOnly);
                float own = Bias(h, FrontOffset);
                VehicleState car = DrivenCar.Moving(20f, 0f, h);
                float slip = Balance.FrontSlipFactor * car.PeakSlipAngle + 1f;

                // The rear slides as much: no understeer.
                DrivenCar.SlipWheels(car, slip, slip);
                assist.Update(car, true, 0f, 0f, false);
                Assert.Equal(own, Bias(h, FrontOffset));

                DrivenCar.SlipWheels(car, slip, slip - Balance.Margin - 1f);
                DrivenCar.Run(car, Balance.MaxBoost / Balance.Rise + 0.5f, () => assist.Update(car, true, 0f, 0f, false));
                Assert.Equal(own * (1f + Balance.MaxBoost), Bias(h, FrontOffset), 4);

                DrivenCar.SlipWheels(car, 0f, 0f);
                DrivenCar.Run(car, Balance.MaxBoost / Balance.Fall + 0.5f, () => assist.Update(car, true, 0f, 0f, false));
                Assert.Equal(own, Bias(h, FrontOffset));
            }
        }

        [Fact]
        public void EdgeTrimsRearGripAtTheFrontPeakAndHoldsTheSlide()
        {
            using (var h = new FakeHandling())
            {
                StabilityAssist assist = New(EdgeOnly);
                float own = Bias(h, RearOffset);
                VehicleState car = DrivenCar.Moving(Edge.FullSpeed + 5f, 0f, h);
                DrivenCar.SlipWheels(car, car.PeakSlipAngle, car.PeakSlipAngle);
                DrivenCar.Run(car, 1f / Edge.TrimRise + 0.5f, () => assist.Update(car, true, 0f, 0f, false));
                Assert.Equal(own * (1f - Edge.MaxTrim), Bias(h, RearOffset), 4);

                // Past the band, turning further into the slide.
                DrivenCar.Move(car, car.Speed, Edge.BandEnd + 1f);
                DrivenCar.Spin(car, 0f, 0f, 1f);
                DrivenCar.Next(car);
                assist.Update(car, true, 0f, 0f, false);
                Assert.Equal(1f, assist.Player.EdgeLimit);
                Assert.Equal(own * (1f + Edge.LimitBoost), Bias(h, RearOffset), 4);
                Assert.InRange(car.SpinDelta.Z, -1f, -1e-3f);

                // Turning back out of it.
                DrivenCar.Spin(car, 0f, 0f, -1f);
                DrivenCar.Next(car);
                assist.Update(car, true, 0f, 0f, false);
                Assert.Equal(0f, car.SpinDelta.Z);
            }
        }

        [Fact]
        public void EdgeIsOffWhileAnEntryIsArmedOrSlowOrInTheAir()
        {
            using (var h = new FakeHandling())
            {
                byte[] loaded = h.Bytes;
                StabilityAssist assist = New(EdgeOnly);
                VehicleState car = DrivenCar.Moving(Edge.FullSpeed + 5f, Edge.BandEnd + 1f, h);
                assist.Update(car, true, 0f, 0f, true);
                Assert.Equal(loaded, h.Bytes);
                car.InAir = true;
                assist.Update(car, true, 0f, 0f, false);
                Assert.Equal(loaded, h.Bytes);
                car.InAir = false;
                DrivenCar.Move(car, Edge.MinSpeed - 1f, Edge.BandEnd + 1f);
                assist.Update(car, true, 0f, 0f, false);
                Assert.Equal(loaded, h.Bytes);
            }
        }

        [Fact]
        public void EdgeLatchAngleIsNoneWhileEdgeIsOff()
        {
            StabilityAssist assist = New("");
            Assert.Equal(Edge.LatchAngle, assist.EdgeLatchAngle("TEST"));
            assist.EdgeOn = false;
            Assert.Equal(0f, assist.EdgeLatchAngle("TEST"));
            Assert.Equal(0f, New("[Handling.TEST]\nEdge.Enabled = false\n").EdgeLatchAngle("TEST"));
        }

        [Fact]
        public void DriftBlendHandsRearGripToTheDriftAssist()
        {
            using (var h = new FakeHandling())
            {
                StabilityAssist assist = New("");
                float own = Bias(h, RearOffset);
                VehicleState car = DrivenCar.Moving(20f, 30f, h);
                foreach (var (blend, rear) in new[] { (1f, 0.8f), (0.5f, 0.9f) })
                {
                    assist = New(StabilityOnly);
                    assist.Update(car, true, blend, 0.8f, false);
                    Assert.Equal(own * rear, Bias(h, RearOffset), 4);
                    assist.Restore();
                }
                // 0 for a drift assist that sets no rear grip.
                assist.Update(car, true, 1f, 0f, false);
                Assert.Equal(own, Bias(h, RearOffset));
            }
        }

        [Fact]
        public void PutsGripBackWhenThePlayerStopsDriving()
        {
            foreach (bool hasCar in new[] { false, true })
            {
                using (var h = new FakeHandling())
                {
                    byte[] loaded = h.Bytes;
                    StabilityAssist assist = New("");
                    VehicleState car = DrivenCar.Moving(20f, 30f, h);
                    assist.Update(car, true, 1f, 0.8f, false);
                    Assert.False(loaded.SequenceEqual(h.Bytes));
                    car.PlayerDrives = false;
                    assist.Update(car, hasCar, 1f, 0.8f, false);
                    Assert.Equal(loaded, h.Bytes);
                }
            }
        }
    }
}
