using System;
using GTA.Math;
using Xunit;

namespace DriftPhysics.Tests
{
    public class PoleFlexTests
    {
        const float Dt = 1f / 60f;
        static readonly Vector3 Tip = new Vector3(0f, -6f, 1.2f);

        static CarPose Car(Vector3 velocity) => new CarPose { Velocity = velocity, Up = Vector3.WorldUp };

        [Fact]
        public void SteadySidewaysPushBendsByLoadOverStiffness()
        {
            var pole = new PoleFlex { RoadScale = 0f };
            Rot3 body = Rot3.FromEuler(0f, 0f, 0f);
            const float accel = 5f;
            for (int n = 0; n <= 600; n++)
            {
                pole.Step(Car(new Vector3(accel * n * Dt, 20f, 0f)), body, Tip, Dt);
            }
            float w = 2f * (float)Math.PI * pole.Frequency[1];
            float expected = -accel / (w * w);
            Assert.InRange(pole.Bend.X, expected * 1.02f, expected * 0.98f);
            Assert.InRange(Math.Abs(pole.Bend.Z), 0f, 1e-5f);
        }

        [Fact]
        public void LandingBounceDiesOut()
        {
            var pole = new PoleFlex { RoadScale = 0f };
            Rot3 body = Rot3.FromEuler(30f, 0f, 0f);
            float peak = 0f, late = 0f;
            for (int n = 0; n < 360; n++)
            {
                // Falling at 2 m/s, then on the ground from 0.5 s.
                float t = n * Dt;
                pole.Step(Car(new Vector3(0f, 0f, t < 0.5f ? -2f : 0f)), body, Tip, Dt);
                if (t >= 0.5f && t < 1.5f)
                {
                    peak = Math.Max(peak, Math.Abs(pole.Bend.Z));
                }
                else if (t >= 5f)
                {
                    late = Math.Max(late, Math.Abs(pole.Bend.Z));
                }
            }
            Assert.True(peak > 0f, "no bounce");
            Assert.True(late < peak * 0.01f, $"{late} m late against {peak} m peak");
        }

        [Fact]
        public void RoadRingsPoleAtItsFrequency()
        {
            var pole = new PoleFlex(new Random(1));
            Rot3 body = Rot3.FromEuler(0f, 0f, 0f);
            var car = new CarPose { Velocity = new Vector3(0f, 30f, 0f), Up = Vector3.WorldUp, Contact = 1f };
            const int frames = 3600;
            var bend = new float[frames];
            for (int n = 0; n < frames; n++)
            {
                pole.Step(car, body, Tip, Dt);
                bend[n] = pole.Bend.Z;
            }
            // Strongest frequency from 1 to 10 Hz, by a DFT over the last 50 s.
            float best = 0f, bestPower = 0f, sum = 0f;
            for (float f = 1f; f <= 10f; f += 0.05f)
            {
                double re = 0, im = 0;
                for (int n = 600; n < frames; n++)
                {
                    re += bend[n] * Math.Cos(2 * Math.PI * f * n * Dt);
                    im += bend[n] * Math.Sin(2 * Math.PI * f * n * Dt);
                }
                float power = (float)(re * re + im * im);
                if (power > bestPower)
                {
                    best = f;
                    bestPower = power;
                }
            }
            for (int n = 600; n < frames; n++)
            {
                sum += bend[n] * bend[n];
            }
            float rms = (float)Math.Sqrt(sum / (frames - 600));
            Assert.InRange(best, pole.Frequency[0] - 0.4f, pole.Frequency[0] + 0.4f);
            Assert.InRange(rms, 1e-4f, 0.05f);
        }

        [Fact]
        public void TeleportStartsOver()
        {
            var pole = new PoleFlex { RoadScale = 0f };
            Rot3 body = Rot3.FromEuler(0f, 0f, 0f);
            pole.Step(Car(new Vector3(0f, 20f, 0f)), body, Tip, Dt);
            pole.Step(Car(new Vector3(0f, -200f, 0f)), body, Tip, Dt);
            Assert.Equal(0f, pole.Bend.Length());
        }

        [Fact]
        public void BendTurnsCameraTowardTheCar()
        {
            var pole = new PoleFlex { RoadScale = 0f };
            Rot3 body = Rot3.FromEuler(0f, 0f, 0f);
            // Pushed left: the tip bends right, and the camera turns left, back toward the car.
            for (int n = 0; n <= 120; n++)
            {
                pole.Step(Car(new Vector3(-5f * n * Dt, 20f, 0f)), body, Tip, Dt);
            }
            pole.Slope(6f, out float heading, out _);
            Assert.True(pole.Bend.X > 0f && heading > 0f, $"bend {pole.Bend.X} m, heading {heading} deg");
        }
    }
}
