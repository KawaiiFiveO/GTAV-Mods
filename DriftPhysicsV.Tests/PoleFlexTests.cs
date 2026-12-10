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
            var pole = new PoleFlex();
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
            var pole = new PoleFlex();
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
        public void TeleportStartsOver()
        {
            var pole = new PoleFlex();
            Rot3 body = Rot3.FromEuler(0f, 0f, 0f);
            pole.Step(Car(new Vector3(0f, 20f, 0f)), body, Tip, Dt);
            pole.Step(Car(new Vector3(0f, -200f, 0f)), body, Tip, Dt);
            Assert.Equal(0f, pole.Bend.Length());
        }

        [Fact]
        public void BendTurnsCameraTowardTheCar()
        {
            var pole = new PoleFlex();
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
