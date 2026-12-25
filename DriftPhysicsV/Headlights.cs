// Headlight setting kept for every car.

using System;
using GTA;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>Headlights, in the order the headlight button goes through them.</summary>
    enum HeadlightSetting
    {
        Off,
        Low,
        High,
    }

    /// <summary>
    /// Keeps the headlights as the player set them, day and night, in every land vehicle they drive: the headlight button
    /// changes the setting, in place of the game's lights.
    /// </summary>
    sealed class Headlights
    {
        /// <summary>SET_VEHICLE_LIGHTS's states: by the game, held off, and held on.</summary>
        const int ByGame = 0, HeldOff = 1, HeldOn = 2;
        /// <summary>Runs while the phone is in hand, where the D-pad's headlight button moves through it.</summary>
        const string PhoneScript = "cellphone_flashhand";

        public bool Keep;
        public HeadlightSetting Setting;
        /// <summary>Car whose lights are held, or null.</summary>
        Vehicle held;

        public void Load(IniFile ini)
        {
            Keep = ini.GetValue("Headlights", "Keep", false);
            Setting = Enum.TryParse(ini.GetValue("Headlights", "Setting", "Low").Trim(), true, out HeadlightSetting setting) && Enum.IsDefined(typeof(HeadlightSetting), setting)
                ? setting : HeadlightSetting.Low;
        }

        /// <summary>Takes the setting from the lights a car has now; no change with no car.</summary>
        public void Take(Vehicle car)
        {
            if (Holds(car))
            {
                Read(car, out bool on, out bool high);
                Setting = From(on, high);
            }
        }

        /// <summary>
        /// Each frame, with the vehicle the player drives, or null; canPress is false while the button is used for something
        /// else, such as a menu. Returns true when the button changed the setting.
        /// </summary>
        public bool Update(Vehicle car, bool canPress)
        {
            if (!Keep || !Holds(car))
            {
                Release();
                return false;
            }
            if (held != null && held.Handle != car.Handle)
            {
                Release();
            }
            held = car;
            Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, (int)Control.VehicleHeadlight, true);
            bool pressed = canPress && Function.Call<bool>(Hash.IS_DISABLED_CONTROL_JUST_PRESSED, 0, (int)Control.VehicleHeadlight) && !PhoneInHand();
            if (pressed)
            {
                Setting = Next(Setting);
            }
            // Each frame, as the game and its missions set them too.
            Function.Call(Hash.SET_VEHICLE_LIGHTS, car, Setting == HeadlightSetting.Off ? HeldOff : HeldOn);
            Function.Call(Hash.SET_VEHICLE_FULLBEAM, car, Setting == HeadlightSetting.High);
            return pressed;
        }

        /// <summary>Gives the lights back to the game.</summary>
        public void Release()
        {
            if (held != null && held.Exists())
            {
                Function.Call(Hash.SET_VEHICLE_LIGHTS, held, ByGame);
            }
            held = null;
        }

        /// <summary>Debug: the setting, and the lights as the game reports them.</summary>
        public string Report(Vehicle car)
        {
            string lights = "no car";
            if (Holds(car))
            {
                Read(car, out bool on, out bool high);
                lights = From(on, high).ToString();
            }
            return $"headlights {(held != null ? "kept" : "by the game")}, setting {Setting}, game reports {lights}";
        }

        public static HeadlightSetting Next(HeadlightSetting setting) => setting == HeadlightSetting.High ? HeadlightSetting.Off : setting + 1;

        /// <summary>The setting for a car's lights; high beams count only with the lights on.</summary>
        public static HeadlightSetting From(bool on, bool high) => !on ? HeadlightSetting.Off : high ? HeadlightSetting.High : HeadlightSetting.Low;

        static bool Holds(Vehicle car) => car != null && car.Exists() && Nitro.IsLand(car);

        static void Read(Vehicle car, out bool on, out bool high)
        {
            var lights = new OutputArgument();
            var beams = new OutputArgument();
            Function.Call(Hash.GET_VEHICLE_LIGHTS_STATE, car, lights, beams);
            on = lights.GetResult<bool>();
            high = beams.GetResult<bool>();
        }

        static bool PhoneInHand() => Function.Call<int>(Hash.GET_NUMBER_OF_THREADS_RUNNING_THE_SCRIPT_WITH_THIS_HASH, HandlingInfo.Joaat(PhoneScript)) > 0;
    }
}
