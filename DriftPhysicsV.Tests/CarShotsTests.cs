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

        [Theory]
        [MemberData(nameof(Shots))]
        public void EveryZoomInRangeChangesView(int number)
        {
            var shot = (CarShot)number;
            var car = new CarPose { Up = Vector3.WorldUp, Min = new Vector3(-0.9f, -2.2f, -0.5f), Max = new Vector3(0.9f, 2.2f, 0.8f), Contact = 1f };
            car.Mount = car.Position + Vector3.WorldUp;
            // Ends of the INI's NarrowLens and WideLens ranges, and Normal.
            foreach (float lens in new[] { 0.2f, 0.6f, 1f, 1.5f, 2f })
            {
                var shots = new CarShots { Lens = lens };
                float min = shots.ClampZoom(shot, 0f, 0.25f, 3f), max = shots.ClampZoom(shot, 100f, 0.25f, 3f);
                Assert.True(min < max, $"lens {lens}: range {min} to {max}");
                foreach (float zoom in new[] { min, max })
                {
                    float near = zoom == min ? zoom * 1.02f : zoom / 1.02f;
                    ShotPose a = new CarShots { Lens = lens }.Compute(shot, car, new ShotOffsets { Zoom = zoom }, 1f / 60f);
                    ShotPose b = new CarShots { Lens = lens }.Compute(shot, car, new ShotOffsets { Zoom = near }, 1f / 60f);
                    bool changed = Math.Abs(a.Fov - b.Fov) > 1e-3f || Math.Abs(a.Distance - b.Distance) > 1e-3f || (a.Position - b.Position).Length() > 1e-3f;
                    Assert.True(changed, $"lens {lens}: zoom {near} looks the same as {zoom}");
                }
            }
        }

        /// <summary>View's width at the pivot, m.</summary>
        static float Width(ShotPose pose) => pose.Distance * (float)Math.Tan(pose.Fov * Math.PI / 360.0);
    }
}
