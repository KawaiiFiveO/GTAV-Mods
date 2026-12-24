using System;
using GTA.Math;
using Xunit;

namespace DriftPhysics.Tests
{
    public class DriftAssistTests
    {
        static readonly DriftAssistSettings Defaults = new DriftAssistSettings();

        static DriftAssist New(float blend = 1f)
        {
            DriftAssist assist = DrivenCar.Load(new DriftAssist(), (m, file) => m.Load(file, true));
            assist.Blend = blend;
            return assist;
        }

        [Fact]
        public void DoesNothingInGripMode()
        {
            VehicleState car = DrivenCar.Moving(20f, 30f);
            DrivenCar.Spin(car, 0f, 0f, 1f);
            DriftAssist assist = New(0f);
            assist.Update(car, true);
            Assert.False(assist.Player.Active);
            Assert.Equal(0f, assist.Player.GripFactor);
            Assert.Equal(Vector3.Zero, car.SpinDelta);
        }

        [Theory]
        [InlineData(0f, 2)]
        [InlineData(0.5f, 1)]
        [InlineData(1f, 0)]
        public void RearGripFallsAsTheCarSlides(float driveBiasFront, int drivetrain)
        {
            DriftAssist assist = New();
            float last = float.MaxValue;
            foreach (float slip in new[] { 0f, 10f, 20f, 40f, 60f })
            {
                VehicleState car = DrivenCar.Moving(20f, slip);
                car.DriveBiasFront = driveBiasFront;
                assist.Update(car, true);
                Assert.Equal((Drivetrain)drivetrain, assist.Player.Class);
                Assert.True(assist.Player.GripFactor > 0f && assist.Player.GripFactor <= last, $"{assist.Player.GripFactor} at {slip} deg, after {last}");
                last = assist.Player.GripFactor;
            }
        }

        [Fact]
        public void DampsOnlyRotationFurtherIntoTheSlide()
        {
            foreach (float slip in new[] { 30f, -30f })
            {
                foreach (float yaw in new[] { 1f, -1f })
                {
                    VehicleState car = DrivenCar.Moving(20f, slip);
                    DrivenCar.Spin(car, 0f, 0f, yaw);
                    New().Update(car, true);
                    float after = yaw + car.SpinDelta.Z;
                    bool into = slip * yaw > 0f;
                    Assert.True(into ? Math.Abs(after) < Math.Abs(yaw) && after * yaw > 0f : after == yaw, $"slip {slip}, yaw {yaw} to {after}");
                }
            }
        }

        [Fact]
        public void MomentumGivesBackPartOfTheSpeedLost()
        {
            float slow = Defaults.MomentumFadeStart - 5f;
            VehicleState car = DrivenCar.Moving(slow, 40f);
            car.ThrottleInput = 1f;
            DriftAssist assist = New();
            assist.Update(car, true);
            Assert.Equal(slow, car.Velocity.Length(), 4);

            DrivenCar.Move(car, slow - 0.2f, 40f);
            Vector3 before = car.Velocity;
            assist.Update(car, true);
            Assert.InRange(car.Velocity.Length(), slow - 0.2f + 0.01f, slow - 0.01f);
            Assert.True(Vector3.Dot(before.Normalized, car.Velocity.Normalized) > 0.99999f);
        }

        [Fact]
        public void FastMomentumTurnsTravelTowardTheNoseUnlessCountersteering()
        {
            float fast = Defaults.MomentumFadeEnd + 5f;
            foreach (float slip in new[] { 40f, -40f })
            {
                foreach (bool counter in new[] { false, true })
                {
                    VehicleState car = DrivenCar.Moving(fast, slip);
                    car.ThrottleInput = 1f;
                    car.SteerInput = counter ? -Math.Sign(slip) : 0f;
                    DriftAssist assist = New();
                    assist.Update(car, true);
                    DrivenCar.Move(car, fast - 0.2f, slip);
                    assist.Update(car, true);
                    double after = Math.Atan2(car.Velocity.X, car.Velocity.Y) / MathUtil.Rad;
                    double turned = Math.Abs(slip) - Math.Abs(after);
                    Assert.True(counter ? Math.Abs(turned) < 1e-3 : turned > 1e-3, $"{slip} to {after} deg, countersteering {counter}");
                    Assert.True(car.Velocity.Length() < fast, $"{car.Velocity.Length()} m/s");
                }
            }
        }

        [Fact]
        public void SpeedLostWhileBrakingIsNotGivenBack()
        {
            VehicleState car = DrivenCar.Moving(20f, 40f);
            car.ThrottleInput = 1f;
            DriftAssist assist = New();
            assist.Update(car, true);
            car.BrakeInput = 1f;
            DrivenCar.Move(car, 18f, 40f);
            assist.Update(car, true);
            Assert.Equal(18f, car.Velocity.Length(), 4);
            // The first frame off the brakes has no speed to compare with.
            car.BrakeInput = 0f;
            DrivenCar.Move(car, 17f, 40f);
            assist.Update(car, true);
            Assert.Equal(17f, car.Velocity.Length(), 4);
        }
    }
}
