// Replay cars: spawned cars that play a take, with a clone of the player driving. Plan:
// references/car-camera-plan.md.

using System;
using System.Collections.Generic;
using System.IO;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>A car's model and look: colors, mods, wheels, extras, livery, plate, and window tint.</summary>
    sealed class VehicleLook
    {
        /// <summary>Mod types with an index, 0 to 49, apart from the toggles, 17 to 22: turbo, tire smoke, and xenon among them.</summary>
        const int ModTypes = 50, FirstToggle = 17, LastToggle = 22, FrontWheels = 23, RearWheels = 24, Extras = 14;

        public int Model;
        /// <summary>Model's name, for the replay file list.</summary>
        public string Name = "";
        int primary, secondary, pearl, wheelColor, wheelType, livery, plateStyle, tint;
        string plate;
        bool customPrimary, customSecondary;
        int[] primaryRgb, secondaryRgb, smokeRgb;
        readonly int[] mods = new int[ModTypes];
        readonly bool[] customTires = new bool[ModTypes];
        readonly bool[] toggles = new bool[ModTypes];
        /// <summary>Extras 1 to 14: whether each exists, and is on.</summary>
        readonly bool[] extraExists = new bool[Extras + 1], extraOn = new bool[Extras + 1];

        public static VehicleLook Of(Vehicle v)
        {
            var look = new VehicleLook { Model = v.Model.Hash, Name = HandlingInfo.ModelName(v) };
            look.Read(v);
            return look;
        }

        /// <summary>For a replay file.</summary>
        public void Write(BinaryWriter w)
        {
            w.Write(Model);
            w.Write(Name ?? "");
            foreach (int x in new[] { primary, secondary, pearl, wheelColor, wheelType, livery, plateStyle, tint })
            {
                w.Write(x);
            }
            w.Write(plate ?? "");
            w.Write(customPrimary);
            w.Write(customSecondary);
            foreach (int[] rgb in new[] { primaryRgb, secondaryRgb, smokeRgb })
            {
                for (int i = 0; i < 3; i++)
                {
                    w.Write(rgb[i]);
                }
            }
            w.Write(ModTypes);
            for (int i = 0; i < ModTypes; i++)
            {
                w.Write(mods[i]);
                w.Write(customTires[i]);
                w.Write(toggles[i]);
            }
            w.Write(Extras);
            for (int i = 1; i <= Extras; i++)
            {
                w.Write(extraExists[i]);
                w.Write(extraOn[i]);
            }
        }

        /// <summary>From a replay file, as Write wrote it.</summary>
        public static VehicleLook Read(BinaryReader r)
        {
            var look = new VehicleLook { Model = r.ReadInt32(), Name = r.ReadString() };
            look.primary = r.ReadInt32();
            look.secondary = r.ReadInt32();
            look.pearl = r.ReadInt32();
            look.wheelColor = r.ReadInt32();
            look.wheelType = r.ReadInt32();
            look.livery = r.ReadInt32();
            look.plateStyle = r.ReadInt32();
            look.tint = r.ReadInt32();
            look.plate = r.ReadString();
            look.customPrimary = r.ReadBoolean();
            look.customSecondary = r.ReadBoolean();
            look.primaryRgb = new[] { r.ReadInt32(), r.ReadInt32(), r.ReadInt32() };
            look.secondaryRgb = new[] { r.ReadInt32(), r.ReadInt32(), r.ReadInt32() };
            look.smokeRgb = new[] { r.ReadInt32(), r.ReadInt32(), r.ReadInt32() };
            int modTypes = r.ReadInt32();
            for (int i = 0; i < modTypes; i++)
            {
                int mod = r.ReadInt32();
                bool custom = r.ReadBoolean(), toggle = r.ReadBoolean();
                if (i < ModTypes)
                {
                    look.mods[i] = mod;
                    look.customTires[i] = custom;
                    look.toggles[i] = toggle;
                }
            }
            int extras = r.ReadInt32();
            for (int i = 1; i <= extras; i++)
            {
                bool exists = r.ReadBoolean(), on = r.ReadBoolean();
                if (i <= Extras)
                {
                    look.extraExists[i] = exists;
                    look.extraOn[i] = on;
                }
            }
            return look;
        }

        void Read(Vehicle v)
        {
            GetPair(Hash.GET_VEHICLE_COLOURS, v, out primary, out secondary);
            GetPair(Hash.GET_VEHICLE_EXTRA_COLOURS, v, out pearl, out wheelColor);
            customPrimary = Function.Call<bool>(Hash.GET_IS_VEHICLE_PRIMARY_COLOUR_CUSTOM, v);
            customSecondary = Function.Call<bool>(Hash.GET_IS_VEHICLE_SECONDARY_COLOUR_CUSTOM, v);
            primaryRgb = GetRgb(Hash.GET_VEHICLE_CUSTOM_PRIMARY_COLOUR, v);
            secondaryRgb = GetRgb(Hash.GET_VEHICLE_CUSTOM_SECONDARY_COLOUR, v);
            smokeRgb = GetRgb(Hash.GET_VEHICLE_TYRE_SMOKE_COLOR, v);
            wheelType = Function.Call<int>(Hash.GET_VEHICLE_WHEEL_TYPE, v);
            for (int i = 0; i < ModTypes; i++)
            {
                if (i >= FirstToggle && i <= LastToggle)
                {
                    toggles[i] = Function.Call<bool>(Hash.IS_TOGGLE_MOD_ON, v, i);
                    continue;
                }
                mods[i] = Function.Call<int>(Hash.GET_VEHICLE_MOD, v, i);
                customTires[i] = (i == FrontWheels || i == RearWheels) && Function.Call<bool>(Hash.GET_VEHICLE_MOD_VARIATION, v, i);
            }
            for (int i = 1; i <= Extras; i++)
            {
                extraExists[i] = Function.Call<bool>(Hash.DOES_EXTRA_EXIST, v, i);
                extraOn[i] = extraExists[i] && Function.Call<bool>(Hash.IS_VEHICLE_EXTRA_TURNED_ON, v, i);
            }
            livery = Function.Call<int>(Hash.GET_VEHICLE_LIVERY, v);
            plate = Function.Call<string>(Hash.GET_VEHICLE_NUMBER_PLATE_TEXT, v);
            plateStyle = Function.Call<int>(Hash.GET_VEHICLE_NUMBER_PLATE_TEXT_INDEX, v);
            tint = Function.Call<int>(Hash.GET_VEHICLE_WINDOW_TINT, v);
        }

        public void Apply(Vehicle v)
        {
            Function.Call(Hash.SET_VEHICLE_MOD_KIT, v, 0);
            Function.Call(Hash.SET_VEHICLE_WHEEL_TYPE, v, wheelType);
            for (int i = 0; i < ModTypes; i++)
            {
                if (i >= FirstToggle && i <= LastToggle)
                {
                    Function.Call(Hash.TOGGLE_VEHICLE_MOD, v, i, toggles[i]);
                }
                else if (mods[i] >= 0)
                {
                    Function.Call(Hash.SET_VEHICLE_MOD, v, i, mods[i], customTires[i]);
                }
            }
            for (int i = 1; i <= Extras; i++)
            {
                if (extraExists[i])
                {
                    Function.Call(Hash.SET_VEHICLE_EXTRA, v, i, !extraOn[i]);
                }
            }
            Function.Call(Hash.SET_VEHICLE_COLOURS, v, primary, secondary);
            Function.Call(Hash.SET_VEHICLE_EXTRA_COLOURS, v, pearl, wheelColor);
            if (customPrimary)
            {
                Function.Call(Hash.SET_VEHICLE_CUSTOM_PRIMARY_COLOUR, v, primaryRgb[0], primaryRgb[1], primaryRgb[2]);
            }
            if (customSecondary)
            {
                Function.Call(Hash.SET_VEHICLE_CUSTOM_SECONDARY_COLOUR, v, secondaryRgb[0], secondaryRgb[1], secondaryRgb[2]);
            }
            Function.Call(Hash.SET_VEHICLE_TYRE_SMOKE_COLOR, v, smokeRgb[0], smokeRgb[1], smokeRgb[2]);
            if (livery >= 0)
            {
                Function.Call(Hash.SET_VEHICLE_LIVERY, v, livery);
            }
            Function.Call(Hash.SET_VEHICLE_NUMBER_PLATE_TEXT, v, plate ?? "");
            Function.Call(Hash.SET_VEHICLE_NUMBER_PLATE_TEXT_INDEX, v, plateStyle);
            Function.Call(Hash.SET_VEHICLE_WINDOW_TINT, v, tint);
        }

        static void GetPair(Hash hash, Vehicle v, out int a, out int b)
        {
            var x = new OutputArgument();
            var y = new OutputArgument();
            Function.Call(hash, v, x, y);
            a = x.GetResult<int>();
            b = y.GetResult<int>();
        }

        static int[] GetRgb(Hash hash, Vehicle v)
        {
            var r = new OutputArgument();
            var g = new OutputArgument();
            var b = new OutputArgument();
            Function.Call(hash, v, r, g, b);
            return new[] { r.GetResult<int>(), g.GetResult<int>(), b.GetResult<int>() };
        }
    }

    /// <summary>
    /// A spawned car that plays a take: its velocity and spin corrected toward the recording each frame, as the player's car
    /// in a replay, and the recorded throttle, brake, handbrake, and wheel angle written to it; only the player's car
    /// takes inputs through its controls. Driven by a clone of the player, with its AI's reactions blocked, or by no one.
    /// </summary>
    sealed class ReplayCar
    {
        public Vehicle Car { get; private set; }
        public Ped Driver { get; private set; }
        int index;

        /// <summary>Spawns the car at a take's first frame; null when the game can't create it.</summary>
        public static ReplayCar Spawn(VehicleLook look, ReplayFrame first, bool clone)
        {
            var model = new Model(look.Model);
            Vehicle car = GameApi.CreateVehicle(model, first.Position, 0f);
            if (car == null || !car.Exists())
            {
                return null;
            }
            look.Apply(car);
            // Away from the player: collision kept loaded around it, and full physics, never the game's simplest.
            Function.Call((Hash)0x0DC7CABAB1E9B67E, car, true, 1); // SET_ENTITY_LOAD_COLLISION_FLAG
            Function.Call((Hash)0xB088E9A47AE6EDD5, car, true); // SET_DISABLE_SUPERDUMMY
            // Invulnerable: no damage, dents, burst tires, broken wheels, or parts coming off.
            Function.Call(Hash.SET_ENTITY_INVINCIBLE, car, true);
            Function.Call(Hash.SET_ENTITY_PROOFS, car, true, true, true, true, true, true, true, true);
            Function.Call(Hash.SET_VEHICLE_CAN_BE_VISIBLY_DAMAGED, car, false);
            Function.Call(Hash.SET_VEHICLE_TYRES_CAN_BURST, car, false);
            Function.Call(Hash.SET_VEHICLE_WHEELS_CAN_BREAK, car, false);
            Function.Call(Hash.SET_VEHICLE_CAN_BREAK, car, false);
            Function.Call(Hash.SET_VEHICLE_STRONG, car, true);
            Function.Call(Hash.SET_VEHICLE_DIRT_LEVEL, car, 0f);
            var replayCar = new ReplayCar { Car = car };
            if (clone)
            {
                Ped driver = Function.Call<Ped>(Hash.CLONE_PED, Game.Player.Character, false, false, true);
                if (driver != null && driver.Exists())
                {
                    Function.Call(Hash.SET_PED_INTO_VEHICLE, driver, car, -1);
                    Function.Call(Hash.SET_BLOCKING_OF_NON_TEMPORARY_EVENTS, driver, true);
                    Function.Call(Hash.SET_PED_CAN_BE_DRAGGED_OUT, driver, false);
                    Function.Call(Hash.SET_PED_CAN_BE_KNOCKED_OFF_VEHICLE, driver, 1);
                    // Not thrown through the windshield in a crash.
                    Function.Call(Hash.SET_PED_CONFIG_FLAG, driver, 32, false);
                    Function.Call(Hash.SET_ENTITY_INVINCIBLE, driver, true);
                    replayCar.Driver = driver;
                }
            }
            Function.Call(Hash.SET_VEHICLE_ENGINE_ON, car, true, true, false);
            Replay.MoveTo(car, first);
            return replayCar;
        }

        /// <summary>The car is touching another vehicle: the player's car or traffic.</summary>
        bool Touching()
        {
            foreach (Vehicle v in World.GetNearbyVehicles(Car.Position, 8f))
            {
                if (v.Handle != Car.Handle && Function.Call<bool>(Hash.IS_ENTITY_TOUCHING_ENTITY, Car, v))
                {
                    return true;
                }
            }
            return false;
        }

        public bool Usable => Car != null && Car.Exists() && !Car.IsDead;

        /// <summary>Time between repairs of what invincibility leaves: scratches, dents, and dirt; ms.</summary>
        const int CleanMs = 1000;
        int nextClean;

        /// <summary>Takes off scratches, dents, and dirt, which an invincible car still gets, once a second.</summary>
        public void KeepClean()
        {
            if (Game.GameTime < nextClean)
            {
                return;
            }
            nextClean = Game.GameTime + CleanMs;
            Repair(Car);
            Function.Call(Hash.SET_VEHICLE_DIRT_LEVEL, Car, 0f);
        }

        /// <summary>Takes off scratches and dents; repaired too if its health dropped.</summary>
        internal static void Repair(Vehicle car)
        {
            if (car.BodyHealth < 1000f || car.EngineHealth < 1000f)
            {
                Function.Call(Hash.SET_VEHICLE_FIXED, car);
            }
            Function.Call(Hash.SET_VEHICLE_DEFORMATION_FIXED, car);
            Function.Call(Hash.REMOVE_DECALS_FROM_VEHICLE, car);
        }

        /// <summary>
        /// Drives the car toward the take at time t, for this frame: inputs written, then velocity and spin corrected. Gives
        /// the gap to the recording before the correction, m, and whether the car was moved onto it.
        /// </summary>
        public void Drive(List<ReplayFrame> take, float t, out float gap, out bool snapped)
        {
            ReplayFrame f = Replay.Sample(take, t, ref index);
            KeepClean();
            Function.Call(Hash.SET_VEHICLE_ENGINE_ON, Car, true, true, false);
            Replay.KeepGear(Car, f.Gear, "replay car " + Car.Handle);
            // Brake while rolling backward was the reverse pedal.
            bool reversing = Vector3.Dot(Car.Velocity, Car.ForwardVector) < -0.5f;
            Car.SteeringAngle = f.SteerAngle;
            Car.ThrottlePower = reversing ? -f.Brake : f.Throttle;
            Car.BrakePower = reversing ? 0f : f.Brake;
            Function.Call(Hash.SET_VEHICLE_HANDBRAKE, Car, f.Handbrake);
            Function.Call(Hash.SET_VEHICLE_BRAKE_LIGHTS, Car, !reversing && f.Brake > 0.05f);
            gap = (f.Position - Car.Position).Length();
            if (Touching())
            {
                // Keeps the recorded motion through a hit, so the other car is knocked aside and this one stays on the take.
                Car.Velocity = f.Velocity;
                Car.LocalRotationVelocity = Replay.ToLocal(Car, f.Spin);
            }
            snapped = Replay.Correct(Car, f, WorldSpin(Car));
        }

        /// <summary>Puts the car at the take's time t at once.</summary>
        public void MoveTo(List<ReplayFrame> take, float t)
        {
            index = 0;
            Replay.MoveTo(Car, Replay.Sample(take, t, ref index));
        }

        public void Delete()
        {
            if (Driver != null && Driver.Exists())
            {
                Driver.Delete();
            }
            if (Car != null && Car.Exists())
            {
                Car.Delete();
            }
            Driver = null;
            Car = null;
        }

        static Vector3 WorldSpin(Vehicle v)
        {
            Vector3 s = v.LocalRotationVelocity;
            return v.RightVector * s.X + v.ForwardVector * s.Y + v.UpVector * s.Z;
        }
    }

    /// <summary>
    /// The player's car made invulnerable during a replay, as replay cars are, with scratches and dents taken off once a
    /// second; its own settings put back after. Visible damage, breaking, and strength can't be read, and go back to the
    /// game's defaults.
    /// </summary>
    sealed class CarProtection
    {
        const int CleanMs = 1000;
        Vehicle car;
        bool invincible, tiresBurst, wheelsBreak;
        readonly OutputArgument[] proofs = new OutputArgument[8];
        readonly bool[] saved = new bool[8];
        int nextClean;

        public void Apply(Vehicle v)
        {
            Restore();
            if (v == null || !v.Exists())
            {
                return;
            }
            car = v;
            invincible = car.IsInvincible;
            tiresBurst = car.CanTiresBurst;
            wheelsBreak = car.CanWheelsBreak;
            for (int i = 0; i < proofs.Length; i++)
            {
                proofs[i] = new OutputArgument();
            }
            Function.Call((Hash)0xBE8CD9BE829BBEBF, car, proofs[0], proofs[1], proofs[2], proofs[3], proofs[4], proofs[5], proofs[6], proofs[7]); // GET_ENTITY_PROOFS
            for (int i = 0; i < proofs.Length; i++)
            {
                saved[i] = proofs[i].GetResult<bool>();
            }
            Function.Call(Hash.SET_ENTITY_INVINCIBLE, car, true);
            Function.Call(Hash.SET_ENTITY_PROOFS, car, true, true, true, true, true, true, saved[6], true);
            Function.Call(Hash.SET_VEHICLE_CAN_BE_VISIBLY_DAMAGED, car, false);
            Function.Call(Hash.SET_VEHICLE_TYRES_CAN_BURST, car, false);
            Function.Call(Hash.SET_VEHICLE_WHEELS_CAN_BREAK, car, false);
            Function.Call(Hash.SET_VEHICLE_CAN_BREAK, car, false);
            Function.Call(Hash.SET_VEHICLE_STRONG, car, true);
            nextClean = 0;
        }

        /// <summary>Call every frame of the replay.</summary>
        public void KeepClean()
        {
            if (car == null || !car.Exists() || Game.GameTime < nextClean)
            {
                return;
            }
            nextClean = Game.GameTime + CleanMs;
            ReplayCar.Repair(car);
        }

        public void Restore()
        {
            if (car != null && car.Exists())
            {
                Function.Call(Hash.SET_ENTITY_INVINCIBLE, car, invincible);
                Function.Call(Hash.SET_ENTITY_PROOFS, car, saved[0], saved[1], saved[2], saved[3], saved[4], saved[5], saved[6], saved[7]);
                Function.Call(Hash.SET_VEHICLE_CAN_BE_VISIBLY_DAMAGED, car, true);
                Function.Call(Hash.SET_VEHICLE_TYRES_CAN_BURST, car, tiresBurst);
                Function.Call(Hash.SET_VEHICLE_WHEELS_CAN_BREAK, car, wheelsBreak);
                Function.Call(Hash.SET_VEHICLE_CAN_BREAK, car, true);
                Function.Call(Hash.SET_VEHICLE_STRONG, car, false);
            }
            car = null;
        }
    }
}
