using System;
using GTA.Math;
using Xunit;

namespace DriftPhysics.Tests
{
    public class DriftFxTests
    {
        const float Dt = 1f / 60f;

        [Fact]
        public void TriangleCountShowsLastFrameUsedAndRefused()
        {
            DriftFx.NewFrame();
            for (int i = 0; i < DriftFx.MaxTriangles; i++)
            {
                Assert.True(DriftFx.TakeTriangle());
            }
            Assert.False(DriftFx.TakeTriangle());
            Assert.False(DriftFx.TakeTriangle());
            DriftFx.NewFrame();
            Assert.Equal(DriftFx.MaxTriangles, DriftFx.LastUsed);
            Assert.Equal(2, DriftFx.LastRefused);
            Assert.True(DriftFx.TakeTriangle());
            DriftFx.NewFrame();
            Assert.Equal(1, DriftFx.LastUsed);
            Assert.Equal(0, DriftFx.LastRefused);
        }

        [Fact]
        public void WindIsStillAtZeroScale()
        {
            var wind = new Wind(new Random(1)) { Scale = 0f };
            wind.Update(true, Circling(1f, 15f), false, Dt);
            Assert.Equal(Vector3.Zero, wind.At(new Vector3(1f, 2f, 0.5f), 1f, out Vector3 spin));
            Assert.Equal(Vector3.Zero, spin);
        }

        [Fact]
        public void TurbulenceKeepsVolumeAndSpinsAtHalfItsCurl()
        {
            var wind = new Wind(new Random(1));
            const float h = 0.01f;
            var random = new Random(2);
            for (int n = 0; n < 20; n++)
            {
                var p = new Vector3((float)random.NextDouble() * 20f, (float)random.NextDouble() * 20f, (float)random.NextDouble() * 3f);
                Vector3 dx = Diff(wind, p, new Vector3(h, 0f, 0f)), dy = Diff(wind, p, new Vector3(0f, h, 0f)), dz = Diff(wind, p, new Vector3(0f, 0f, h));
                float divergence = dx.X + dy.Y + dz.Z;
                var curl = new Vector3(dy.Z - dz.Y, dz.X - dx.Z, dx.Y - dy.X);
                wind.Turbulence(p, out Vector3 spin);
                Assert.InRange(Math.Abs(divergence), 0f, 0.02f);
                Assert.InRange((spin - curl * 0.5f).Length(), 0f, 0.02f);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void BrakingMakesGustOnlyWhenOn(bool brakeGust)
        {
            var wind = new Wind(new Random(1)) { BrakeGust = brakeGust };
            float most = 0f;
            for (float t = 0f; t < 3f; t += Dt)
            {
                // 30 m/s, braking at 10 m/s² from 1 s.
                wind.Update(true, Straight(t, t < 1f ? 30f : Math.Max(10f, 30f - 10f * (t - 1f))), false, Dt);
                most = Math.Max(most, wind.Gust);
            }
            Assert.Equal(brakeGust, most > 0.5f);
        }

        [Fact]
        public void SmokeStaysUnderMaxPuffsAndFadesOut()
        {
            var random = new Random(1);
            var wind = new Wind(random);
            var smoke = new DriftSmoke(random, wind);
            var contact = new[] { true, true, true, true };
            float t = 0f;
            // Puffs live at most 2.2 s, and the burst about 1.7 s.
            for (; t < 6f; t += Dt)
            {
                FxCar car = Circling(t, 40f);
                if (t == 0f)
                {
                    smoke.Burst(car);
                }
                wind.Update(true, car, false, Dt);
                smoke.Emit(true, car, Hubs(car), contact);
                smoke.Move(true, car, Dt);
                Assert.InRange(smoke.Puffs.Count, 0, DriftSmoke.MaxPuffs);
            }
            Assert.NotEmpty(smoke.Puffs);
            for (float stop = t + 3f; t < stop; t += Dt)
            {
                FxCar car = Circling(t, 40f);
                wind.Update(true, car, false, Dt);
                smoke.Emit(false, car, Hubs(car), contact);
                smoke.Move(true, car, Dt);
            }
            Assert.Empty(smoke.Puffs);
        }

        [Fact]
        public void EveryAccentBurstEndsWithinLimits()
        {
            var random = new Random(1);
            var accents = new DriftAccents(random, new Wind(random));
            FxCar car = Circling(1f, 20f);
            foreach (AccentEvent e in Enum.GetValues(typeof(AccentEvent)))
            {
                for (int variant = 0; variant < DriftAccents.VariantsOf(e); variant++)
                {
                    accents.Start(e, variant, 1);
                    for (int step = 0; step < 100 && accents.Busy; step++)
                    {
                        accents.Step(true, car, 12);
                        accents.Move(1f / 12f);
                        Assert.InRange(accents.Accents.Count, 0, DriftAccents.MaxAccents);
                        Assert.InRange(accents.Spikes.Count, 0, DriftAccents.MaxSpikes);
                    }
                    Assert.False(accents.Busy, $"{e} variant {variant} still running");
                }
            }
        }

        [Fact]
        public void AccentVariantRepeatsAtMostTwice()
        {
            var accents = new DriftAccents(new Random(1), new Wind(new Random(1)));
            foreach (AccentEvent e in Enum.GetValues(typeof(AccentEvent)))
            {
                int count = DriftAccents.VariantsOf(e), last = -1, run = 0;
                for (int i = 0; i < 300; i++)
                {
                    int v = accents.PickVariant(e);
                    Assert.InRange(v, 0, count - 1);
                    run = v == last ? run + 1 : 1;
                    last = v;
                    Assert.True(count == 1 || run <= 2, $"{e} picked {v} {run} times in a row");
                }
            }
        }

        [Theory]
        [InlineData(true, false, 0, 1)]
        [InlineData(false, true, 2, 3)]
        public void CirclesStartOnChosenWheelsAndEnd(bool rear, bool front, int low, int high)
        {
            var circles = new WheelCircles(new Random(1));
            circles.Start(rear, front);
            Assert.Equal(2, circles.Circles.Count);
            for (int step = 0; step < 8 && circles.Circles.Count > 0; step++)
            {
                foreach (WheelCircle c in circles.Circles)
                {
                    Assert.InRange(c.Wheel, low, high);
                    if (c.Step >= 0)
                    {
                        Assert.InRange(WheelCircles.Cell(c), 0, 2 * WheelCircles.Frames - 1);
                    }
                }
                circles.Step();
            }
            Assert.Empty(circles.Circles);
        }

        [Fact]
        public void CircleQuadIsSquareAndFacesCamera()
        {
            FxCar car = Straight(0f, 0f);
            Vector3 hub = car.At(0.8f, -1.3f, -0.2f);
            var circle = new WheelCircle { Wheel = 1, Step = 0, Angle = 0.7f };

            Assert.True(WheelCircles.Quad(circle, car, hub, DriftSmoke.WheelRadius, 0f, car.At(6f, -3f, 1f), out _, out Vector3 x, out Vector3 y));
            Assert.Equal(x.Length(), y.Length(), 4);
            Assert.InRange(Math.Abs(Vector3.Dot(x, y)), 0f, 1e-4f);

            Assert.False(WheelCircles.Quad(circle, car, hub, DriftSmoke.WheelRadius, 0f, car.At(-8f, -1.3f, 0f), out _, out _, out _));
            circle.Step = -1;
            Assert.False(WheelCircles.Quad(circle, car, hub, DriftSmoke.WheelRadius, 0f, car.At(6f, -3f, 1f), out _, out _, out _));
        }

        /// <summary>Change in turbulence across a step either way from p.</summary>
        static Vector3 Diff(Wind wind, Vector3 p, Vector3 step) => (wind.Turbulence(p + step, out _) - wind.Turbulence(p - step, out _)) * (0.5f / step.Length());

        /// <summary>Car at time t, s, going north at speed, m/s.</summary>
        static FxCar Straight(float t, float speed) => Car(new Vector3(0f, speed * t, 0f), 0f, speed, 0f, 0f);

        /// <summary>Car at time t, s, drifting left around a 30 m circle at speed, m/s, sliding 35°.</summary>
        static FxCar Circling(float t, float speed)
        {
            const float radius = 30f;
            float angle = speed * t / radius;
            var position = new Vector3(radius * (float)Math.Cos(angle), radius * (float)Math.Sin(angle), 0f);
            float heading = angle * 180f / (float)Math.PI + 35f;
            return Car(position, heading, speed, 35f, speed / radius);
        }

        static FxCar Car(Vector3 position, float heading, float speed, float slip, float yaw)
        {
            Vector3 forward = CarShots.Forward(heading, 0f), travel = CarShots.Forward(heading - slip, 0f);
            return new FxCar
            {
                Handle = 1,
                Position = position,
                Forward = forward,
                Right = Vector3.Cross(forward, Vector3.WorldUp),
                Up = Vector3.WorldUp,
                GroundUp = Vector3.WorldUp,
                Velocity = travel * speed,
                Speed = speed,
                SlipAngle = slip,
                Yaw = yaw,
                Min = new Vector3(-0.9f, -2.2f, -0.5f),
                Max = new Vector3(0.9f, 2.2f, 0.8f),
                Height = 0.5f,
            };
        }

        /// <summary>Wheel hubs in DriftSmoke's order: rear left, rear right, front left, front right.</summary>
        static Vector3[] Hubs(FxCar car) => new[] { car.At(-0.8f, -1.3f, -0.2f), car.At(0.8f, -1.3f, -0.2f), car.At(-0.8f, 1.3f, -0.2f), car.At(0.8f, 1.3f, -0.2f) };

        [Fact]
        public void SmokeLeavesRoomForTheAuras()
        {
            Assert.Equal(560, DriftFx.SmokeRoom(600, 40, 0));
            Assert.Equal(320, DriftFx.SmokeRoom(600, 40, 240));
        }

        [Fact]
        public void SmokeKeepsItsLeastWhateverTheAurasWant()
        {
            Assert.Equal(DriftFx.SmokeLeast, DriftFx.SmokeRoom(600, 40, 720));
            Assert.Equal(DriftFx.SmokeLeast - 20, DriftFx.SmokeRoom(DriftFx.SmokeLeast + 20, 40, 240));
            Assert.Equal(0, DriftFx.SmokeRoom(30, 40, 240));
        }
    }
}
