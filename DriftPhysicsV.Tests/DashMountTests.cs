using System;
using GTA.Math;
using Xunit;

namespace DriftPhysics.Tests
{
    public class DashMountTests
    {
        [Fact]
        public void EulerRoundTrip()
        {
            var random = new Random(1);
            for (int i = 0; i < 10000; i++)
            {
                float h = (float)(random.NextDouble() * 360 - 180), p = (float)(random.NextDouble() * 170 - 85), r = (float)(random.NextDouble() * 360 - 180);
                Rot3.FromEuler(h, p, r).ToEuler(out float h2, out float p2, out float r2);
                Assert.InRange(Math.Abs(CarShots.Wrap(h - h2)), 0f, 0.01f);
                Assert.InRange(Math.Abs(p - p2), 0f, 0.01f);
                Assert.InRange(Math.Abs(CarShots.Wrap(r - r2)), 0f, 0.01f);
            }
        }

        [Fact]
        public void ForwardMatchesRotation()
        {
            Vector3 forward = CarShots.Forward(30f, 10f);
            Rot3 m = Rot3.FromEuler(30f, 10f, 25f);
            Assert.InRange((forward - new Vector3(m.M01, m.M11, m.M21)).Length(), 0f, 1e-5f);
        }

        [Fact]
        public void ParkedOnLevelGroundLooksAhead()
        {
            var mount = Still();
            var car = new CarPose { Heading = 30f };
            float heading = 0f, pitch = 0f, roll = 0f;
            for (int n = 0; n < 60; n++)
            {
                mount.Pose(car, 0f, -4f, 0f, 1f, 1f / 60f, out heading, out pitch, out roll);
            }
            Assert.Equal(30f, heading, 3);
            Assert.Equal(-4f, pitch, 3);
            Assert.Equal(0f, roll, 3);
        }

        [Theory]
        [InlineData(30f)]
        [InlineData(60f)]
        [InlineData(144f)]
        public void BrakingLeansAsSpring(float fps)
        {
            // 8 m/s² from 20 m/s at 2 s; steady lean is Lever times the deceleration over the mount's frequency squared.
            var mount = Still();
            float dt = 1f / fps, sum = 0f, expected = Lean(mount.Lever, MountPreset.Road.Frequency[0]);
            int samples = 0;
            var position = Vector3.Zero;
            for (int n = 0; n * dt < 4f; n++)
            {
                float t = n * dt, speed = t < 2f ? 20f : 20f - 8f * (t - 2f);
                var velocity = new Vector3(0f, speed, 0f);
                position += velocity * dt;
                float pitch = Relative(mount, new CarPose { Position = position, Velocity = velocity }, 0f, 1f, dt).Y;
                if (t >= 3f)
                {
                    sum += pitch;
                    samples++;
                }
            }
            Assert.InRange(sum / samples, expected * 0.85f, expected * 1.15f);
        }

        [Fact]
        public void TeleportStartsOver()
        {
            var mount = Still();
            float dt = 1f / 60f, heading = 0f, worst = 0f;
            var position = Vector3.Zero;
            for (int n = 0; n < 240; n++)
            {
                if (n == 120)
                {
                    position += new Vector3(500f, 0f, 0f);
                    heading += 90f;
                }
                Vector3 velocity = CarShots.Forward(heading, 0f) * 20f;
                position += velocity * dt;
                Vector3 angle = Relative(mount, new CarPose { Position = position, Velocity = velocity, Heading = heading }, 0f, 1f, dt);
                if (n >= 120)
                {
                    worst = Math.Max(worst, angle.Length());
                }
            }
            Assert.InRange(worst, 0f, 0.05f);
        }

        [Theory]
        [InlineData(15f)]
        [InlineData(60f)]
        [InlineData(240f)]
        public void StaysFiniteAtIniMaximums(float fps)
        {
            var mount = new DashMount(new Random(1)) { Preset = MountPreset.Track, WobbleScale = 3f, ImpactKick = 5f };
            mount.Road.Scale = 3f;
            mount.Road.RoughGround = 100f;
            DriveRoughRoad(mount, fps);
        }

        /// <summary>
        /// Drives 20 s on dirt, turning and tilting, with bumps, 1 s jumps, and paused frames; fails when the camera's angle
        /// against the car is not finite.
        /// </summary>
        static void DriveRoughRoad(DashMount mount, float fps)
        {
            var random = new Random(2);
            float dt = 1f / fps, heading = 0f;
            var position = Vector3.Zero;
            for (int n = 0; n * dt < 20f; n++)
            {
                float t = n * dt;
                heading += 20f * dt;
                Vector3 velocity = CarShots.Forward(heading, 0f) * 40f + new Vector3(0f, 0f, random.Next(50) == 0 ? 3f : 0f);
                position += velocity * dt;
                var car = new CarPose
                {
                    Position = position,
                    Velocity = velocity,
                    Heading = heading,
                    Pitch = 3f * (float)Math.Sin(t * 9f),
                    Roll = 2f * (float)Math.Sin(t * 7f),
                };
                float contact = t % 10f < 1f ? 0f : 1f, step = n % 100 == 0 ? 0f : dt;
                Vector3 angle = Relative(mount, car, 1f, contact, step);
                Assert.True(!float.IsNaN(angle.Length()) && !float.IsInfinity(angle.Length()), $"{angle} deg at {t} s, contact {contact}, step {step}");
            }
        }

        [Fact]
        public void PresetLoadsWithFallbacks()
        {
            const string text = "[DashCam.Road]\nMountFrequency = 10.5, 11\nMountDamping = 0.5\nBodyFrequency = 1.1, 1.6, x\nWheelHop = 12.5, 0.4\n";
            Culture.Run("pt-BR", () => IniFileTests.WithIni(text, ini =>
            {
                MountPreset preset = MountPreset.Load(ini, "DashCam.Road", MountPreset.Road);
                Assert.Equal(new[] { 10.5f, 11f }, preset.Frequency);
                Assert.Equal(MountPreset.Road.Damping, preset.Damping);
                Assert.Equal(MountPreset.Road.Gain, preset.Gain);
                Assert.Equal(BodyPreset.Road.Frequency, preset.Body.Frequency);
                Assert.Equal(BodyPreset.Road.Damping, preset.Body.Damping);
                Assert.Equal(12.5f, preset.Body.HopFrequency);
                Assert.Equal(0.4f, preset.Body.HopDamping);
            }));
        }

        [Fact]
        public void PresetClampsValues()
        {
            const string text = "[DashCam.Track]\nMountFrequency = 0, 99\nBodyFrequency = 0, 9, 1\nBodyDamping = 0, 0, 9\nWheelHop = 1, 0\n";
            IniFileTests.WithIni(text, ini =>
            {
                MountPreset preset = MountPreset.Load(ini, "DashCam.Track", MountPreset.Track);
                Assert.Equal(new[] { 0.5f, 30f }, preset.Frequency);
                Assert.Equal(new[] { 0.3f, 5f, 1f }, preset.Body.Frequency);
                Assert.Equal(new[] { 0.05f, 0.05f, 2f }, preset.Body.Damping);
                Assert.Equal(3f, preset.Body.HopFrequency);
                Assert.Equal(0.05f, preset.Body.HopDamping);
            });
        }

        /// <summary>Camera's yaw, pitch, and roll against the car, deg, after one frame of the mount looking ahead.</summary>
        static Vector3 Relative(DashMount mount, CarPose car, float rough, float contact, float dt)
        {
            mount.Pose(car, 0f, 0f, rough, contact, dt, out float h, out float p, out float r);
            Rot3 relative = Rot3.FromEuler(car.Heading, car.Pitch, car.Roll).Transposed() * Rot3.FromEuler(h, p, r);
            relative.ToEuler(out float yaw, out float pitch, out float roll);
            return new Vector3(yaw, pitch, roll);
        }

        /// <summary>A mount without the road's motion.</summary>
        static DashMount Still()
        {
            var mount = new DashMount(new Random(1));
            mount.Road.Scale = 0f;
            mount.Restart();
            return mount;
        }

        /// <summary>Mount's steady lean at 8 m/s², deg.</summary>
        static float Lean(float lever, float frequency) => (float)(lever * 8.0 / Math.Pow(2.0 * Math.PI * frequency, 2) * 180.0 / Math.PI);
    }
}
