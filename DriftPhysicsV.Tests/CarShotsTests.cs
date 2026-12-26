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

        [Fact]
        public void DashCamTakesItsFovAndTiltWithTestsOverThem()
        {
            var car = new CarPose { Up = Vector3.WorldUp, Min = new Vector3(-0.9f, -2.2f, -0.5f), Max = new Vector3(0.9f, 2.2f, 0.8f) };
            var shots = new CarShots { DashMotion = DashMotion.Spring, DashFov = 95f, DashTilt = 2f };
            ShotPose pose = shots.Compute(CarShot.DashCam, car, ShotOffsets.None, 1f / 60f);
            Assert.Equal(95f, pose.Fov, 3);
            Assert.Equal(2f, pose.Pitch, 3);
            shots.TestFov = 70f;
            shots.TestTilt = -6f;
            pose = shots.Compute(CarShot.DashCam, car, ShotOffsets.None, 1f / 60f);
            Assert.Equal(70f, pose.Fov, 3);
            Assert.Equal(-6f, pose.Pitch, 3);
        }

        [Fact]
        public void FisheyeSetsTheDashCamsFovAndTiltButNotTheRearCams()
        {
            var car = new CarPose { Up = Vector3.WorldUp, Min = new Vector3(-0.9f, -2.2f, -0.5f), Max = new Vector3(0.9f, 2.2f, 0.8f) };
            var shots = new CarShots { DashMotion = DashMotion.Spring, Fisheye = true };
            ShotPose dash = shots.Compute(CarShot.DashCam, car, ShotOffsets.None, 1f / 60f);
            Assert.Equal(Math.Max(shots.FisheyeRenderFov, CarShots.FisheyeFill(shots.FisheyeFov, shots.Aspect)), dash.Fov, 3);
            Assert.Equal(shots.FisheyeTilt, dash.Pitch, 3);
            shots.FisheyeRenderFov = 99f;
            Assert.Equal(99f, shots.Compute(CarShot.DashCam, car, ShotOffsets.None, 1f / 60f).Fov, 3);
            ShotPose rear = new CarShots { DashMotion = DashMotion.Spring, Fisheye = true }.Compute(CarShot.RearCam, car, ShotOffsets.None, 1f / 60f);
            Assert.Equal(shots.DashFov, rear.Fov, 3);
            shots.TestFov = 70f;
            Assert.Equal(70f, shots.Compute(CarShot.DashCam, car, ShotOffsets.None, 1f / 60f).Fov, 3);
        }

        [Fact]
        public void DoorMountSitsBehindTheHingeOutsideTheDoorAtTheWindow()
        {
            var min = new Vector3(-0.95f, -2.2f, -0.5f);
            var max = new Vector3(0.95f, 2.2f, 0.8f);
            Vector3 left = CarShots.DoorMountPoint(new Vector3(-0.85f, 0.6f, 0.1f), new Vector3(-0.8f, 0f, 0.45f), min, max, false,
                0.9f, 0.15f, 0.05f, out float leftSide);
            Assert.Equal(-1f, leftSide);
            Assert.Equal(-1.0f, left.X, 3);
            Assert.Equal(-0.3f, left.Y, 3);
            Assert.Equal(0.5f, left.Z, 3);
            // The passenger's door, mirrored.
            Vector3 right = CarShots.DoorMountPoint(new Vector3(0.85f, 0.6f, 0.1f), new Vector3(0.8f, 0f, 0.45f), min, max, true,
                0.9f, 0.15f, 0.05f, out float rightSide);
            Assert.Equal(1f, rightSide);
            Assert.Equal(-left.X, right.X, 3);
            Assert.Equal(left.Y, right.Y, 3);
            Assert.Equal(left.Z, right.Z, 3);
        }

        [Fact]
        public void DoorMountFollowsTheHingesSideAndFallsBackToTheBox()
        {
            var min = new Vector3(-0.95f, -2.2f, -0.5f);
            var max = new Vector3(0.95f, 2.2f, 0.8f);
            // A right-hand-drive car's driver's door is on the right.
            CarShots.DoorMountPoint(new Vector3(0.85f, 0.6f, 0.1f), null, min, max, false, 0.9f, 0.15f, 0f, out float side);
            Assert.Equal(1f, side);
            Vector3 box = CarShots.DoorMountPoint(null, null, min, max, false, 0.9f, 0.15f, 0f, out side);
            Assert.Equal(-1f, side);
            Assert.Equal(min.X, box.X, 3);
            Assert.InRange(box.Z, min.Z, max.Z);
            CarShots.DoorMountPoint(null, null, min, max, true, 0.9f, 0.15f, 0f, out side);
            Assert.Equal(1f, side);
        }

        [Theory]
        [InlineData(-1f)]
        [InlineData(1f)]
        public void DoorCamAimsOutFromItsSideWithItsTiltAndLens(float side)
        {
            var car = new CarPose { Up = Vector3.WorldUp, Heading = 30f, Min = new Vector3(-0.9f, -2.2f, -0.5f), Max = new Vector3(0.9f, 2.2f, 0.8f),
                DoorMount = new Vector3(side, 0f, 0.5f), DoorOut = side };
            var shots = new CarShots { DashMotion = DashMotion.Spring };
            ShotPose pose = shots.Compute(CarShot.DoorCam, car, ShotOffsets.None, 1f / 60f);
            // Heading turns left with positive degrees.
            Assert.Equal(30f - side * shots.DoorYaw, pose.Heading, 3);
            Assert.Equal(shots.DoorTilt, pose.Pitch, 3);
            Assert.Equal(shots.DoorFov, pose.Fov, 3);
            Assert.True(pose.Inside);
            Assert.Equal(car.DoorMount, pose.Position);
            var fisheye = new CarShots { DashMotion = DashMotion.Spring, Fisheye = true };
            float fill = CarShots.FisheyeFill(fisheye.DoorFisheyeFov, fisheye.Aspect);
            // 120 deg across at 16:9 needs a frame past MaxFov, or its corners show black.
            Assert.True(fill > CarShots.MaxFov, $"fill {fill}");
            Assert.Equal(fill, fisheye.Compute(CarShot.DoorCam, car, ShotOffsets.None, 1f / 60f).Fov, 3);
            Assert.Equal(1f, fisheye.ClampZoom(CarShot.DoorCam, 1f, 0.5f, 2f), 3);
        }

        /// <summary>DriftPhysicsV.fx's fisheye on a frame of FisheyeFill: the corner's place in the frame, 1 at its corner.</summary>
        [Theory]
        [InlineData(16f / 9f, 115f)]
        [InlineData(16f / 9f, 100f)]
        [InlineData(16f / 10f, 100f)]
        [InlineData(16f / 10f, 115f)]
        [InlineData(21f / 9f, 120f)]
        [InlineData(16f / 9f, 160f)]
        public void FisheyeFillReachesTheCornersAndNoFarther(float aspect, float fisheyeFov)
        {
            double corner = Math.Sqrt(aspect * aspect + 1.0) / 2.0;
            double theta = corner / aspect * fisheyeFov * Math.PI / 180.0;
            double Reach(float fov) => Math.Tan(theta) * 0.5 / Math.Tan(fov * Math.PI / 360.0) / corner;
            float fill = CarShots.FisheyeFill(fisheyeFov, aspect);
            if (fill >= CarShots.MaxFisheyeRender)
            {
                Assert.Equal(CarShots.MaxFisheyeRender, fill, 3);
                return;
            }
            Assert.True(Reach(fill) <= 1.0, $"{Reach(fill)} at {fill} deg");
            Assert.True(Reach(fill - 0.2f) > 1.0, $"{Reach(fill - 0.2f)} at {fill - 0.2f} deg");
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

        [Theory]
        [MemberData(nameof(Shots))]
        public void TiltHeldAtLimitTurnsBackAtOnce(int number)
        {
            var shot = (CarShot)number;
            if (shot == CarShot.Drone || shot == CarShot.FrontDrone)
            {
                return;
            }
            var car = new CarPose { Up = Vector3.WorldUp, Min = new Vector3(-0.9f, -2.2f, -0.5f), Max = new Vector3(0.9f, 2.2f, 0.8f), Contact = 1f };
            car.Mount = car.Position + Vector3.WorldUp;
            // Ends of Car Camera's offset range.
            foreach (float start in new[] { 60f, -70f })
            {
                var shots = new CarShots();
                var o = new ShotOffsets { Pitch = start, Zoom = 1f };
                ShotPose pose = shots.Compute(shot, car, o, 1f / 60f);
                o.Pitch -= shots.PitchExcess;
                pose = shots.Compute(shot, car, o, 1f / 60f);
                Assert.InRange(Math.Abs(shots.PitchExcess), 0f, 0.01f);
                o.Pitch -= Math.Sign(start);
                ShotPose back = shots.Compute(shot, car, o, 1f / 60f);
                Assert.True(Math.Abs(back.Pitch - pose.Pitch) > 0.5f, $"from {start}: pitch {pose.Pitch} to {back.Pitch}");
            }
        }

        [Fact]
        public void PoleCamHoldsCarInPlaceInFrame()
        {
            var level = new CarPose { Position = new Vector3(10f, -5f, 2f), Up = Vector3.WorldUp, Min = new Vector3(-0.9f, -2.2f, -0.5f), Max = new Vector3(0.9f, 2.2f, 0.8f) };
            Vector3 seen = CarInView(level);
            var shots = new CarShots { PoleLevel = 0f };
            ShotPose pose = shots.Compute(CarShot.PoleCam, level, ShotOffsets.None, 1f / 60f);
            Assert.True(pose.Position.Y < level.Position.Y + level.Min.Y && pose.Position.Z > level.Position.Z + level.Max.Z, $"camera at {pose.Position}");
            Assert.InRange(Math.Abs(pose.Pitch + shots.PoleTilt), 0f, 0.01f);
            foreach (var turn in new[] { new Vector3(70f, 0f, 0f), new Vector3(-120f, 12f, 0f), new Vector3(15f, -8f, 20f) })
            {
                CarPose car = level;
                car.Heading = turn.X;
                car.Pitch = turn.Y;
                car.Roll = turn.Z;
                Vector3 other = CarInView(car);
                Assert.True((other - seen).Length() < 1e-3f, $"car at {other} in view at {turn}, against {seen}");
            }
        }

        [Fact]
        public void PoleCamViewLagsInTurns()
        {
            var shots = new CarShots { PoleFollow = 1f };
            shots.Pole.Scale = 0f;
            var car = new CarPose { Up = Vector3.WorldUp, Min = new Vector3(-0.9f, -2.2f, -0.5f), Max = new Vector3(0.9f, 2.2f, 0.8f) };
            ShotPose pose = default;
            // Turning left at 30 deg/s for 5 s: the view trails by the turn rate over the follow rate.
            for (int n = 0; n <= 300; n++)
            {
                car.Heading = CarShots.Wrap(30f * n / 60f);
                pose = shots.Compute(CarShot.PoleCam, car, ShotOffsets.None, 1f / 60f);
            }
            Assert.InRange(CarShots.Wrap(car.Heading - pose.Heading), 28f, 32f);
        }

        [Fact]
        public void PoleCamLevelsTiltByShare()
        {
            var car = new CarPose { Up = Vector3.WorldUp, Roll = 20f, Min = new Vector3(-0.9f, -2.2f, -0.5f), Max = new Vector3(0.9f, 2.2f, 0.8f) };
            foreach (float level in new[] { 0f, 0.5f, 1f })
            {
                var shots = new CarShots { PoleLevel = level };
                ShotPose pose = shots.Compute(CarShot.PoleCam, car, ShotOffsets.None, 1f / 60f);
                // Roll about the view's own axis after the tilt down; only the share left of the car's roll.
                Assert.InRange(pose.Roll, 20f * (1f - level) * 0.9f - 0.5f, 20f * (1f - level) * 1.1f + 0.5f);
            }
        }

        /// <summary>Car's middle in a fresh pole cam's view, fixed to the car: X right, Y forward, Z up, m.</summary>
        static Vector3 CarInView(CarPose car)
        {
            ShotPose pose = new CarShots { PoleLevel = 0f }.Compute(CarShot.PoleCam, car, ShotOffsets.None, 1f / 60f);
            return Rot3.FromEuler(pose.Heading, pose.Pitch, pose.Roll).TransposedTimes(car.Position - pose.Position);
        }

        /// <summary>View's width at the pivot, m.</summary>
        static float Width(ShotPose pose) => pose.Distance * (float)Math.Tan(pose.Fov * Math.PI / 360.0);
    }
}
