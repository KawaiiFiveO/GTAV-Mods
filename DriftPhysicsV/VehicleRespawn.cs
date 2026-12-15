using System;
using GTA;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>
    /// Replaces the player's car with a new one of the same model, with its mods and colors; values the game copies
    /// from the handling when a car spawns are read again.
    /// </summary>
    static class VehicleRespawn
    {
        /// <summary>Time after a respawn when the car's gear is kept, ms.</summary>
        const int KeepGearTime = 2000;

        static Vehicle respawned;
        static int gear, keepGearUntil;

        /// <summary>Each frame: a car respawned while moving starts in reverse, and can stay in it for seconds.</summary>
        public static void Update()
        {
            if (respawned == null)
            {
                return;
            }
            if (Game.GameTime >= keepGearUntil || !respawned.Exists())
            {
                respawned = null;
                return;
            }
            Replay.KeepGear(respawned, gear, "respawned car");
        }

        public static Vehicle Respawn(Vehicle old)
        {
            Model model = old.Model;
            Vector3 position = old.Position;
            float heading = old.Heading;
            Vector3 velocity = old.Velocity;
            int oldGear = old.CurrentGear;
            VehicleModCollection from = old.Mods;

            // Read everything before the old car is gone.
            VehicleWheelType wheelType = from.WheelType;
            int livery = from.Livery;
            VehicleWindowTint tint = from.WindowTint;
            VehicleColor primary = from.PrimaryColor, secondary = from.SecondaryColor, rim = from.RimColor,
                pearl = from.PearlescentColor, trim = from.TrimColor, dash = from.DashboardColor;
            bool customPrimary = from.IsPrimaryColorCustom, customSecondary = from.IsSecondaryColorCustom;
            System.Drawing.Color customPrimaryColor = from.CustomPrimaryColor, customSecondaryColor = from.CustomSecondaryColor;
            System.Drawing.Color smoke = from.TireSmokeColor;
            string plate = from.LicensePlate;
            LicensePlateStyle plateStyle = from.LicensePlateStyle;

            Array modTypes = Enum.GetValues(typeof(VehicleModType));
            var indices = new int[modTypes.Length];
            var variations = new bool[modTypes.Length];
            for (int i = 0; i < modTypes.Length; i++)
            {
                VehicleMod mod = from[(VehicleModType)modTypes.GetValue(i)];
                indices[i] = mod.Index;
                variations[i] = mod.Variation;
            }
            Array toggleTypes = Enum.GetValues(typeof(VehicleToggleModType));
            var toggles = new bool[toggleTypes.Length];
            for (int i = 0; i < toggleTypes.Length; i++)
            {
                toggles[i] = from[(VehicleToggleModType)toggleTypes.GetValue(i)].IsInstalled;
            }

            Ped player = Game.Player.Character;
            old.Delete();
            Vehicle car = GameApi.CreateVehicle(model, position, heading);
            if (car == null)
            {
                return null;
            }
            player.SetIntoVehicle(car, VehicleSeat.Driver);

            VehicleModCollection to = car.Mods;
            to.InstallModKit();
            to.WheelType = wheelType;
            for (int i = 0; i < modTypes.Length; i++)
            {
                if (indices[i] >= 0)
                {
                    VehicleMod mod = to[(VehicleModType)modTypes.GetValue(i)];
                    mod.Index = indices[i];
                    mod.Variation = variations[i];
                }
            }
            for (int i = 0; i < toggleTypes.Length; i++)
            {
                to[(VehicleToggleModType)toggleTypes.GetValue(i)].IsInstalled = toggles[i];
            }
            to.Livery = livery;
            to.WindowTint = tint;
            to.PrimaryColor = primary;
            to.SecondaryColor = secondary;
            to.RimColor = rim;
            to.PearlescentColor = pearl;
            to.TrimColor = trim;
            to.DashboardColor = dash;
            if (customPrimary) to.CustomPrimaryColor = customPrimaryColor;
            if (customSecondary) to.CustomSecondaryColor = customSecondaryColor;
            to.TireSmokeColor = smoke;
            to.LicensePlate = plate;
            to.LicensePlateStyle = plateStyle;
            car.IsEngineRunning = true;
            car.Velocity = velocity;
            respawned = car;
            // The new handling can have fewer gears.
            gear = Math.Min(oldGear, car.HandlingData.InitialDriveGears);
            keepGearUntil = Game.GameTime + KeepGearTime;
            Update();
            return car;
        }
    }
}
