using System;
using GTA.Math;
using Xunit;

namespace DriftPhysics.Tests
{
    public class DriftBoostTests
    {
        static readonly DriftBoostSettings Defaults = new DriftBoostSettings();
        static readonly float Length = Defaults.BuildTime + Defaults.HoldTime + Defaults.FadeTime;

        static DriftBoost New(string ini = "[DriftBoost]\nEnabled = true\n") => DrivenCar.Load(new DriftBoost(), (m, file) => m.Load(file), ini);

        static VehicleState Car()
        {
            VehicleState car = DrivenCar.Moving(20f);
            car.ThrottleInput = 1f;
            return car;
        }

        /// <summary>Runs the boost for seconds at a slide angle; returns the highest torque.</summary>
        static float Hold(DriftBoost boost, VehicleState car, float slip, float seconds, float yaw = 0f)
        {
            float most = 0f;
            DrivenCar.Run(car, seconds, () =>
            {
                DrivenCar.Move(car, 20f, slip);
                DrivenCar.Spin(car, 0f, 0f, yaw * MathUtil.Rad);
                boost.Update(car, true);
                most = Math.Max(most, boost.Player.Torque);
            });
            return most;
        }

        [Fact]
        public void IsOffByDefault()
        {
            DriftBoost boost = New("");
            VehicleState car = Car();
            Hold(boost, car, 40f, 1f);
            Assert.Equal(0f, Hold(boost, car, 0f, 0.5f));
            Assert.Equal(0f, boost.Player.Charge);
        }

        [Theory]
        [InlineData(40f)]
        [InlineData(-40f)]
        public void BoostsOnceTheCarIsStraightThenFades(float slip)
        {
            DriftBoost boost = New();
            VehicleState car = Car();
            Assert.Equal(0f, Hold(boost, car, slip, Defaults.ChargeTime + 0.1f));
            Assert.Equal(1f, boost.Player.Charge);
            Assert.Equal(Defaults.Torque, Hold(boost, car, 0f, 0.2f + Defaults.BuildTime), 3);
            Hold(boost, car, 0f, Length);
            Assert.Equal(0f, boost.Player.Torque);
            // Once for each drift.
            Assert.Equal(0f, Hold(boost, car, 0f, 1f));
        }

        [Fact]
        public void StrengthGrowsWithTheDriftsLength()
        {
            float last = 0f;
            foreach (float share in new[] { 0.25f, 0.5f, 0.75f })
            {
                DriftBoost boost = New();
                VehicleState car = Car();
                Hold(boost, car, 40f, share * Defaults.ChargeTime);
                float most = Hold(boost, car, 0f, 0.2f + Defaults.BuildTime);
                Assert.True(most > last && Math.Abs(most - share * Defaults.Torque) < 0.05f, $"{most} at {share}");
                last = most;
            }
        }

        [Fact]
        public void ASlideToTheOtherSideStartsOver()
        {
            DriftBoost boost = New();
            VehicleState car = Car();
            Hold(boost, car, 40f, Defaults.ChargeTime);
            Hold(boost, car, -40f, 0.1f);
            Assert.InRange(boost.Player.Charge, 0f, 0.2f);
        }

        [Fact]
        public void WaitsWhileTheCarIsOnItsWayToTheOtherSide()
        {
            DriftBoost boost = New();
            VehicleState car = Car();
            Hold(boost, car, 40f, 1f);
            Assert.Equal(0f, Hold(boost, car, 2f, 0.3f, -90f));
            // Travel to the right of the nose is countered by steering right.
            car.SteerInput = -1f;
            Assert.Equal(0f, Hold(boost, car, 2f, 0.3f));
            car.SteerInput = 0f;
            Assert.True(Hold(boost, car, 2f, 0.3f) > 0f);
        }

        [Fact]
        public void ExpiresWithoutThrottle()
        {
            DriftBoost boost = New();
            VehicleState car = Car();
            Hold(boost, car, 40f, 1f);
            car.ThrottleInput = 0f;
            Assert.Equal(0f, Hold(boost, car, 0f, 2f));
            car.ThrottleInput = 1f;
            Assert.Equal(0f, Hold(boost, car, 0f, 0.5f));
        }

        [Fact]
        public void BoostLeftStartsAtTheDriftsStrengthAndOnlyFalls()
        {
            DriftBoost boost = New();
            VehicleState car = Car();
            Hold(boost, car, 40f, Defaults.ChargeTime / 2f);
            float strength = boost.Player.Charge, last = float.MaxValue;
            Assert.Equal(0f, boost.Player.Left);
            DrivenCar.Run(car, 0.2f + Length + 0.1f, () =>
            {
                DrivenCar.Move(car, 20f, 0f);
                boost.Update(car, true);
                if (boost.Player.Left > 0f)
                {
                    Assert.True(boost.Player.Left <= last && boost.Player.Left <= strength + 1e-4f, $"{boost.Player.Left} after {last}");
                    last = boost.Player.Left;
                }
            });
            Assert.True(last < 0.1f, $"{last}");
            Assert.Equal(0f, boost.Player.Left);
        }

        [Theory]
        [InlineData("lift")]
        [InlineData("brake")]
        [InlineData("handbrake")]
        [InlineData("air")]
        [InlineData("slide")]
        [InlineData("mode")]
        [InlineData("car")]
        public void EndsAndStaysOff(string by)
        {
            DriftBoost boost = New();
            VehicleState car = Car();
            Hold(boost, car, 40f, 1f);
            Assert.True(Hold(boost, car, 0f, 0.5f) > 0f);
            car.ThrottleInput = by == "lift" ? 0f : 1f;
            car.BrakeInput = by == "brake" ? 1f : 0f;
            car.HandbrakeInput = by == "handbrake";
            car.InAir = by == "air";
            car.Handle = by == "car" ? 2 : 1;
            if (by == "slide")
            {
                DrivenCar.Move(car, 20f, 40f);
            }
            boost.Update(car, by != "mode");
            Assert.Equal(0f, boost.Player.Torque);
            car.ThrottleInput = 1f;
            car.BrakeInput = 0f;
            car.HandbrakeInput = car.InAir = false;
            // A single frame of sliding is a drift of its own, but a weak one.
            Assert.InRange(Hold(boost, car, 0f, 0.5f), 0f, by == "slide" ? 0.05f : 0f);
        }

        [Fact]
        public void PullsTravelTowardTheNoseWithNoSpeedAdded()
        {
            foreach (float slip in new[] { 40f, -40f })
            {
                DriftBoost boost = New();
                VehicleState car = Car();
                Hold(boost, car, slip, Defaults.ChargeTime);
                Assert.Equal(20f, car.Velocity.Length(), 4);
                // The car rotates back toward straight, at 60 deg/s.
                float most = 0f;
                for (float angle = 40f; angle > 6f; angle -= 60f * DrivenCar.Dt)
                {
                    DrivenCar.Move(car, 20f, Math.Sign(slip) * angle);
                    DrivenCar.Spin(car, 0f, 0f, -Math.Sign(slip) * 60f * MathUtil.Rad);
                    boost.Update(car, true);
                    double after = Math.Abs(Math.Atan2(car.Velocity.X, car.Velocity.Y)) / MathUtil.Rad;
                    Assert.True(after <= angle + 1e-3 && after > 0.0, $"{after} from {angle} deg");
                    Assert.Equal(20f, car.Velocity.Length(), 3);
                    most = Math.Max(most, boost.Player.Pull);
                }
                Assert.Equal(Defaults.Pull, most, 2);
            }
        }

        [Theory]
        [InlineData(1f, 1f, 0f)]
        [InlineData(-1f, 0f, 0f)]
        [InlineData(-1f, 1f, 1f)]
        public void PullsOnlyOnTheWayOutOnTheThrottle(float yawSign, float throttle, float steer)
        {
            DriftBoost boost = New();
            VehicleState car = Car();
            Hold(boost, car, 40f, 1f);
            car.ThrottleInput = throttle;
            car.SteerInput = steer;
            for (float angle = 40f; angle > 6f; angle -= 60f * DrivenCar.Dt)
            {
                DrivenCar.Move(car, 20f, angle);
                DrivenCar.Spin(car, 0f, 0f, yawSign * 60f * MathUtil.Rad);
                Vector3 before = car.Velocity;
                boost.Update(car, true);
                Assert.Equal(0f, boost.Player.Pull);
                Assert.Equal(before, car.Velocity);
            }
        }

        [Fact]
        public void NothingIsLeftOfABoostWithNoTorque()
        {
            DriftBoost boost = New("[DriftBoost]\nEnabled = true\nTorque = 0\n");
            VehicleState car = Car();
            Hold(boost, car, 40f, 1f);
            Hold(boost, car, 0f, 0.3f);
            Assert.Equal(0f, boost.Player.Left);
        }

        [Fact]
        public void CarsAndTestsOverrideTheSettings()
        {
            DriftBoost boost = New("[DriftBoost]\nEnabled = true\nTorque = 2.0\n[Handling.TEST]\nDriftBoost.Torque = 0.5\n");
            VehicleState car = Car();
            Hold(boost, car, 40f, Defaults.ChargeTime + 0.1f);
            Assert.Equal(0.5f, Hold(boost, car, 0f, 0.2f + Defaults.BuildTime), 3);
            boost.TestTorque = 1.5f;
            Hold(boost, car, 40f, Defaults.ChargeTime + 0.1f);
            Assert.Equal(1.5f, Hold(boost, car, 0f, 0.2f + Defaults.BuildTime), 3);
        }
    }
}
