using Xunit;

namespace DriftPhysics.Tests
{
    public class NightLookTests
    {
        const float Dt = 1f / 60f;

        [Theory]
        [InlineData(0, (int)CoronaChoice.Normal, null)]
        [InlineData(0, (int)CoronaChoice.Off, "dpv_coronas_off")]
        [InlineData(0, (int)CoronaChoice.AllOff, "dpv_coronas_alloff")]
        [InlineData(1, (int)CoronaChoice.Normal, "dpv_dark_normal")]
        [InlineData(2, (int)CoronaChoice.Off, "dpv_contrast_off")]
        [InlineData(3, (int)CoronaChoice.AllOff, "dpv_overexposed_alloff")]
        public void NamesMatchTheDlcpack(int look, int coronas, string expected)
        {
            Assert.Equal(expected, NightLook.Name((NightLookChoice)look, (CoronaChoice)coronas));
        }

        [Fact]
        public void DarkByNightLightByDayEasedBetween()
        {
            var night = new NightLook();
            Assert.Equal(0f, night.Darkness(12f));
            Assert.Equal(1f, night.Darkness(0f));
            Assert.Equal(1f, night.Darkness(night.DuskEnd));
            Assert.Equal(0f, night.Darkness(night.DawnEnd));
            Assert.InRange(night.Darkness((night.DuskStart + night.DuskEnd) / 2f), 0.49f, 0.51f);
            float last = -1f;
            for (float hour = night.DuskStart; hour <= night.DuskEnd; hour += 0.1f)
            {
                float d = night.Darkness(hour);
                Assert.True(d >= last, $"{d} at {hour} h after {last}");
                last = d;
            }
            last = 2f;
            for (float hour = night.DawnStart; hour <= night.DawnEnd; hour += 0.1f)
            {
                float d = night.Darkness(hour);
                Assert.True(d <= last, $"{d} at {hour} h after {last}");
                last = d;
            }
        }

        [Fact]
        public void DuskCanCrossMidnight()
        {
            var night = new NightLook { DuskStart = 23f, DuskEnd = 1f };
            Assert.Equal(0f, night.Darkness(22f));
            Assert.InRange(night.Darkness(0f), 0.49f, 0.51f);
            Assert.Equal(1f, night.Darkness(3f));
        }

        [Fact]
        public void ByDayALookHoldsItsFloorSoCoronasStayOff()
        {
            var night = new NightLook { Look = NightLookChoice.Dark, Coronas = CoronaChoice.Off };
            for (int n = 0; n < 60; n++)
            {
                night.Update(true, 12f, Dt);
            }
            Assert.Equal(NightLook.MinStrength, night.Strength, 4);
        }

        [Fact]
        public void FadesInAndOutWithTheDashCamInHalfASecond()
        {
            var night = new NightLook { Look = NightLookChoice.Contrast };
            for (int n = 0; n < 15; n++)
            {
                night.Update(true, 0f, Dt);
            }
            Assert.InRange(night.Strength, 0.45f, 0.55f);
            for (int n = 0; n < 15; n++)
            {
                night.Update(true, 0f, Dt);
            }
            Assert.Equal(1f, night.Strength, 4);
            for (int n = 0; n < 30; n++)
            {
                night.Update(false, 0f, Dt);
            }
            Assert.Equal(0f, night.Strength);
        }

        [Fact]
        public void CoronasAloneAtFullStrengthByDay()
        {
            var night = new NightLook { Coronas = CoronaChoice.Off };
            for (int n = 0; n < 60; n++)
            {
                night.Update(true, 12f, Dt);
            }
            Assert.Equal("dpv_coronas_off", night.Modifier);
            Assert.Equal(1f, night.Strength, 4);
        }

        [Fact]
        public void NothingAppliesWithLookOffAndCoronasNormal()
        {
            var night = new NightLook();
            night.Update(true, 0f, 1f);
            Assert.Null(night.Modifier);
            Assert.Equal(0f, night.Strength);
        }
    }
}
