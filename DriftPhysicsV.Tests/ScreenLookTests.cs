using System;
using System.IO;
using GTA.Math;
using Xunit;

namespace DriftPhysics.Tests
{
    public class ScreenLookTests
    {
        const float Dt = 1f / 60f;

        /// <summary>Runs until every fade is done.</summary>
        static void Settle(ScreenLook look, LookView view, float darkness, float rainy)
        {
            for (float t = 0f; t < ScreenLook.FadeTime + 2 * Dt; t += Dt)
            {
                look.Update(view, darkness, rainy, Dt);
            }
        }

        static float Total(ScreenLook look) => look.ClearDay + look.RainyDay + look.Night;

        [Theory]
        [InlineData(0f, 0f, 1f, 0f, 0f)]
        [InlineData(0f, 1f, 0f, 1f, 0f)]
        [InlineData(1f, 0f, 0f, 0f, 1f)]
        [InlineData(1f, 1f, 0f, 0f, 1f)]
        [InlineData(0.5f, 0.5f, 0.25f, 0.25f, 0.5f)]
        public void AutoFollowsTheHourAndWeather(float darkness, float rainy, float clear, float rain, float night)
        {
            var look = new ScreenLook { Look = LookChoice.PalmCityAuto };
            Settle(look, LookView.Normal, darkness, rainy);
            Assert.Equal(clear, look.ClearDay, 3);
            Assert.Equal(rain, look.RainyDay, 3);
            Assert.Equal(night, look.Night, 3);
            Assert.Equal(rainy, look.NightClouds);
        }

        [Fact]
        public void AChosenLookStaysAtAnyHourAndWeather()
        {
            foreach (LookChoice choice in new[] { LookChoice.PalmCityClearDay, LookChoice.PalmCityRainyDay, LookChoice.PalmCityNight })
            {
                foreach (float darkness in new[] { 0f, 0.5f, 1f })
                {
                    var look = new ScreenLook { Look = choice, Strength = 0.5f };
                    Settle(look, LookView.Normal, darkness, darkness);
                    float shown = choice == LookChoice.PalmCityClearDay ? look.ClearDay : choice == LookChoice.PalmCityRainyDay ? look.RainyDay : look.Night;
                    Assert.True(shown == 0.5f && Total(look) == 0.5f, $"{choice} at darkness {darkness}: {shown} of {Total(look)}");
                }
            }
        }

        [Fact]
        public void CarCameraTakesTheSameLookOrItsOwn()
        {
            var look = new ScreenLook { Look = LookChoice.PalmCityNight };
            Assert.Equal(LookChoice.PalmCityNight, look.For(LookView.CarCamera));
            foreach (LookChoice own in Enum.GetValues(typeof(LookChoice)))
            {
                look.CarCameraLook = (CarCameraLook)Enum.Parse(typeof(CarCameraLook), own.ToString());
                Assert.Equal(own, look.For(LookView.CarCamera));
                Assert.Equal(LookChoice.PalmCityNight, look.For(LookView.Normal));
            }
        }

        [Fact]
        public void DashCamHasNoLookUnlessItsOn()
        {
            var look = new ScreenLook { Look = LookChoice.PalmCityAuto, CarCameraLook = CarCameraLook.PalmCityRainyDay };
            Assert.Equal(LookChoice.Off, look.For(LookView.DashCam));
            look.DashCam = true;
            Assert.Equal(LookChoice.PalmCityRainyDay, look.For(LookView.DashCam));
        }

        [Fact]
        public void LooksCrossFadeWithoutAStepOrADip()
        {
            var look = new ScreenLook { Look = LookChoice.PalmCityClearDay, CarCameraLook = CarCameraLook.PalmCityNight };
            Settle(look, LookView.Normal, 0f, 0f);
            float last = look.Night;
            for (float t = 0f; t < ScreenLook.FadeTime; t += Dt)
            {
                look.Update(LookView.CarCamera, 0f, 0f, Dt);
                Assert.InRange(look.Night - last, 0f, Dt / ScreenLook.FadeTime + 1e-4f);
                Assert.InRange(Total(look), 0.999f, 1.001f);
                last = look.Night;
            }
            Settle(look, LookView.CarCamera, 0f, 0f);
            Assert.Equal(1f, look.Night);
            Assert.Equal(0f, look.ClearDay);
        }

        [Fact]
        public void ResetEndsTheLooksButNotTheRain()
        {
            var look = new ScreenLook { Look = LookChoice.PalmCityAuto };
            Settle(look, LookView.Normal, 0.5f, 0.5f);
            look.UpdateRain(true, 1f, Vector3.Zero, Vector3.Zero, ScreenLook.RainFadeTime);
            look.Reset();
            Assert.Equal(0f, Total(look));
            Assert.Equal(1f, look.ScreenRain);
        }

        [Theory]
        [InlineData((int)ScreenRainViews.Off, false, false)]
        [InlineData((int)ScreenRainViews.Normal, true, false)]
        [InlineData((int)ScreenRainViews.CarCamera, false, true)]
        [InlineData((int)ScreenRainViews.Both, true, true)]
        public void RainInItsViewsButNotTheDashCam(int views, bool normal, bool carCamera)
        {
            var look = new ScreenLook { Rain = (ScreenRainViews)views };
            Assert.Equal(normal, look.RainIn(LookView.Normal));
            Assert.Equal(carCamera, look.RainIn(LookView.CarCamera));
            Assert.False(look.RainIn(LookView.DashCam));
        }

        [Fact]
        public void RainFadesUnderShelterAndIsGoneAtOnceInAViewWithoutIt()
        {
            var look = new ScreenLook { RainAmount = 1f };
            for (float t = 0f; t < ScreenLook.RainFadeTime + 2 * Dt; t += Dt)
            {
                look.UpdateRain(true, 1f, Vector3.Zero, Vector3.Zero, Dt);
            }
            Assert.Equal(1f, look.ScreenRain);
            look.UpdateRain(true, 0f, Vector3.Zero, Vector3.Zero, Dt);
            Assert.InRange(look.ScreenRain, 0.9f, 0.999f);
            Assert.True(look.Shows);
            look.UpdateRain(false, 1f, Vector3.Zero, Vector3.Zero, Dt);
            Assert.Equal(0f, look.ScreenRain);
            Assert.False(look.Shows);
        }

        [Fact]
        public void RainIsHeldToItsMost()
        {
            var look = new ScreenLook { RainAmount = ScreenLook.MostRain };
            look.UpdateRain(true, 5f, Vector3.Zero, Vector3.Zero, 10f);
            Assert.Equal(ScreenLook.MostRain, look.ScreenRain);
        }

        static readonly Vector3 North = new Vector3(0f, 0f, 0f);

        [Theory]
        [InlineData(0f, 0f, 36f, 0f)]
        [InlineData(0f, 90f, 0f, 36f)]
        [InlineData(0f, -90f, 0f, -36f)]
        [InlineData(0f, 180f, 0f, 0f)]
        [InlineData(0f, 60f, 18f, 31.177f)]
        [InlineData(-60f, 0f, 18f, 0f)]
        public void RainTakesTheCarsMotionByTheView(float pitch, float heading, float ahead, float right)
        {
            // 10 m/s north; heading 0 looks north, and turns left.
            var look = new ScreenLook();
            look.UpdateRain(true, 1f, new Vector3(0f, 10f, 0f), new Vector3(pitch, 0f, heading), Dt);
            Assert.Equal(ahead, look.RainSpeed, 2);
            Assert.Equal(right, look.RainSide, 2);
            Assert.Equal(0f, look.RainCorner);
        }

        [Fact]
        public void RainFollowsACrashSmoothly()
        {
            var look = new ScreenLook();
            look.UpdateRain(true, 1f, new Vector3(0f, 15f, 0f), North, Dt);
            look.UpdateRain(true, 1f, Vector3.Zero, North, Dt);
            Assert.InRange(look.RainSpeed, 30f, 53f);
            for (float t = 0f; t < 2f; t += Dt)
            {
                look.UpdateRain(true, 1f, Vector3.Zero, North, Dt);
            }
            Assert.InRange(look.RainSpeed, 0f, 0.5f);
        }

        [Theory]
        [InlineData(1f)]
        [InlineData(-1f)]
        public void ACornerPushesByItsForce(float side)
        {
            // A 1 g turn at 30 m/s, right for 1, with the camera behind the car.
            var look = new ScreenLook();
            float turn = side * 9.81f / 30f, angle = 0f;
            for (float t = 0f; t < 1f; t += Dt)
            {
                var velocity = new Vector3(30f * (float)Math.Sin(angle), 30f * (float)Math.Cos(angle), 0f);
                look.UpdateRain(true, 1f, velocity, new Vector3(0f, 0f, -angle * 180f / (float)Math.PI), Dt);
                angle += turn * Dt;
            }
            Assert.InRange(look.RainCorner * side, 0.9f, 1.05f);
            Assert.InRange(look.RainSide, -1f, 1f);
        }

        [Fact]
        public void BrakingIsNoCornerInAnyView()
        {
            var look = new ScreenLook();
            var across = new Vector3(0f, 0f, 60f);
            for (float speed = 30f; speed > 5f; speed -= 20f * Dt)
            {
                look.UpdateRain(true, 1f, new Vector3(0f, speed, 0f), across, Dt);
                Assert.InRange(look.RainCorner, -0.01f, 0.01f);
            }
        }

        [Fact]
        public void ATeleportStartsTheMotionOver()
        {
            var look = new ScreenLook();
            look.UpdateRain(true, 1f, new Vector3(0f, 50f, 0f), North, Dt);
            look.UpdateRain(true, 1f, new Vector3(20f, 0f, 0f), North, Dt);
            Assert.Equal(72f, look.RainSide, 2);
            Assert.Equal(0f, look.RainSpeed, 2);
            Assert.Equal(0f, look.RainCorner);
        }

        [Fact]
        public void WeathersMixByTheirShare()
        {
            int clear = Hash("EXTRASUNNY"), rain = Hash("RAIN"), clearing = Hash("CLEARING");
            Assert.Equal(0f, ScreenLook.Rainy(clear, Hash("CLOUDS"), 0.5f));
            Assert.Equal(1f, ScreenLook.Rainy(rain, Hash("THUNDER"), 0.5f));
            Assert.Equal(0.25f, ScreenLook.Rainy(clear, rain, 0.25f), 3);
            Assert.Equal(0.75f, ScreenLook.Rainy(rain, clearing, 0.5f), 3);
            Assert.Equal(0f, ScreenLook.Rainy(0, 12345, 0.5f));
            // The game's own hash, to check that names are hashed as it does.
            Assert.Equal(unchecked((int)0x54A69840), rain);
        }

        [Fact]
        public void ReadsTheIniAndHoldsRanges()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File("DriftPhysicsV.ini");
                File.WriteAllText(path, "[Look]\nLook = palmcityauto\nCarCameraLook = PalmCityClearDay\nDashCamLook = true\nStrength = 3\nFadedBlacks = true\nScreenRain = 7\nScreenRainAmount = -1\n");
                var look = new ScreenLook();
                look.Load(Config.Load(path).Ini);
                Assert.Equal(LookChoice.PalmCityAuto, look.Look);
                Assert.Equal(CarCameraLook.PalmCityClearDay, look.CarCameraLook);
                Assert.True(look.DashCam && look.FadedBlacks);
                Assert.Equal(1f, look.Strength);
                Assert.Equal(ScreenRainViews.Off, look.Rain);
                Assert.Equal(0f, look.RainAmount);
            }
        }

        static int Hash(string name) => HandlingInfo.Joaat(name);
    }
}
