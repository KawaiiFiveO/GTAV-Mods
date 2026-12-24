using GTA.Math;
using Xunit;

namespace DriftPhysics.Tests
{
    public class AirControlTests
    {
        const string Settings = "[AirControl]\nPitch = 0.5\nRoll = 0.25\nYaw = 0\n";

        readonly AirControl air = DrivenCar.Load(new AirControl(), (m, file) => m.Load(file), Settings);
        readonly VehicleState car = DrivenCar.Moving(20f);

        public AirControlTests()
        {
            car.InAir = true;
        }

        /// <summary>A frame where the game changed the rotation from last frame's by change.</summary>
        Vector3 Frame(Vector3 last, Vector3 change)
        {
            car.AppliedWorldSpin = last;
            car.WorldSpin = last + change;
            DrivenCar.Next(car);
            air.Update(car, true);
            return car.SpinDelta;
        }

        static void AssertClose(Vector3 expected, Vector3 actual) => Assert.True((expected - actual).Length() < 1e-5f, $"{expected}, {actual}");

        [Fact]
        public void KeepsTheTakeoffsRotationAndPartOfWhatChangesIt()
        {
            var takeoff = new Vector3(1f, 2f, 3f);
            AssertClose(Vector3.Zero, Frame(Vector3.Zero, takeoff));
            Assert.False(air.Player.Active);
            AssertClose(new Vector3(-0.5f, -0.75f, -1f), Frame(takeoff, new Vector3(1f, 1f, 1f)));
            Assert.True(air.Player.Active);
            AssertClose(Vector3.Zero, Frame(takeoff, Vector3.Zero));
        }

        [Fact]
        public void ScalesTheYawAssistInTheAirOnly()
        {
            Frame(Vector3.Zero, Vector3.Zero);
            Assert.Equal(0f, car.AirYawScale);
            car.AirYawScale = 1f;
            car.InAir = false;
            Frame(Vector3.Zero, Vector3.Zero);
            Assert.Equal(1f, car.AirYawScale);
        }

        [Fact]
        public void LandingACollisionAndAnotherCarStartOver()
        {
            var change = new Vector3(1f, 1f, 1f);
            foreach (string what in new[] { "landing", "collision", "another car" })
            {
                Frame(Vector3.Zero, change);
                Assert.NotEqual(Vector3.Zero, Frame(Vector3.Zero, change));
                car.InAir = what != "landing";
                car.HasCollided = what == "collision";
                car.Handle += what == "another car" ? 1 : 0;
                Assert.Equal(Vector3.Zero, Frame(Vector3.Zero, change));
                car.InAir = true;
                car.HasCollided = false;
                if (what != "another car")
                {
                    // The first frame back in the air is a takeoff again.
                    Assert.Equal(Vector3.Zero, Frame(Vector3.Zero, change));
                }
                Assert.NotEqual(Vector3.Zero, Frame(Vector3.Zero, change));
            }
        }

        [Fact]
        public void OffKeepsAllRotation()
        {
            air.On = false;
            Frame(Vector3.Zero, Vector3.Zero);
            Assert.Equal(Vector3.Zero, Frame(Vector3.Zero, new Vector3(1f, 1f, 1f)));
        }
    }
}
