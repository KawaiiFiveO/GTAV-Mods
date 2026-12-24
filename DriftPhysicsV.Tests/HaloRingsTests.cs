using System;
using System.Linq;
using DriftPhysics;
using GTA.Math;
using Xunit;

namespace DriftPhysics.Tests
{
    public class HaloRingsTests
    {
        const float Dt = 1f / 60f;
        static readonly Vector3 Min = new Vector3(-0.9f, -2.2f, -0.6f), Max = new Vector3(0.9f, 2.2f, 0.7f);

        static HaloRings Run(float seconds, bool light = false)
        {
            var halo = new HaloRings(new Random(1));
            for (float t = 0f; t < seconds; t += Dt)
            {
                halo.Update(Dt, true, light);
            }
            return halo;
        }

        [Fact]
        public void TheFirstRingStartsAtOnceAndOthersFollow()
        {
            Assert.Single(Run(Dt / 2f).Rings);
            HaloRings halo = Run(5f);
            int most = (int)Math.Ceiling(HaloRings.Life / HaloRings.Gap);
            // One more in the frame when the oldest ends.
            Assert.InRange(halo.Rings.Count, most, most + 1);
            for (int i = 1; i < halo.Rings.Count; i++)
            {
                Assert.True(halo.Rings[i].Age < halo.Rings[i - 1].Age);
                Assert.NotEqual(halo.Rings[i - 1].Variant, halo.Rings[i].Variant);
            }
        }

        [Fact]
        public void LightHasFewerRings()
        {
            Assert.True(Run(5f, true).Rings.Count < Run(5f).Rings.Count);
        }

        [Fact]
        public void RingsEndOnceOff()
        {
            HaloRings halo = Run(3f);
            for (float t = 0f; t < HaloRings.Life + Dt; t += Dt)
            {
                halo.Update(Dt, false, false);
            }
            Assert.Empty(halo.Rings);
        }

        [Fact]
        public void RingsRiseWidenAndFadeOutsideTheCar()
        {
            const float Corner = 0.3f;
            var ring = new HaloRing { Phase = 1f };
            float lastUp = float.MinValue, lastWide = 0f;
            for (int step = 0; step <= 10; step++)
            {
                ring.Age = HaloRings.Life * step / 10f;
                var low = Enumerable.Range(0, 40).Select(i => HaloRings.Point(ring, i / 40f, false, Min, Max)).ToList();
                var high = Enumerable.Range(0, 40).Select(i => HaloRings.Point(ring, i / 40f, true, Min, Max)).ToList();
                // A car's corners are rounder than its box's.
                Assert.All(low, p => Assert.True(Math.Abs(p.X) > Max.X - Corner || Math.Abs(p.Y) > Max.Y - Corner, $"{p} at {ring.Age} s"));
                Assert.All(low.Zip(high, (a, b) => b.Z - a.Z), tall => Assert.True(tall > 0f));
                float up = low.Average(p => p.Z), wide = low.Max(p => p.X);
                Assert.True(up > lastUp && wide > lastWide, $"at {ring.Age} s");
                lastUp = up;
                lastWide = wide;
                Assert.InRange(HaloRings.Fade(ring), 0f, 1f);
            }
            Assert.Equal(0f, HaloRings.Fade(ring), 3);
            Assert.Equal(0f, HaloRings.Fade(new HaloRing()));
        }

        [Fact]
        public void RingsCloseOnThemselves()
        {
            var ring = new HaloRing { Age = 0.4f, Phase = 2f };
            Assert.True((HaloRings.Point(ring, 0f, true, Min, Max) - HaloRings.Point(ring, 1f, true, Min, Max)).Length() < 1e-3f);
        }

        [Fact]
        public void SidesSeenEdgeOnAreFaint()
        {
            Assert.Equal(1f, HaloRings.EdgeOn(1f));
            Assert.Equal(HaloRings.EdgeOn(0.3f), HaloRings.EdgeOn(-0.3f));
            Assert.InRange(HaloRings.EdgeOn(0f), 0f, 0.99f);
            for (float c = 0f; c < 1f; c += 0.05f)
            {
                Assert.True(HaloRings.EdgeOn(c + 0.05f) >= HaloRings.EdgeOn(c), $"at {c}");
            }
        }

        [Fact]
        public void TheOldestRingsAreLeftOutFirst()
        {
            Assert.Equal(0, HaloRings.LeaveOut(new[] { 40, 40, 40 }, 120));
            Assert.Equal(1, HaloRings.LeaveOut(new[] { 40, 40, 40 }, 119));
            Assert.Equal(3, HaloRings.LeaveOut(new[] { 40, 40, 40 }, 10));
            Assert.Equal(0, HaloRings.LeaveOut(Array.Empty<int>(), 0));
        }

        [Fact]
        public void OnlyTheHaloStyleHasRings()
        {
            var aura = new CarAura(new Random(1));
            foreach (AuraStyle style in Enum.GetValues(typeof(AuraStyle)))
            {
                aura.Style = style;
                for (float t = 0f; t < 1f; t += Dt)
                {
                    aura.Update(Dt, 1f, Min, Max);
                }
                Assert.Equal(style == AuraStyle.Halo, aura.Halo.Rings.Count > 0);
                Assert.Equal(style == AuraStyle.Halo ? CarAura.LightSheets : CarAura.Sheets + CarAura.RoofSheets, aura.Wisps.Count(w => w.Part == AuraPart.Sheet));
            }
        }
    }
}
