using System;
using Xunit;

namespace DriftPhysics.Tests
{
    public class SteeringAssistTests
    {
        static readonly SteeringAssistSettings Defaults = new SteeringAssistSettings();

        static SteeringAssist New(string ini = "") => DrivenCar.Load(new SteeringAssist(), (m, file) => m.Load(file), ini);

        [Fact]
        public void LeavesTheLockAloneWithoutSlip()
        {
            using (var h = new FakeHandling())
            {
                byte[] loaded = h.Bytes;
                SteeringAssist assist = New();
                VehicleState car = DrivenCar.Moving(20f, 0f, h);
                car.SteerInput = 0.7f;
                DrivenCar.Run(car, 0.5f, () => assist.Update(car, true));
                Assert.Equal(loaded, h.Bytes);
                Assert.Equal(0f, assist.Player.Target);
            }
        }

        [Theory]
        [InlineData(30f)]
        [InlineData(-30f)]
        public void CountersteerAimsInsideTheDirectionOfTravel(float slip)
        {
            using (var h = new FakeHandling())
            {
                SteeringAssist assist = New();
                VehicleState car = DrivenCar.Moving(20f, slip, h);
                car.DriftMode = true;
                foreach (float input in new[] { 0.3f, 0.6f, 1f })
                {
                    // Input is positive to the left, and slip positive to the right.
                    car.SteerInput = -Math.Sign(slip) * input;
                    DrivenCar.Next(car);
                    assist.Update(car, true);
                    Assert.True(assist.Player.Countersteering, $"{input}");
                    Assert.InRange(assist.Player.Target, Defaults.FactorMin * 30f, Defaults.FactorMax * 30f + 1e-3f);
                }
            }
        }

        [Fact]
        public void SteeringWithTheSlideIsNotCountersteer()
        {
            using (var h = new FakeHandling())
            {
                SteeringAssist assist = New();
                VehicleState car = DrivenCar.Moving(20f, 30f, h);
                car.SteerInput = 1f;
                assist.Update(car, true);
                Assert.True(assist.Player.Latched);
                Assert.False(assist.Player.Countersteering);
            }
        }

        [Fact]
        public void LatchTakesAngleAndSpeedAndHoldsUntilTheSlideEnds()
        {
            using (var h = new FakeHandling())
            {
                SteeringAssist assist = New();
                VehicleState car = DrivenCar.Moving(Defaults.LatchSpeed - 1f, Defaults.LatchAngle + 5f, h);
                bool Latched(float speed, float slip)
                {
                    DrivenCar.Move(car, speed, slip);
                    DrivenCar.Next(car);
                    assist.Update(car, true);
                    return assist.Player.Latched;
                }

                Assert.False(Latched(Defaults.LatchSpeed - 1f, Defaults.LatchAngle + 5f));
                Assert.False(Latched(Defaults.LatchSpeed + 1f, Defaults.LatchAngle - 1f));
                Assert.True(Latched(Defaults.LatchSpeed + 1f, Defaults.LatchAngle + 1f));
                Assert.True(Latched(Defaults.LatchSpeed - 1f, Defaults.UnlatchAngle + 1f));
                Assert.False(Latched(Defaults.LatchSpeed + 1f, Defaults.UnlatchAngle - 1f));
            }
        }

        [Fact]
        public void EdgeOfGripLatchesEarlierInGripModeOnly()
        {
            using (var h = new FakeHandling())
            {
                SteeringAssist assist = New();
                assist.EdgeLatchAngle = Defaults.LatchAngle / 2f;
                VehicleState car = DrivenCar.Moving(20f, Defaults.LatchAngle - 1f, h);
                car.DriftMode = true;
                assist.Update(car, true);
                Assert.False(assist.Player.Latched);
                car.DriftMode = false;
                assist.Update(car, true);
                Assert.True(assist.Player.Latched);
            }
        }

        [Fact]
        public void SlipLimitEasesTheLockBackAndGivesItBack()
        {
            using (var h = new FakeHandling())
            {
                SteeringAssist assist = New();
                float own = h["fSteeringLock"], peak = h["fTractionCurveLateral"];
                VehicleState car = DrivenCar.Moving(20f, 0f, h);
                car.SteerInput = 1f;
                DrivenCar.SlipWheels(car, 2f * peak, 0f);
                float last = own;
                DrivenCar.Run(car, 0.2f, () =>
                {
                    assist.Update(car, true);
                    Assert.True(assist.Player.SlipCap < last, $"{assist.Player.SlipCap} after {last}");
                    last = assist.Player.SlipCap;
                });
                DrivenCar.Run(car, 5f, () => assist.Update(car, true));
                Assert.Equal(0.5f * peak, assist.Player.SlipCap, 3);
                Assert.True(h["fSteeringLock"] < own);

                DrivenCar.SlipWheels(car, 0f, 0f);
                DrivenCar.Run(car, own / Defaults.SlipLimitRecover + 1f, () => assist.Update(car, true));
                Assert.Equal(own, assist.Player.SlipCap);
                Assert.Equal(own, h["fSteeringLock"], 3);
            }
        }

        [Fact]
        public void KeyboardTurnsTheWheelsAtTheSteeringSpeedAndAGamepadAtOnce()
        {
            using (var h = new FakeHandling())
            {
                SteeringAssist assist = New();
                VehicleState car = DrivenCar.Moving(20f, 30f, h);
                car.SteerInput = -1f;
                assist.Update(car, true);
                float aim = assist.Player.Target;

                assist = New();
                car.Gamepad = false;
                float last = 0f;
                DrivenCar.Run(car, 0.1f, () =>
                {
                    assist.Update(car, true);
                    Assert.InRange(assist.Player.Target, last, last + Defaults.SteerSpeed * car.Dt + 1e-3f);
                    last = assist.Player.Target;
                });
                Assert.True(last < aim);
                DrivenCar.Run(car, 1f, () => assist.Update(car, true));
                Assert.Equal(aim, assist.Player.Target, 3);
            }
        }

        [Fact]
        public void LockMovesNoFasterThanItsRateAndStaysWithinMaxLock()
        {
            using (var h = new FakeHandling())
            {
                SteeringAssist assist = New();
                VehicleState car = DrivenCar.Moving(20f, 80f, h);
                car.SteerInput = -1f;
                float last = h["fSteeringLock"];
                DrivenCar.Run(car, 1f, () =>
                {
                    assist.Update(car, true);
                    float now = h["fSteeringLock"];
                    Assert.True(Math.Abs(now - last) <= Defaults.LockRate * car.Dt + 1e-3f, $"{last} to {now}");
                    Assert.True(now <= Defaults.MaxLock + 1e-3f, $"{now}");
                    last = now;
                });
                Assert.True(last > assist.Player.BaseLock);
            }
        }

        [Fact]
        public void PutsTheLockBackWhenThePlayerStopsDrivingOrTurnsItOff()
        {
            foreach (Action<SteeringAssist, VehicleState> stop in new Action<SteeringAssist, VehicleState>[]
            {
                (a, car) => a.Restore(),
                (a, car) => a.Update(car, false),
                (a, car) => { car.PlayerDrives = false; a.Update(car, true); },
                (a, car) => { a.On = false; a.Update(car, true); },
            })
            {
                using (var h = new FakeHandling())
                {
                    byte[] loaded = h.Bytes;
                    SteeringAssist assist = New();
                    VehicleState car = DrivenCar.Moving(20f, 60f, h);
                    car.SteerInput = -1f;
                    DrivenCar.Run(car, 0.2f, () => assist.Update(car, true));
                    Assert.NotEqual(loaded, h.Bytes);
                    stop(assist, car);
                    Assert.Equal(loaded, h.Bytes);
                }
            }
        }
    }
}
