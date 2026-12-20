using System;
using Xunit;

namespace DriftPhysics.Tests
{
    public class GearboxLayoutTests
    {
        const int At = 0x9A0, Top = 6;
        const float Clutch = 0.73f;
        static readonly float[] Ratios = { -3.3f, 3.33f, 1.96f, 1.38f, 1f, 0.84f, 0.71f };

        /// <summary>A car's memory with a gearbox at at, in 2nd.</summary>
        static byte[] Car(int at, float[] ratios, float clutch = Clutch)
        {
            var car = new byte[GearboxLayout.SearchLength];
            BitConverter.GetBytes((short)2).CopyTo(car, at);
            car[at + GearboxLayout.TopGearAt] = Top;
            for (int gear = 0; gear < ratios.Length; gear++)
            {
                BitConverter.GetBytes(ratios[gear]).CopyTo(car, at + GearboxLayout.RatiosAt + 4 * gear);
            }
            BitConverter.GetBytes(clutch).CopyTo(car, at + GearboxLayout.ClutchAt);
            return car;
        }

        [Fact]
        public void FindsTheGearbox()
        {
            Assert.Equal(At, GearboxLayout.Find(Car(At, Ratios), 2, Top, Clutch));
        }

        [Fact]
        public void OtherValuesFindNothing()
        {
            byte[] car = Car(At, Ratios);
            Assert.Equal(-1, GearboxLayout.Find(car, 3, Top, Clutch));
            Assert.Equal(-1, GearboxLayout.Find(car, 2, Top - 1, Clutch));
            Assert.Equal(-1, GearboxLayout.Find(car, 2, Top, 1f));
        }

        [Fact]
        public void ProblemNamesWhatDoesntMatch()
        {
            byte[] car = Car(At, Ratios);
            Assert.Null(GearboxLayout.Problem(car, At, 2, Top, Clutch));
            Assert.StartsWith("next gear", GearboxLayout.Problem(car, At, 3, Top, Clutch));
            Assert.StartsWith("top gear", GearboxLayout.Problem(car, At, 2, Top - 1, Clutch));
            Assert.StartsWith("clutch", GearboxLayout.Problem(car, At, 2, Top, 1f));
            Assert.NotNull(GearboxLayout.Problem(car, car.Length - 4, 2, Top, Clutch));
        }

        [Fact]
        public void RatiosThatDontFallFindNothing()
        {
            float[] ratios = (float[])Ratios.Clone();
            ratios[4] = ratios[3];
            Assert.Equal(-1, GearboxLayout.Find(Car(At, ratios), 2, Top, Clutch));
        }

        [Fact]
        public void TwoMatchesFindNothing()
        {
            byte[] car = Car(At, Ratios);
            Array.Copy(car, At, car, 0x200, 0x60);
            Assert.Equal(-1, GearboxLayout.Find(car, 2, Top, Clutch));
        }

        [Fact]
        public void TopSpeedIsTheDriveSpeedOverTheRatio()
        {
            byte[] gearbox = new byte[GearboxLayout.Length];
            Array.Copy(Car(At, Ratios), At, gearbox, 0, gearbox.Length);
            BitConverter.GetBytes(50f).CopyTo(gearbox, GearboxLayout.DriveSpeedAt);
            Assert.Equal(50f / Ratios[1], GearboxLayout.TopSpeed(gearbox, 1));
            Assert.Equal(50f, GearboxLayout.TopSpeed(gearbox, 4));
            Assert.Equal(0f, GearboxLayout.TopSpeed(gearbox, 0));
        }

        [Fact]
        public void ReadsEachGearsRatio()
        {
            byte[] gearbox = new byte[0x60];
            Array.Copy(Car(At, Ratios), At, gearbox, 0, gearbox.Length);
            for (int gear = 0; gear <= Top; gear++)
            {
                Assert.Equal(Ratios[gear], GearboxLayout.Ratio(gearbox, gear));
            }
        }
    }
}
