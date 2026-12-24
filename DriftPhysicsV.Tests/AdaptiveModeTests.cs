using System;
using Xunit;

namespace DriftPhysics.Tests
{
    public class AdaptiveModeTests
    {
        static readonly AdaptiveModeSettings Defaults = new AdaptiveModeSettings();

        readonly AdaptiveMode mode = DrivenCar.Load(new AdaptiveMode(), (m, file) => m.Load(file));
        readonly VehicleState car = DrivenCar.Moving(20f);

        void Run(float seconds) => DrivenCar.Run(car, seconds, () => mode.Update(car, true));

        /// <summary>One frame at slip degrees of slide.</summary>
        void Slide(float slip)
        {
            DrivenCar.Move(car, car.Speed, slip);
            Run(DrivenCar.Dt);
        }

        void StartDrift()
        {
            car.HandbrakeInput = true;
            car.SteerInput = 1f;
            Run(DrivenCar.Dt);
            Assert.True(mode.Drifting);
            car.HandbrakeInput = false;
            car.SteerInput = 0f;
            car.ThrottleInput = 1f;
            Slide(30f);
        }

        [Fact]
        public void HandbrakeStartsADriftWhileSteeringAtSpeed()
        {
            car.HandbrakeInput = true;
            Run(0.1f);
            Assert.False(mode.Drifting);
            car.SteerInput = 1f;
            DrivenCar.Move(car, Defaults.EntrySpeed - 1f, 0f);
            Run(0.1f);
            Assert.False(mode.Drifting);
            DrivenCar.Move(car, Defaults.EntrySpeed + 1f, 0f);
            Run(DrivenCar.Dt);
            Assert.True(mode.Drifting);
            Assert.Equal("handbrake", mode.Trigger);
        }

        [Fact]
        public void BrakingCountsTowardADriftForItsWindow()
        {
            car.BrakeInput = 1f;
            Run(0.1f);
            car.BrakeInput = 0f;
            Run(Defaults.BrakeWindow + 0.1f);
            Slide(Defaults.BrakeSlide + 1f);
            Assert.False(mode.Drifting);

            car.BrakeInput = 1f;
            Slide(0f);
            car.BrakeInput = 0f;
            Slide(Defaults.BrakeSlide + 1f);
            Assert.Equal("brake", mode.Trigger);
        }

        [Fact]
        public void SteeringAfterBrakingArmsTheEntry()
        {
            car.BrakeInput = 1f;
            car.SteerInput = Defaults.ArmSteer;
            Run(DrivenCar.Dt);
            Assert.True(mode.Armed);
            car.BrakeInput = 0f;
            Run(Defaults.BrakeWindow + 0.1f);
            Assert.False(mode.Armed);
        }

        [Fact]
        public void SteeringOneWayThenTheOtherIsAFeint()
        {
            car.SteerInput = 1f;
            Run(DrivenCar.Dt);
            car.SteerInput = -1f;
            Run(DrivenCar.Dt);
            Slide(Defaults.FeintSlide + 1f);
            Assert.Equal("feint", mode.Trigger);
        }

        [Fact]
        public void AWideSlideStartsADriftWithoutAnyInput()
        {
            Slide(Defaults.AnySlide - 1f);
            Assert.False(mode.Drifting);
            Slide(Defaults.AnySlide + 1f);
            Assert.Equal("slide", mode.Trigger);
        }

        [Fact]
        public void ThrottleStabWhileSteeringKicksForItsTime()
        {
            car.SteerInput = Defaults.KickSteer;
            Run(DrivenCar.Dt);
            car.ThrottleInput = 1f;
            Run(DrivenCar.Dt);
            Assert.True(mode.Kicking && mode.Armed);
            Assert.Equal(Defaults.KickTorque, mode.KickTorque);
            Run(Defaults.KickTime + 0.1f);
            Assert.Equal(0f, mode.KickTorque);
        }

        [Fact]
        public void SlowThrottleDoesNotKick()
        {
            car.SteerInput = 1f;
            Run(DrivenCar.Dt);
            car.ThrottleInput = 0.6f;
            Run(Defaults.KickRise + 0.1f);
            car.ThrottleInput = 1f;
            Run(DrivenCar.Dt);
            Assert.False(mode.Kicking);
        }

        [Fact]
        public void DriftEndsOnceTheSlideStaysSmall()
        {
            StartDrift();
            Slide(Defaults.ExitSlide - 1f);
            Run(Defaults.ExitTime / 2f);
            Slide(Defaults.ExitSlide + 1f);
            Slide(Defaults.ExitSlide - 1f);
            Run(Defaults.ExitTime / 2f);
            Assert.True(mode.Drifting);
            Run(Defaults.ExitTime);
            Assert.False(mode.Drifting);
            Assert.False(mode.LiftedOut);
        }

        [Fact]
        public void DriftEndsBelowTheExitSpeed()
        {
            StartDrift();
            DrivenCar.Move(car, Defaults.ExitSpeed - 0.5f, 30f);
            Run(DrivenCar.Dt);
            Assert.False(mode.Drifting);
        }

        [Fact]
        public void LiftingOffEndsTheDriftAndNoneStartsUntilThrottle()
        {
            StartDrift();
            car.ThrottleInput = 0f;
            Run(Defaults.LiftTime + 0.1f);
            Assert.False(mode.Drifting);
            Assert.True(mode.LiftedOut);
            Slide(Defaults.AnySlide + 5f);
            Assert.False(mode.Drifting);
            car.ThrottleInput = 1f;
            Run(2f * DrivenCar.Dt);
            Assert.True(mode.Drifting);
        }

        [Fact]
        public void LiftingOffWhileSteeringAgainstTheSlideKeepsTheDrift()
        {
            StartDrift();
            car.ThrottleInput = 0f;
            // Slip is positive to the right, and input to the left.
            car.SteerInput = -Math.Sign(car.SlipAngle);
            Run(Defaults.LiftTime + 0.2f);
            Assert.True(mode.Drifting);
        }

        [Fact]
        public void WithoutACarNothingIsLeft()
        {
            StartDrift();
            mode.Update(car, false);
            Assert.False(mode.Drifting || mode.Armed || mode.Kicking || mode.LiftedOut);
            Assert.Equal("", mode.Trigger);
        }
    }
}
