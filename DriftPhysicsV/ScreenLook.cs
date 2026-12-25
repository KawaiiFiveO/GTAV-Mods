// Looks and rain on the screen, drawn by DashCam.fx, without game calls.

using System;
using System.Collections.Generic;

namespace DriftPhysics
{
    /// <summary>Look for a view; PalmCityAuto goes by the hour and the weather.</summary>
    enum LookChoice
    {
        Off,
        PalmCityAuto,
        PalmCityClearDay,
        PalmCityRainyDay,
        PalmCityNight,
    }

    /// <summary>Car Camera's look: Same as in the game's own views, or one of LookChoice's.</summary>
    enum CarCameraLook
    {
        Same,
        Off,
        PalmCityAuto,
        PalmCityClearDay,
        PalmCityRainyDay,
        PalmCityNight,
    }

    /// <summary>Views with rain on the screen: Normal, the game's own; CarCamera; or Both.</summary>
    enum ScreenRainViews
    {
        Off,
        Normal,
        CarCamera,
        Both,
    }

    /// <summary>View showing: Normal, the game's own; Car Camera's dash cam; or another of Car Camera's shots.</summary>
    enum LookView
    {
        Normal,
        CarCamera,
        DashCam,
    }

    /// <summary>Strengths of the looks and of rain on the screen, faded as the view, choice, hour, and weather change.</summary>
    sealed class ScreenLook
    {
        /// <summary>Time a look takes to fade fully in or out, and rain on the screen to start or stop, s.</summary>
        public const float FadeTime = 0.5f, RainFadeTime = 0.6f;
        /// <summary>Most rain on the screen, in rain levels.</summary>
        public const float MostRain = 2f;

        /// <summary>Weathers with the rainy day's look, by hash, and their share of it; others have the clear day's.</summary>
        static readonly Dictionary<int, float> RainyWeathers = Weathers();

        public LookChoice Look;
        public CarCameraLook CarCameraLook;
        /// <summary>The dash cam has Car Camera's look.</summary>
        public bool DashCam;
        public float Strength = 1f;
        /// <summary>Blacks and whites as a recording's with video levels shown as full.</summary>
        public bool FadedBlacks;
        public ScreenRainViews Rain;
        /// <summary>Multiple of the game's rain level on the screen, 0 to MostRain.</summary>
        public float RainAmount = 1f;

        /// <summary>Each look's strength, 0 to 1; together, Strength at most.</summary>
        public float ClearDay { get; private set; }
        public float RainyDay { get; private set; }
        public float Night { get; private set; }
        /// <summary>Rain clouds' share of the night sky, 0 for clear to 1.</summary>
        public float NightClouds { get; private set; }
        /// <summary>Rain on the screen, 0 to MostRain.</summary>
        public float ScreenRain { get; private set; }

        /// <summary>A look or rain on the screen shows, or is fading.</summary>
        public bool Shows => ClearDay > 0f || RainyDay > 0f || Night > 0f || ScreenRain > 0f;

        public void Load(IniFile ini)
        {
            Look = Parse(ini.GetValue("Look", "Look", "Off"), LookChoice.Off);
            CarCameraLook = Parse(ini.GetValue("Look", "CarCameraLook", "Same"), CarCameraLook.Same);
            DashCam = ini.GetValue("Look", "DashCamLook", false);
            Strength = MathUtil.Clamp(ini.GetValue("Look", "Strength", 1f), 0f, 1f);
            FadedBlacks = ini.GetValue("Look", "FadedBlacks", false);
            Rain = Parse(ini.GetValue("Look", "ScreenRain", "Off"), ScreenRainViews.Off);
            RainAmount = MathUtil.Clamp(ini.GetValue("Look", "ScreenRainAmount", 1f), 0f, MostRain);
        }

        /// <summary>The look chosen for a view.</summary>
        public LookChoice For(LookView view)
        {
            if (view == LookView.Normal)
            {
                return Look;
            }
            if (view == LookView.DashCam && !DashCam)
            {
                return LookChoice.Off;
            }
            return CarCameraLook == CarCameraLook.Same ? Look : (LookChoice)(CarCameraLook - CarCameraLook.Off);
        }

        /// <summary>Whether a view can have rain on the screen; the dash cam has its glass.</summary>
        public bool RainIn(LookView view)
        {
            return view == LookView.Normal ? Rain == ScreenRainViews.Normal || Rain == ScreenRainViews.Both
                : view == LookView.CarCamera && (Rain == ScreenRainViews.CarCamera || Rain == ScreenRainViews.Both);
        }

        /// <summary>
        /// Moves the looks on by dt, s: darkness is the night's share at the hour, and rainy the rainy day's in the weather,
        /// each 0 to 1.
        /// </summary>
        public void Update(LookView view, float darkness, float rainy, float dt)
        {
            LookChoice look = For(view);
            float day = 1f - darkness, step = dt / FadeTime;
            bool auto = look == LookChoice.PalmCityAuto;
            ClearDay = Toward(ClearDay, Strength * (auto ? day * (1f - rainy) : look == LookChoice.PalmCityClearDay ? 1f : 0f), step);
            RainyDay = Toward(RainyDay, Strength * (auto ? day * rainy : look == LookChoice.PalmCityRainyDay ? 1f : 0f), step);
            Night = Toward(Night, Strength * (auto ? darkness : look == LookChoice.PalmCityNight ? 1f : 0f), step);
            NightClouds = rainy;
        }

        /// <summary>
        /// Moves rain on the screen on by dt, s, toward the game's rain level, 0 to 1; gone at once in a view without it.
        /// </summary>
        public void UpdateRain(bool shows, float level, float dt)
        {
            ScreenRain = shows ? Toward(ScreenRain, Math.Min(MostRain, level * RainAmount), dt / RainFadeTime) : 0f;
        }

        /// <summary>No look at once, as with ReShade effects off.</summary>
        public void Reset()
        {
            ClearDay = RainyDay = Night = 0f;
        }

        /// <summary>The rainy day's share, 0 to 1, in a mix of two weathers, by hash, with share of the second.</summary>
        public static float Rainy(int first, int second, float share)
        {
            share = MathUtil.Clamp(share, 0f, 1f);
            RainyWeathers.TryGetValue(first, out float a);
            RainyWeathers.TryGetValue(second, out float b);
            return a + (b - a) * share;
        }

        static Dictionary<int, float> Weathers()
        {
            var weathers = new Dictionary<int, float> { [HandlingInfo.Joaat("CLEARING")] = 0.5f };
            foreach (string name in new[] { "OVERCAST", "RAIN", "THUNDER", "FOGGY", "XMAS", "SNOW", "SNOWLIGHT", "BLIZZARD", "HALLOWEEN", "RAIN_HALLOWEEN", "SNOW_HALLOWEEN" })
            {
                weathers[HandlingInfo.Joaat(name)] = 1f;
            }
            return weathers;
        }

        static float Toward(float value, float target, float step) => value < target ? Math.Min(target, value + step) : Math.Max(target, value - step);

        static T Parse<T>(string text, T fallback) where T : struct
        {
            return Enum.TryParse(text.Trim(), true, out T value) && Enum.IsDefined(typeof(T), value) ? value : fallback;
        }
    }
}
