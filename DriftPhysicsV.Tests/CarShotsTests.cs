using System;
using GTA.Math;
using Xunit;

namespace DriftPhysics.Tests
{
    public class CarShotsTests
    {
        /// <summary>Shots that Compute places, as numbers; CarShot is internal.</summary>
        public static TheoryData<int> Shots()
        {
            var shots = new TheoryData<int>();
            foreach (CarShot shot in Enum.GetValues(typeof(CarShot)))
            {
                // Car Camera handles these itself.
                if (shot != CarShot.ManualDrone && shot != CarShot.Automatic)
                {
                    shots.Add((int)shot);
                }
            }
            return shots;
        }

        [Theory]
        [MemberData(nameof(Shots))]
        public void EveryShotStaysFiniteAndInRange(int number)
        {
            var shot = (CarShot)number;
            var shots = new CarShots();
            var offsets = new ShotOffsets { Yaw = 20f, Pitch = -10f, Zoom = 1.2f };
            for (int n = 0; n < 600; n++)
            {
                // 30 m/s around a 40 m circle, with a long frame now and then.
                float t = n / 60f, angle = 30f * t / 40f, dt = n % 97 == 0 ? 0.5f : 1f / 60f;
                float heading = angle * 180f / (float)Math.PI;
                var car = new CarPose
                {
                    Position = new Vector3(40f * (float)Math.Cos(angle), 40f * (float)Math.Sin(angle), 0f),
                    Velocity = CarShots.Forward(heading, 0f) * 30f,
                    Up = Vector3.WorldUp,
                    Heading = heading,
                    Roll = 3f,
                    Min = new Vector3(-0.9f, -2.2f, -0.5f),
                    Max = new Vector3(0.9f, 2.2f, 0.8f),
                    Contact = 1f,
                };
                car.Mount = car.Position + Vector3.WorldUp;
                car.RearMount = car.Position - CarShots.Forward(heading, 0f) * 2f;
                ShotPose pose = shots.Compute(shot, car, offsets, dt);

                foreach (float v in new[] { pose.Pivot.X, pose.Pivot.Y, pose.Pivot.Z, pose.Heading, pose.Pitch, pose.Roll, pose.Distance, pose.Fov })
                {
                    Assert.False(float.IsNaN(v) || float.IsInfinity(v), $"not finite at {t} s");
                }
                Assert.InRange(pose.Fov, 8f, 100f);
                Assert.InRange(pose.Pitch, -80f, 30f);
                Assert.InRange(pose.Heading, -180f, 180f);
                Assert.InRange(pose.Distance, 0f, 100f);
            }
        }

        [Theory]
        [InlineData(0.6f)]
        [InlineData(1.5f)]
        public void LensKeepsCarSizeWithKeepFraming(float lens)
        {
            var car = new CarPose { Up = Vector3.WorldUp, Min = new Vector3(-0.9f, -2.2f, -0.5f), Max = new Vector3(0.9f, 2.2f, 0.8f) };
            ShotPose normal = new CarShots().Compute(CarShot.Chase, car, ShotOffsets.None, 1f / 60f);
            ShotPose other = new CarShots { Lens = lens }.Compute(CarShot.Chase, car, ShotOffsets.None, 1f / 60f);
            Assert.Equal(Width(normal), Width(other), 3);
        }

        /// <summary>View's width at the pivot, m.</summary>
        static float Width(ShotPose pose) => pose.Distance * (float)Math.Tan(pose.Fov * Math.PI / 360.0);
    }
}
