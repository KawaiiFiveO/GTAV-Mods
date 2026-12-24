using System;
using System.Linq;
using Xunit;

namespace DriftPhysics.Tests
{
    public class DriftSetTests
    {
        static readonly DriftSetSettings Defaults = new DriftSetSettings();

        static DriftSet New(string ini = "") => DrivenCar.Load(new DriftSet(), (m, file) => m.Load(file), ini);

        [Theory]
        [InlineData("0")]
        [InlineData("-1")]
        public void FwdGripScaleStaysAboveZero(string text)
        {
            using (var h = new FakeHandling(("fDriveBiasFront", 1f)))
            {
                New("[DriftSet]\nFwdGripScale = " + text + "\n").Update(DrivenCar.Moving(20f, 0f, h), true, 1f);
                Assert.InRange(h["fTractionCurveMax"], 0.01f, 10f);
                Assert.InRange(BitConverter.ToSingle(h.Bytes, 0x8C), 0.01f, 100f);
            }
        }

        [Fact]
        public void RearWheelDriveSendsPartOfItsDriveToTheFront()
        {
            using (var h = new FakeHandling())
            {
                float grip = h["fTractionCurveMax"];
                DriftSet set = New();
                set.Update(DrivenCar.Moving(20f, 0f, h), true, 1f);
                Assert.True(set.Player.Active);
                Assert.Equal(Defaults.DriveBiasShift, h["fDriveBiasFront"], 4);
                Assert.Equal(grip, h["fTractionCurveMax"]);
            }
        }

        [Fact]
        public void FrontWheelDriveSendsPartToTheRearAndLosesGrip()
        {
            using (var h = new FakeHandling(("fDriveBiasFront", 1f)))
            {
                float most = h["fTractionCurveMax"], least = h["fTractionCurveMin"];
                New().Update(DrivenCar.Moving(20f, 0f, h), true, 1f);
                Assert.Equal(1f - Defaults.DriveBiasShift, h["fDriveBiasFront"], 4);
                Assert.Equal(most * Defaults.FwdGripScale, h["fTractionCurveMax"], 4);
                Assert.Equal(least * Defaults.FwdGripScale, h["fTractionCurveMin"], 4);
                // Fields the game derives from them.
                byte[] bytes = h.Bytes;
                Assert.Equal(1f / h["fTractionCurveMax"], BitConverter.ToSingle(bytes, 0x8C), 4);
                Assert.Equal(1f / (h["fTractionCurveMax"] - h["fTractionCurveMin"]), BitConverter.ToSingle(bytes, 0x94), 3);
            }
        }

        [Fact]
        public void AllWheelDriveKeepsItsDrive()
        {
            using (var h = new FakeHandling(("fDriveBiasFront", 0.4f)))
            {
                float bias = h["fDriveBiasFront"];
                New().Update(DrivenCar.Moving(20f, 0f, h), true, 1f);
                Assert.Equal(bias, h["fDriveBiasFront"]);
            }
        }

        [Fact]
        public void DownforceFallsAsTheCarTurnsSideways()
        {
            using (var h = new FakeHandling())
            {
                float own = h["fDownforceModifier"];
                foreach (float blend in new[] { 0f, 1f })
                {
                    float last = own;
                    foreach (float slip in new[] { 0f, 20f, 45f, 70f, 90f, 135f })
                    {
                        DriftSet set = New();
                        set.Update(DrivenCar.Moving(20f, slip, h), true, blend);
                        float now = h["fDownforceModifier"];
                        Assert.True(now <= last && now >= (blend == 0f ? Defaults.GripMin * own - 1e-4f : 0f), $"{now} at {slip} deg, blend {blend}, after {last}");
                        last = now;
                        set.Restore();
                    }
                    Assert.True(last < own);
                }
            }
        }

        [Fact]
        public void PutsTheHandlingBackOnGripModeAndWithoutTheDriver()
        {
            foreach (float bias in new[] { 0f, 1f })
            {
                using (var h = new FakeHandling(("fDriveBiasFront", bias)))
                {
                    byte[] loaded = h.Bytes;
                    DriftSet set = New();
                    VehicleState car = DrivenCar.Moving(20f, 0f, h);
                    set.Update(car, true, 1f);
                    Assert.False(loaded.SequenceEqual(h.Bytes));
                    set.Update(car, true, 0f);
                    Assert.Equal(loaded, h.Bytes);

                    DrivenCar.Move(car, 20f, 45f);
                    set.Update(car, true, 1f);
                    car.PlayerDrives = false;
                    set.Update(car, true, 1f);
                    Assert.Equal(loaded, h.Bytes);
                }
            }
        }
    }
}
