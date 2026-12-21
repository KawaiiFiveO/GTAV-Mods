using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DriftPhysics;
using Xunit;

namespace DriftPhysics.Tests
{
    public class BackfireTriggerTests
    {
        const float Dt = 1f / 60f;

        static BackfireTrigger Make(BackfireMode mode) => new BackfireTrigger(new Random(1)) { Mode = mode };

        static BackfireInput Car(float rpm = 0.9f, float throttle = 1f, float brake = 0f, int gear = 3, float speed = 30f, bool cutting = false, bool held = false)
        {
            return new BackfireInput { Rpm = rpm, Throttle = throttle, Brake = brake, Gear = gear, Speed = speed, Cutting = cutting, Held = held };
        }

        /// <summary>Runs seconds of one input; returns each shot with its time.</summary>
        static List<(float Time, BackfireShot Shot)> Run(BackfireTrigger t, float seconds, BackfireInput car, float dt = Dt)
        {
            var all = new List<(float, BackfireShot)>();
            for (float s = 0f; s < seconds - dt / 2f; s += dt)
            {
                all.AddRange(t.Update(dt, car).Select(shot => (s, shot)));
            }
            return all;
        }

        [Fact]
        public void OffIsSilent()
        {
            BackfireTrigger t = Make(BackfireMode.Off);
            Assert.Empty(Run(t, 0.5f, Car()));
            Assert.Empty(Run(t, 1f, Car(throttle: 0f)));
            Assert.Empty(Run(t, 0.1f, Car(gear: 4, cutting: true)));
        }

        [Fact]
        public void LiftingOffAtHighRevsPopsAndThenPopsQuieter()
        {
            BackfireTrigger t = Make(BackfireMode.Normal);
            Assert.Empty(Run(t, 0.5f, Car()));
            var shots = Run(t, 2f, Car(throttle: 0f));
            Assert.InRange(shots.Count, 3, 5);
            Assert.Equal(0f, shots[0].Time);
            Assert.All(shots, s => Assert.Equal(BackfireKind.Pop, s.Shot.Kind));
            Assert.All(shots.Skip(1), s => Assert.True(s.Shot.Level < shots[0].Shot.Level));
        }

        [Fact]
        public void LiftingOffAtLowRevsIsSilent()
        {
            BackfireTrigger t = Make(BackfireMode.Normal);
            Run(t, 0.5f, Car(rpm: BackfireTrigger.LiftRpm - 0.05f));
            Assert.Empty(Run(t, 2f, Car(rpm: BackfireTrigger.LiftRpm - 0.05f, throttle: 0f)));
        }

        [Fact]
        public void ClosingTheThrottleSlowlyIsSilent()
        {
            BackfireTrigger t = Make(BackfireMode.Normal);
            Run(t, 0.5f, Car());
            Run(t, BackfireTrigger.LiftTime + 0.1f, Car(throttle: 0.3f));
            Assert.Empty(Run(t, 1f, Car(throttle: 0f)));
        }

        [Fact]
        public void ThrottleStopsThePopsStillToCome()
        {
            BackfireTrigger t = Make(BackfireMode.Normal);
            Run(t, 0.5f, Car());
            Assert.Single(Run(t, 0.1f, Car(throttle: 0f)));
            Assert.Empty(Run(t, 2f, Car()));
        }

        [Fact]
        public void ShiftsPopAtHighRevsOnly()
        {
            BackfireTrigger t = Make(BackfireMode.Normal);
            Run(t, 0.5f, Car());
            Assert.Single(Run(t, 0.1f, Car(rpm: 0.6f, gear: 4)));
            Run(t, 2f, Car(rpm: 0.4f, gear: 4));
            Assert.Empty(Run(t, 0.1f, Car(rpm: 0.3f, gear: 5)));
        }

        [Fact]
        public void DownshiftsPopOffTheThrottle()
        {
            BackfireTrigger t = Make(BackfireMode.Antilag);
            Run(t, 0.1f, Car(rpm: 0.6f, throttle: 0f));
            Assert.InRange(Run(t, 0.5f, Car(rpm: 0.8f, throttle: 0f, gear: 2)).Count, 1, 2);
        }

        [Fact]
        public void ReverseIsNotAShift()
        {
            BackfireTrigger t = Make(BackfireMode.Normal);
            Run(t, 0.5f, Car(gear: 1));
            Assert.Empty(Run(t, 0.1f, Car(gear: 0)));
            Assert.Empty(Run(t, 0.1f, Car(gear: 1)));
        }

        [Fact]
        public void LimiterPopsOncePerCutAndNoFasterThanItsRest()
        {
            BackfireTrigger t = Make(BackfireMode.Normal);
            var times = new List<float>();
            for (int i = 0; i < 120; i++)
            {
                // Cut every other frame, far faster than the limiter.
                if (t.Update(Dt, Car(cutting: i % 2 == 0)).Count > 0)
                {
                    times.Add(i * Dt);
                }
            }
            Assert.True(times.Count > 5);
            Assert.All(times.Zip(times.Skip(1), (a, b) => b - a), gap => Assert.True(gap >= BackfireTrigger.LimiterRest - 1e-4f));
            Run(t, 0.5f, Car());
            Assert.Single(Run(t, 1f, Car(cutting: true)));
        }

        [Fact]
        public void SwitchesTurnTheirPopsOff()
        {
            BackfireTrigger t = Make(BackfireMode.Normal);
            t.LiftOff = t.Shifts = t.Limiter = false;
            Run(t, 0.5f, Car());
            Assert.Empty(Run(t, 0.5f, Car(gear: 4, cutting: true)));
            Assert.Empty(Run(t, 1f, Car(throttle: 0f, gear: 4)));
        }

        [Fact]
        public void AntilagBangsOffTheThrottleUntilItsTimeIsUp()
        {
            BackfireTrigger t = Make(BackfireMode.Antilag);
            Assert.Empty(Run(t, 0.5f, Car()));
            var shots = Run(t, BackfireTrigger.AntilagTime + 2f, Car(throttle: 0f));
            Assert.Equal(0f, shots[0].Time);
            Assert.All(shots, s => Assert.Equal(BackfireKind.Burst, s.Shot.Kind));
            Assert.InRange(shots.Last().Time, BackfireTrigger.AntilagTime - 0.6f, BackfireTrigger.AntilagTime + Dt);
        }

        [Fact]
        public void AntilagStopsWhenTheThrottleOpensOrTheRevsDrop()
        {
            BackfireTrigger t = Make(BackfireMode.Antilag);
            Run(t, 0.5f, Car());
            Assert.NotEmpty(Run(t, 0.5f, Car(throttle: 0f)));
            Assert.Empty(Run(t, 1f, Car()));
            Assert.NotEmpty(Run(t, 0.5f, Car(throttle: 0f)));
            Assert.Empty(Run(t, 1f, Car(rpm: BackfireTrigger.AntilagLowRpm - 0.05f, throttle: 0f)));
            // Not again before the throttle is on.
            Assert.Empty(Run(t, 1f, Car(throttle: 0f)));
        }

        [Fact]
        public void AntilagBangsOnBothPedalsWhileMovingOnly()
        {
            BackfireTrigger t = Make(BackfireMode.Antilag);
            Assert.NotEmpty(Run(t, 0.5f, Car(brake: 1f)));
            Assert.Empty(Run(t, 0.5f, Car(brake: 1f, speed: BackfireTrigger.AntilagSpeed - 1f)));
        }

        [Fact]
        public void BurstsFollowTheLastBangAndChangeNumber()
        {
            BackfireTrigger t = Make(BackfireMode.Antilag);
            var shots = Run(t, 20f, Car(brake: 1f));
            for (int i = 1; i < shots.Count; i++)
            {
                float gap = shots[i].Time - shots[i - 1].Time - shots[i - 1].Shot.Hits.Last();
                Assert.InRange(gap, BackfireTrigger.BurstGapMin - 1e-3f, BackfireTrigger.BurstGapMax + Dt + 1e-3f);
                Assert.NotEqual(shots[i - 1].Shot.Number, shots[i].Shot.Number);
            }
        }

        [Theory]
        [InlineData(30f)]
        [InlineData(60f)]
        [InlineData(144f)]
        public void TwoStepKeepsItsPaceAtAnyFrameRate(float fps)
        {
            BackfireTrigger t = Make(BackfireMode.Off);
            var shots = Run(t, 4f, Car(throttle: 1f, brake: 1f, speed: 0f, held: true), 1f / fps);
            Assert.All(shots, s => Assert.Equal(BackfireKind.Step, s.Shot.Kind));
            Assert.InRange(shots.Count, 4f / BackfireTrigger.StepGap - 2f, 4f / BackfireTrigger.StepGap + 2f);
        }

        [Fact]
        public void NoSoundPlaysTwiceInARow()
        {
            BackfireTrigger t = Make(BackfireMode.Off);
            var steps = Run(t, 10f, Car(held: true)).Select(s => s.Shot.Number).ToList();
            Assert.All(steps.Zip(steps.Skip(1), (a, b) => a != b), Assert.True);
            Assert.Equal(Enumerable.Range(1, BackfireShot.Steps), steps.Distinct().OrderBy(n => n));
        }

        [Fact]
        public void ResetForgetsTheLastCar()
        {
            BackfireTrigger t = Make(BackfireMode.Normal);
            Run(t, 0.5f, Car());
            t.Reset();
            Assert.Empty(Run(t, 1f, Car(throttle: 0f, gear: 5)));
        }

        [Fact]
        public void AReplayCarsOwnModeGoesOverThePlayers()
        {
            BackfireTrigger player = Make(BackfireMode.Normal), car = Make(BackfireMode.Off);
            player.Shifts = false;
            car.Follow(player, null);
            Assert.Equal(BackfireMode.Normal, car.Mode);
            Assert.False(car.Shifts);
            foreach (BackfireMode mode in new[] { BackfireMode.Off, BackfireMode.Antilag })
            {
                car.Follow(player, mode);
                Assert.Equal(mode, car.Mode);
            }
            Assert.Equal(BackfireMode.Normal, player.Mode);
        }

        static string SourceFile([CallerFilePath] string path = "") => path;

        [Fact]
        public void EverySoundIsShippedAndNoOther()
        {
            string sounds = Path.Combine(Path.GetDirectoryName(SourceFile()), "..", "DriftPhysicsV", "sounds");
            Assert.Equal(Directory.GetFiles(sounds, "backfire_*.wav").Select(Path.GetFileNameWithoutExtension).OrderBy(n => n, StringComparer.Ordinal),
                BackfireShot.SoundNames().OrderBy(n => n, StringComparer.Ordinal));
        }
    }
}
