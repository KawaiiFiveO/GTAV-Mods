using System;
using GTA.Math;
using Xunit;

namespace DriftPhysics.Tests
{
    public class YawAssistTests
    {
        static readonly YawAssistSettings Defaults = new YawAssistSettings();

        static YawAssist New(string ini = "") => DrivenCar.Load(new YawAssist(), (m, file) => m.Load(file), ini);

        static Vector3 Delta(VehicleState car, string ini = "")
        {
            car.SpinDelta = Vector3.Zero;
            New(ini).Update(car, true);
            return car.SpinDelta;
        }

        [Theory]
        [InlineData(DrivenCar.Dt)]
        [InlineData(1f)]
        public void DampsRotationWithoutReversingIt(float dt)
        {
            VehicleState car = DrivenCar.Moving(20f);
            car.Gear = 0;
            car.Dt = dt;
            foreach (float yaw in new[] { 3f, -3f })
            {
                DrivenCar.Spin(car, 0f, 0f, yaw);
                float after = yaw + Delta(car).Z;
                Assert.True(Math.Abs(after) < Math.Abs(yaw) && after * yaw >= 0f, $"{yaw} to {after}");
            }
        }

        [Fact]
        public void SlowRotationIsNotDamped()
        {
            VehicleState car = DrivenCar.Moving(20f);
            car.Gear = 0;
            DrivenCar.Spin(car, 0f, 0f, 0.5f * Defaults.DampingStartRate * MathUtil.Rad);
            Assert.Equal(0f, Delta(car).Z);
        }

        [Fact]
        public void TurnsTowardTheFrontWheels()
        {
            VehicleState car = DrivenCar.Moving(20f);
            car.SteeringAngle = 10f;
            float left = Delta(car).Z;
            car.SteeringAngle = -10f;
            Assert.True(left > 0f);
            Assert.Equal(-left, Delta(car).Z);
        }

        [Fact]
        public void WheelsAlongTheTravelTurnNothing()
        {
            VehicleState car = DrivenCar.Moving(20f, 15f);
            car.SteeringAngle = -15f;
            Assert.Equal(0f, Delta(car).Z);
        }

        [Fact]
        public void AlignmentStopsGrowingAtItsLargestAngle()
        {
            VehicleState car = DrivenCar.Moving(20f);
            car.SteeringAngle = Defaults.AlignMaxAngle;
            float most = Delta(car).Z;
            car.SteeringAngle = Defaults.AlignMaxAngle + 15f;
            Assert.Equal(most, Delta(car).Z);
            car.DriftBlend = 1f;
            Assert.True(Delta(car).Z > most);
        }

        [Fact]
        public void AirYawScaleScalesTheAlignment()
        {
            VehicleState car = DrivenCar.Moving(20f);
            car.SteeringAngle = 10f;
            float full = Delta(car).Z;
            car.AirYawScale = 0.25f;
            Assert.Equal(0.25f * full, Delta(car).Z, 6);
        }

        [Fact]
        public void YawActsInTheSpeedWindowAndRollAndPitchAboveIt()
        {
            foreach (float speed in new[] { Defaults.MinSpeed / 2f, Defaults.MaxSpeed + 5f })
            {
                VehicleState car = DrivenCar.Moving(speed);
                car.SteeringAngle = 10f;
                DrivenCar.Spin(car, 1.5f, 1.5f, 1.5f);
                Vector3 delta = Delta(car);
                Assert.Equal(0f, delta.Z);
                bool fast = speed > Defaults.RollPitchMinSpeed;
                Assert.True(fast ? delta.X < 0f && delta.Y < 0f : delta.X == 0f && delta.Y == 0f, $"{speed} m/s: {delta}");
            }
        }

        [Fact]
        public void LiftedWheelsSettleWithoutDamping()
        {
            VehicleState car = DrivenCar.Moving(40f);
            DrivenCar.Spin(car, 2f, 2f, 0f);
            car.Wheels[VehicleState.LF].Contact = car.Wheels[VehicleState.LR].Contact = false;
            Vector3 side = Delta(car);
            Assert.True(side.X < 0f && side.Y == 0f, $"side up: {side}");
            car.Wheels[VehicleState.LR].Contact = true;
            car.Wheels[VehicleState.RF].Contact = false;
            Vector3 front = Delta(car);
            Assert.True(front.X == 0f && front.Y < 0f, $"front up: {front}");
        }

        [Fact]
        public void DoesNothingWhenOffOrWithoutTheDriverOrTime()
        {
            VehicleState car = DrivenCar.Moving(20f);
            car.SteeringAngle = 10f;
            DrivenCar.Spin(car, 1f, 1f, 2f);
            Assert.Equal(Vector3.Zero, Delta(car, "[YawAssist]\nEnabled = false\n"));
            car.Dt = 0f;
            Assert.Equal(Vector3.Zero, Delta(car));
            car.Dt = DrivenCar.Dt;
            car.PlayerDrives = false;
            Assert.Equal(Vector3.Zero, Delta(car));
        }
    }
}
