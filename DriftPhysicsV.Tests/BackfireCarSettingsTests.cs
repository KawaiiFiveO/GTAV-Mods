using System.IO;
using DriftPhysics;
using Xunit;

namespace DriftPhysics.Tests
{
    public class BackfireCarSettingsTests
    {
        static PerHandling<BackfireCarSettings> Load(TempDir dir, string text)
        {
            string path = dir.File("DriftPhysicsV.ini");
            File.WriteAllText(path, text);
            var cars = new PerHandling<BackfireCarSettings>("Backfire", BackfireCarSettings.Read);
            cars.Load(IniFile.Load(path));
            return cars;
        }

        [Fact]
        public void ACarsOffsetGoesOverTheOneForAll()
        {
            Culture.Run("pt-BR", () =>
            {
                using (var dir = new TempDir())
                {
                    PerHandling<BackfireCarSettings> cars = Load(dir, "[Backfire]\nFlameOffset = 0.02\n[Handling.FF50]\nBackfire.FlameOffset = -0.05\n[Handling.FAR]\nBackfire.FlameOffset = 9\n");
                    Assert.Equal(-0.05f, cars.For("FF50").FlameOffset);
                    Assert.Equal(0.02f, cars.For("NSX").FlameOffset);
                    Assert.Equal(BackfireCarSettings.MaxOffset, cars.For("FAR").FlameOffset);
                }
            });
        }

        [Fact]
        public void ChangingOneCarLeavesTheOthers()
        {
            using (var dir = new TempDir())
            {
                PerHandling<BackfireCarSettings> cars = Load(dir, "[Backfire]\nFlameOffset = 0.0\n");
                cars.For("FF50").FlameOffset = -0.05f;
                cars.For("FF50").MergeFlames = true;
                Assert.Equal(-0.05f, cars.For("FF50").FlameOffset);
                Assert.Equal(0f, cars.For("NSX").FlameOffset);
                Assert.True(cars.For("FF50").MergeFlames);
                Assert.False(cars.For("NSX").MergeFlames);
            }
        }

        [Fact]
        public void MergeFlamesIsReadForEachCar()
        {
            using (var dir = new TempDir())
            {
                PerHandling<BackfireCarSettings> cars = Load(dir, "[Backfire]\nMergeFlames = false\n[Handling.a80]\nBackfire.MergeFlames = true\n");
                Assert.True(cars.For("a80").MergeFlames);
                Assert.False(cars.For("NSX").MergeFlames);
            }
        }
    }
}
