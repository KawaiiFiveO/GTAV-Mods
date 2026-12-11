using System;
using Xunit;

namespace DriftPhysics.Tests
{
    public class RoadModelTests
    {
        [Fact]
        public void StandsStillAtRest()
        {
            var road = new RoadModel(new Random(1));
            float pitch = road.Pitch, roll = road.Roll, rise = road.Rise;
            for (int n = 0; n < 120; n++)
            {
                road.Step(0f, 0f, 1f, 1f / 60f);
            }
            Assert.Equal(pitch, road.Pitch, 6);
            Assert.Equal(roll, road.Roll, 6);
            Assert.Equal(rise, road.Rise, 6);
        }

        [Fact]
        public void BounceGrowsWithSpeed()
        {
            // ISO 8608's n^-2 spectrum: bounce rate grows with the square root of speed, and the road's height with its
            // SpeedExponent power.
            var slow = new RoadModel(new Random(1));
            float expected = (float)Math.Pow(4.0, 0.5 + slow.SpeedExponent);
            float ratio = Rate(new RoadModel(new Random(1)), r => r.Rise, 100f / 3.6f, 0f, 1f, 60f, 20f) / Rate(slow, r => r.Rise, 25f / 3.6f, 0f, 1f, 60f, 20f);
            Assert.InRange(ratio, expected * 0.7f, expected * 1.3f);
        }

        [Fact]
        public void RoughGroundMultipliesRoughness()
        {
            var smooth = new RoadModel(new Random(1)) { Roughness = 200f };
            var rough = new RoadModel(new Random(1)) { Roughness = 25f, RoughGround = 8f };
            float a = PitchRate(smooth, 20f, 0f, 1f, 60f, 4f), b = PitchRate(rough, 20f, 1f, 1f, 60f, 4f);
            Assert.InRange(b / a, 0.98f, 1.02f);
        }

        [Fact]
        public void SettlesInTheAir()
        {
            float ground = PitchRate(new RoadModel(new Random(1)), 20f, 0f, 1f, 60f, 4f);
            float air = PitchRate(new RoadModel(new Random(1)), 20f, 0f, 0f, 60f, 4f);
            Assert.InRange(air / ground, 0f, 0.3f);
        }

        [Fact]
        public void SameRoadAtAnyFrameRate()
        {
            // The road is drawn by distance, so one seed gives one road.
            var slow = new RoadModel(new Random(1));
            var fast = new RoadModel(new Random(1));
            float scale = PitchRate(new RoadModel(new Random(1)), 20f, 0f, 1f, 60f, 4f) / (2f * (float)Math.PI * 1.8f);
            for (int n = 0; n < 150; n++)
            {
                slow.Step(20f, 0f, 1f, 1f / 30f);
            }
            for (int n = 0; n < 720; n++)
            {
                fast.Step(20f, 0f, 1f, 1f / 144f);
            }
            Assert.InRange(Math.Abs(slow.Pitch - fast.Pitch), 0f, 0.1f * scale);
            Assert.InRange(Math.Abs(slow.Roll - fast.Roll), 0f, 0.1f * scale);
        }

        [Theory]
        [InlineData(15f)]
        [InlineData(240f)]
        public void StaysFiniteAtIniLimits(float fps)
        {
            var random = new Random(1);
            var road = new RoadModel(random)
            {
                Scale = 3f,
                Roughness = 1000f,
                RoughGround = 100f,
                CrossShare = 10f,
                YawShare = 2f,
                FrequencyLimit = 30f,
                Body = new BodyPreset { Frequency = new[] { 5f, 5f, 0.3f }, Damping = new[] { 0.05f, 2f, 0.05f }, HopFrequency = 30f, HopDamping = 0.05f },
            };
            float dt = 1f / fps;
            for (int n = 0; n * dt < 10f; n++)
            {
                float t = n * dt;
                road.Wheelbase = n % 200 < 100 ? 0f : 100f;
                road.TrackWidth = n % 300 < 150 ? 0f : 100f;
                float speed = (float)random.NextDouble() * 150f, step = n % 50 == 0 ? 0f : dt;
                road.Step(speed, (float)random.NextDouble(), t % 2f < 1f ? 1f : 0f, step);
                float sum = road.Pitch + road.Roll + road.Yaw + road.Rise;
                Assert.True(!float.IsNaN(sum) && !float.IsInfinity(sum), $"{road.Pitch}, {road.Roll}, {road.Yaw}, {road.Rise} at {t} s, speed {speed}");
            }
        }

        static float PitchRate(RoadModel road, float speed, float rough, float touching, float fps, float seconds) =>
            Rate(road, r => r.Pitch, speed, rough, touching, fps, seconds);

        /// <summary>Rms of value's rate, per s, over seconds at speed, m/s, after 1 s to settle.</summary>
        static float Rate(RoadModel road, Func<RoadModel, float> value, float speed, float rough, float touching, float fps, float seconds)
        {
            float dt = 1f / fps, last = value(road);
            double sum = 0.0;
            int count = 0;
            for (int n = 0; n * dt < seconds + 1f; n++)
            {
                road.Step(speed, rough, touching, dt);
                if (n * dt >= 1f)
                {
                    float rate = (value(road) - last) / dt;
                    sum += rate * rate;
                    count++;
                }
                last = value(road);
            }
            return (float)Math.Sqrt(sum / count);
        }
    }
}
