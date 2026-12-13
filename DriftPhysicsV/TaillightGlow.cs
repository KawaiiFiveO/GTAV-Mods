// Taillight glow on the road and bumper at night. Plan: references/dashcam-realism-plan.md.

using System;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>Cars with the glow: every car, or the others, leaving out the car the camera is on.</summary>
    enum GlowCars { All, Others }

    /// <summary>
    /// Red light from a car's taillights at night, as script lights: one low behind the bumper on the road, and one close
    /// behind it on the bumper; brighter while braking. One for each car, as LightTrails.
    /// </summary>
    sealed class TaillightGlow
    {
        /// <summary>Brake input for the full brake light.</summary>
        const float FullBrake = 0.2f;

        public bool On;
        public GlowCars Cars;
        /// <summary>Handle of the car the camera is on, set by the script each frame, for GlowCars.Others.</summary>
        public static int CameraCar { get; set; }
        /// <summary>Each light: m behind the car's rear, m above its bottom, range, m, and intensity.</summary>
        static readonly float[] DefaultRoad = { 0.4f, 0.15f, 5f, 0.8f }, DefaultBumper = { 0.5f, 0.45f, 1.2f, 0.8f };

        public float[] Road = DefaultRoad, Bumper = DefaultBumper;
        /// <summary>Intensity while braking, against the taillights alone.</summary>
        public float BrakeScale = 1.2f;

        public void Load(IniFile ini)
        {
            On = ini.GetValue("LightTrails", "Glow", false);
            Cars = string.Equals(ini.GetValue("LightTrails", "GlowCars", "All").Trim(), "Others", StringComparison.OrdinalIgnoreCase)
                ? GlowCars.Others : GlowCars.All;
            Road = Light(ini, "GlowRoad", DefaultRoad);
            Bumper = Light(ini, "GlowBumper", DefaultBumper);
            BrakeScale = CarShots.Clamp(ini.GetValue("LightTrails", "GlowBrake", 1.2f), 1f, 10f);
        }

        /// <summary>Takes the player's settings, for a replay car.</summary>
        public void Follow(TaillightGlow player)
        {
            On = player.On;
            Cars = player.Cars;
            Road = player.Road;
            Bumper = player.Bumper;
            BrakeScale = player.BrakeScale;
        }

        /// <summary>Lights the car this frame; daylight is 1 by day and 0 at night.</summary>
        public void Update(VehicleState state, bool hasCar, float daylight)
        {
            Vehicle car = state.Vehicle;
            if (!On || !hasCar || car == null || !car.Exists() || !Lights(Cars, car.Handle == CameraCar))
            {
                return;
            }
            float scale = Scale(daylight, car.AreLightsOn, state.BrakeInput, BrakeScale);
            if (scale <= 0f)
            {
                return;
            }
            car.Model.GetDimensions(out Vector3 min, out _);
            Draw(car, min, Road, scale);
            Draw(car, min, Bumper, scale);
        }

        /// <summary>Whether a car gets the glow, by the setting and whether the camera is on it.</summary>
        public static bool Lights(GlowCars cars, bool cameraCar) => cars == GlowCars.All || !cameraCar;

        /// <summary>Intensity's scale: 0 by day or with the lights off; BrakeScale while braking fully.</summary>
        public static float Scale(float daylight, bool lightsOn, float brake, float brakeScale)
        {
            if (!lightsOn)
            {
                return 0f;
            }
            float braking = Math.Max(0f, Math.Min(1f, brake / FullBrake));
            return (1f - Math.Max(0f, Math.Min(1f, daylight))) * (1f + (brakeScale - 1f) * braking);
        }

        static void Draw(Vehicle car, Vector3 min, float[] light, float scale)
        {
            Vector3 at = car.GetOffsetPosition(new Vector3(0f, min.Y - light[0], min.Z + light[1]));
            Function.Call(Hash.DRAW_LIGHT_WITH_RANGE, at.X, at.Y, at.Z, 255, 20, 10, light[2], light[3] * scale);
        }

        static float[] Light(IniFile ini, string key, float[] fallback)
        {
            float[] v = MountPreset.List(ini, "LightTrails", key, fallback, -2f, 100f);
            return new[]
            {
                CarShots.Clamp(v[0], -2f, 5f), CarShots.Clamp(v[1], -1f, 3f), CarShots.Clamp(v[2], 0.1f, 50f), CarShots.Clamp(v[3], 0f, 100f),
            };
        }
    }
}
