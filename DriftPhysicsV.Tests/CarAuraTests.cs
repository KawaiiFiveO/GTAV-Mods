using System;
using System.Collections.Generic;
using System.Linq;
using DriftPhysics;
using GTA.Math;
using Xunit;

namespace DriftPhysics.Tests
{
    public class CarAuraTests
    {
        const float Dt = 1f / 60f;
        static readonly Vector3 Min = new Vector3(-0.9f, -2.2f, -0.6f), Max = new Vector3(0.9f, 2.2f, 0.7f);

        static CarAura Run(float level, float seconds, CarAura aura = null)
        {
            aura = aura ?? new CarAura(new Random(1));
            for (float t = 0f; t < seconds; t += Dt)
            {
                aura.Update(Dt, level, Min, Max);
            }
            return aura;
        }

        static int Live(CarAura aura, AuraPart part) => aura.Wisps.Count(w => w.Part == part && w.Life - w.Age > CarAura.FadeOut);

        [Fact]
        public void SheetsStayPutAndOverlap()
        {
            CarAura aura = Run(1f, 0.1f);
            var before = aura.Wisps.Where(w => w.Part == AuraPart.Sheet).Select(w => w.Base).ToList();
            Run(1f, 5f, aura);
            var sheets = aura.Wisps.Where(w => w.Part == AuraPart.Sheet).ToList();
            Assert.Equal(CarAura.Sheets + CarAura.RoofSheets, sheets.Count);
            Assert.Equal(before, sheets.Select(w => w.Base).ToList());
            // Around the ring, each sheet is wider than the room it has, so neighbors overlap.
            float around = 2f * (Max.X - Min.X + Max.Y - Min.Y);
            Assert.True(sheets[0].Width > around / CarAura.Sheets);
        }

        [Fact]
        public void LightHasFewerWiderSheetsAndHalfTheParticles()
        {
            CarAura light = Run(1f, 3f, new CarAura(new Random(1)) { Light = true });
            var sheets = light.Wisps.Where(w => w.Part == AuraPart.Sheet).ToList();
            Assert.Equal(CarAura.LightSheets, sheets.Count);
            Assert.All(sheets, w => Assert.NotEqual(Vector3.Zero, w.Out));
            float around = 2f * (Max.X - Min.X + Max.Y - Min.Y);
            Assert.True(sheets[0].Width > around / CarAura.LightSheets);
            Assert.Equal(CarAura.MaxHaze / 2, light.Wisps.Count(w => w.Part == AuraPart.Haze && w.Life - w.Age > CarAura.HazeFade));
            Assert.Equal(CarAura.MaxSpecks / 2, Live(light, AuraPart.Speck));
        }

        [Fact]
        public void SwitchingToLightPlacesTheSheetsAgain()
        {
            CarAura aura = Run(1f, 0.5f);
            aura.Light = true;
            Run(1f, 0.1f, aura);
            Assert.Equal(CarAura.LightSheets, aura.Wisps.Count(w => w.Part == AuraPart.Sheet));
            aura.Light = false;
            Run(1f, 0.1f, aura);
            Assert.Equal(CarAura.Sheets + CarAura.RoofSheets, aura.Wisps.Count(w => w.Part == AuraPart.Sheet));
        }

        [Fact]
        public void LevelSetsHowManySpecks()
        {
            Assert.Equal(CarAura.MaxSpecks, Live(Run(1f, 3f), AuraPart.Speck));
            Assert.Equal((int)Math.Round(CarAura.MaxSpecks * 0.5f), Live(Run(0.5f, 3f), AuraPart.Speck));
        }

        [Fact]
        public void LevelZeroEndsHazeAndSpecks()
        {
            CarAura aura = Run(1f, 2f);
            Run(0f, 6f, aura);
            Assert.False(aura.Busy);
        }

        [Fact]
        public void RingSheetsStayOutsideTheBoxFacingOut()
        {
            foreach (AuraWisp w in Run(1f, 0.1f).Wisps.Where(w => w.Part == AuraPart.Sheet && w.Out != Vector3.Zero))
            {
                float outX = Math.Max(Min.X - w.Base.X, w.Base.X - Max.X), outY = Math.Max(Min.Y - w.Base.Y, w.Base.Y - Max.Y);
                float outside = Math.Max(outX, outY);
                Assert.True(outside >= CarAura.RingMin * 0.7f - 1e-4f && outside <= CarAura.RingMax + 1e-4f, $"{w.Base} is {outside} m outside");
                // The way out points away from the box's middle.
                Assert.True(w.Out.X * w.Base.X + w.Out.Y * w.Base.Y > 0f, $"{w.Out} at {w.Base}");
            }
        }

        [Fact]
        public void CellLoopsWithinItsVariant()
        {
            var aura = new CarAura(new Random(1));
            for (float t = 0f; t < 3f; t += Dt)
            {
                aura.Update(Dt, 1f, Min, Max);
                foreach (AuraWisp w in aura.Wisps.Where(w => w.Part == AuraPart.Sheet))
                {
                    int cell = CarAura.Cell(w);
                    Assert.True(cell >= w.Variant * CarAura.Frames && cell < (w.Variant + 1) * CarAura.Frames, $"cell {cell} at {t} s");
                    Assert.Equal(1f, CarAura.Fade(w));
                }
                foreach (AuraWisp w in aura.Wisps.Where(w => w.Part != AuraPart.Sheet))
                {
                    float fade = CarAura.Fade(w);
                    Assert.True(fade >= 0f && fade <= 1f, $"fade {fade} at {t} s");
                }
            }
        }

        [Fact]
        public void SheetsCurveOutToTheCarsHeightThenRiseStraight()
        {
            const float car = 1.3f;
            Assert.Equal(0f, CarAura.OutAt(0f, car));
            Assert.Equal(CarAura.Bulge, CarAura.OutAt(car, car), 4);
            Assert.Equal(CarAura.Bulge, CarAura.OutAt(2f * car, car), 4);
            // Out fastest low down.
            Assert.True(CarAura.OutAt(car / 2f, car) > CarAura.Bulge / 2f);
        }

        [Fact]
        public void SwayIsNoneAtTheBaseAndBoundedAtTheTop()
        {
            AuraWisp sheet = Run(1f, 0.1f).Wisps.First(w => w.Part == AuraPart.Sheet);
            float least = 0f, most = 0f;
            for (float t = 0f; t < 1f / sheet.SwayHz; t += Dt)
            {
                sheet.Age = t;
                Assert.Equal(0f, CarAura.SwayAt(sheet, 0f));
                float top = CarAura.SwayAt(sheet, 1f);
                Assert.True(Math.Abs(top) <= sheet.SwaySize + 1e-5f, $"{top} m at {t} s");
                least = Math.Min(least, top);
                most = Math.Max(most, top);
            }
            // It swings both ways over a period.
            Assert.True(least < -sheet.SwaySize * 0.9f && most > sheet.SwaySize * 0.9f);
        }

        [Fact]
        public void LeanGrowsWithSpeedToItsLimit()
        {
            Assert.Equal(0f, CarAura.Lean(0f));
            Assert.Equal(0f, CarAura.Lean(-10f));
            Assert.True(CarAura.Lean(20f) > CarAura.Lean(10f));
            Assert.Equal(CarAura.MaxLean, CarAura.Lean(200f));
        }

        [Fact]
        public void ParticlesChoosesWhatShows()
        {
            foreach (AuraParticles choice in new[] { AuraParticles.Specks, AuraParticles.Feathers, AuraParticles.Off })
            {
                var aura = new CarAura(new Random(1)) { Particles = choice };
                Run(1f, 3f, aura);
                Assert.Equal(choice == AuraParticles.Specks ? CarAura.MaxSpecks : 0, Live(aura, AuraPart.Speck));
                Assert.Equal(choice == AuraParticles.Feathers ? CarAura.MaxFeathers : 0,
                    aura.Wisps.Count(w => w.Part == AuraPart.Feather && w.Life - w.Age > CarAura.FeatherFade));
            }
        }

        [Fact]
        public void FeathersStartOutsideTheCar()
        {
            var aura = new CarAura(new Random(1)) { Particles = AuraParticles.Feathers };
            for (int i = 0; i < 50; i++)
            {
                aura.Wisps.Clear();
                aura.Update(Dt, 1f, Min, Max);
                foreach (AuraWisp w in aura.Wisps.Where(w => w.Part == AuraPart.Feather))
                {
                    Vector3 at = CarAura.FeatherAt(w);
                    bool inside = at.X > Min.X && at.X < Max.X && at.Y > Min.Y && at.Y < Max.Y;
                    Assert.False(inside, $"{at}");
                }
            }
        }

        [Fact]
        public void FeathersAreLeftBehind()
        {
            var aura = new CarAura(new Random(1)) { Particles = AuraParticles.Feathers };
            Run(1f, 1f, aura);
            var feathers = aura.Wisps.Where(w => w.Part == AuraPart.Feather).ToList();
            var before = feathers.Select(CarAura.FeatherAt).ToList();
            var gone = new FxCar
            {
                Position = new Vector3(50f, 0f, 0f), Right = new Vector3(1f, 0f, 0f), Forward = new Vector3(0f, 1f, 0f), Up = new Vector3(0f, 0f, 1f),
                Min = Min, Max = Max,
            };
            aura.Update(0.1f, 1f, gone);
            for (int i = 0; i < feathers.Count; i++)
            {
                float moved = (CarAura.FeatherAt(feathers[i]) - before[i]).Length();
                Assert.True(moved < 1f, $"feather moved {moved} m with the car");
            }
        }

        [Fact]
        public void CloudIsSlowerAndSteadierThanAurora()
        {
            var aura = new CarAura(new Random(1)) { Style = AuraStyle.Aurora };
            Run(1f, 0.1f, aura);
            AuraWisp aurora = aura.Wisps.First(w => w.Part == AuraPart.Sheet);
            aura.Style = AuraStyle.Cloud;
            Run(1f, 0.1f, aura);
            AuraWisp cloud = aura.Wisps.First(w => w.Part == AuraPart.Sheet);
            // The sheets were placed again for the new style.
            Assert.NotSame(aurora, cloud);
            Assert.True(cloud.FrameRate < aurora.FrameRate);
            Assert.True(cloud.SwaySize < aurora.SwaySize && cloud.SwayHz < aurora.SwayHz);
        }

        [Fact]
        public void SpecksRise()
        {
            AuraWisp speck = Run(1f, 0.5f).Wisps.First(w => w.Part == AuraPart.Speck);
            float before = CarAura.SpeckAt(speck).Z;
            speck.Age += 0.2f;
            Assert.True(CarAura.SpeckAt(speck).Z > before);
        }

        static readonly Vector3 North = new Vector3(0f, 1f, 0f), East = new Vector3(1f, 0f, 0f), Up = new Vector3(0f, 0f, 1f);

        /// <summary>Camera at the origin looking north, 90 deg across and about 53 up.</summary>
        static bool Seen(Vector3 center, float radius) => CarAura.InView(center, radius, Vector3.Zero, North, East, Up, 1f, 0.5f);

        [Fact]
        public void InViewKeepsWhatTheCameraSees()
        {
            Assert.True(Seen(new Vector3(0f, 10f, 0f), 0.1f));
            Assert.True(Seen(new Vector3(9.9f, 10f, 0f), 0.1f));
            Assert.False(Seen(new Vector3(0f, -5f, 0f), 1f));
            Assert.False(Seen(new Vector3(12f, 10f, 0f), 0.5f));
            Assert.False(Seen(new Vector3(0f, 10f, 6f), 0.5f));
        }

        [Fact]
        public void InViewKeepsSpheresReachingIntoTheView()
        {
            // Out to the side and behind, by less than their radius.
            Assert.True(Seen(new Vector3(11f, 10f, 0f), 1f));
            Assert.True(Seen(new Vector3(0f, -0.5f, 0f), 1f));
        }

        static List<AuraWisp> Pieces(params float[] distances) => distances.Select(d => new AuraWisp { Distance = d }).ToList();

        [Fact]
        public void FitKeepsEverythingThatFits()
        {
            var pieces = Pieces(5f, 10f, 15f);
            Assert.True(CarAura.Fit(pieces, p => 6, p => 6, 36, true));
            Assert.Equal(3, pieces.Count);
        }

        [Fact]
        public void FitLeavesOutTheCorePassFirst()
        {
            var pieces = Pieces(5f, 10f, 15f);
            Assert.False(CarAura.Fit(pieces, p => 6, p => 6, 30, true));
            Assert.Equal(3, pieces.Count);
        }

        [Fact]
        public void FitThenLeavesOutTheFarthest()
        {
            var pieces = Pieces(5f, 15f, 10f, 20f);
            Assert.False(CarAura.Fit(pieces, p => 6, p => 6, 13, true));
            Assert.Equal(new[] { 5f, 10f }, pieces.Select(p => p.Distance).ToArray());
            pieces = Pieces(5f, 10f);
            CarAura.Fit(pieces, p => 6, p => 6, 0, false);
            Assert.Empty(pieces);
        }
    }
}
