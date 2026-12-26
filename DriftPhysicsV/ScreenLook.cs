// Looks and rain on the screen, drawn by DriftPhysicsV.fx, without game calls.

using System;
using System.Collections.Generic;
using GTA.Math;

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
        /// <summary>Time constant of the smoothing of the car's motion for rain on the screen, s.</summary>
        const float RainMotionTime = 0.15f;
        /// <summary>Most change in velocity in a frame that's driving, m/s; and most force in a corner that counts, g.</summary>
        const float MaxChange = 20f, MaxCorner = 3f;
        const float Gravity = 9.81f;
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
        /// <summary>Car's motion for rain on the screen, smoothed: speed toward the view, and to its right, km/h.</summary>
        public float RainSpeed { get; private set; }
        public float RainSide { get; private set; }
        /// <summary>Force that turns the car, to the view's right, g; 0 for braking and speeding up.</summary>
        public float RainCorner { get; private set; }
        Vector3 lastVelocity;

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
        /// Velocity is the car's, m/s, and rotation the camera's, deg, in the game's rotation order 2.
        /// </summary>
        public void UpdateRain(bool shows, float level, Vector3 velocity, Vector3 rotation, float dt)
        {
            double pitch = rotation.X * Math.PI / 180.0, heading = rotation.Z * Math.PI / 180.0;
            var ahead = new Vector3((float)(-Math.Sin(heading) * Math.Cos(pitch)), (float)(Math.Cos(heading) * Math.Cos(pitch)), (float)Math.Sin(pitch));
            var right = new Vector3((float)Math.Cos(heading), (float)Math.Sin(heading), 0f);
            Vector3 change = velocity - lastVelocity;
            lastVelocity = velocity;
            // At the car's motion at once when rain starts, and after a teleport or a skip in a replay.
            bool start = ScreenRain <= 0f || change.Length() > MaxChange;
            float k = start ? 1f : 1f - (float)Math.Exp(-dt / RainMotionTime);
            RainSpeed += (Math.Max(0f, Vector3.Dot(velocity, ahead)) * 3.6f - RainSpeed) * k;
            RainSide += (Vector3.Dot(velocity, right) * 3.6f - RainSide) * k;
            float corner = start || dt <= 0f ? 0f : Vector3.Dot(Across(change, velocity), right) / dt / Gravity;
            RainCorner += (MathUtil.Clamp(corner, -MaxCorner, MaxCorner) - RainCorner) * k;
            ScreenRain = shows ? Toward(ScreenRain, Math.Min(MostRain, level * RainAmount), dt / RainFadeTime) : 0f;
        }

        /// <summary>
        /// The part of a change in velocity that turns it, without braking or speeding up. In a slide, braking pulls against
        /// the airflow that carries the drops.
        /// </summary>
        static Vector3 Across(Vector3 change, Vector3 velocity)
        {
            float speed = velocity.Length();
            if (speed < 2f)
            {
                return Vector3.Zero;
            }
            Vector3 way = velocity / speed;
            return change - way * Vector3.Dot(change, way);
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
