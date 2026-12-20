using System;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;
using Control = GTA.Control;

namespace DriftPhysics
{
    /// <summary>
    /// Manual transmission for the player's car: sequential shifts on keys or gamepad buttons, with a short clutch dip;
    /// the game's gearbox is stopped from shifting it.
    /// </summary>
    sealed class ManualTransmission
    {
        /// <summary>Clutch at a shift; the game's own value, from which it engages the clutch again.</summary>
        const float DipClutch = 0.1f;
        /// <summary>Rev limiter: revs where it cuts the throttle, for CutTime, s, and the revs it shows then.</summary>
        const float LimitRpm = 0.999f, CutTime = 0.1f, CutRpm = 0.93f;

        readonly GearboxHook hook = new GearboxHook();
        readonly GearSelector selector = new GearSelector();
        bool? otherFound;
        int car;
        bool upHeld, downHeld;
        float cut;
        /// <summary>The handbrake is held on for HoldsStill, in this car.</summary>
        Vehicle heldStill;

        /// <summary>Chosen in the menu.</summary>
        public bool On;
        public Keys UpKey, DownKey;
        public Control[] UpPad = Array.Empty<Control>(), DownPad = Array.Empty<Control>();

        /// <summary>Gear held in the player's car; -1 when manual isn't driving it.</summary>
        public int Gear { get; private set; } = -1;

        /// <summary>Not found in this game version, or not writable.</summary>
        public bool Unsupported => hook.Unsupported;
        /// <summary>Shifts are read this frame: driving, outside a replay.</summary>
        public bool Shifting { get; private set; }
        /// <summary>The rev limiter is cutting the throttle.</summary>
        public bool Cutting => cut > 0f;

        /// <summary>ikt's Manual Transmission is loaded; both would shift the same car.</summary>
        public bool OtherFound
        {
            get
            {
                if (otherFound == null)
                {
                    otherFound = Process.GetCurrentProcess().Modules.Cast<ProcessModule>()
                        .Any(m => string.Equals(m.ModuleName, "Gears.asi", StringComparison.OrdinalIgnoreCase));
                }
                return otherFound.Value;
            }
        }

        public void Load(IniFile ini)
        {
            On = ini.GetValue("Transmission", "Mode", "Auto").Trim().Equals("Manual", StringComparison.OrdinalIgnoreCase);
            selector.Reverse = ini.GetValue("Transmission", "Reverse", ReverseMode.Brake);
        }

        /// <summary>Finds the game's gearbox code; false when manual can't work in this game.</summary>
        public bool Prepare() => !OtherFound && hook.Prepare();

        /// <summary>
        /// Each frame, with the player's car while they drive it, or null; replayGear is the gear recorded for this frame
        /// of a replay, or -1. Shift presses are left to a menu that's open.
        /// </summary>
        public void Update(Vehicle vehicle, int replayGear, bool menuOpen)
        {
            bool wanted = On && !OtherFound;
            bool driving = wanted && vehicle != null && Nitro.IsLand(vehicle);
            hook.Update(wanted, driving ? vehicle.MemoryAddress : IntPtr.Zero);
            int shift = ReadShift(menuOpen);
            Shifting = false;
            if (!driving || !hook.Active)
            {
                HoldStill(null, StillPedal.None);
                Gear = -1;
                cut = 0f;
                selector.Reset();
                return;
            }
            if (vehicle.Handle != car)
            {
                car = vehicle.Handle;
                selector.Reset();
            }
            if (replayGear >= 0)
            {
                selector.Follow(replayGear);
            }
            else
            {
                Shifting = true;
                // The game starts its switch to reverse and back in the next gear.
                selector.Update(vehicle.NextGear, vehicle.HighGear, Vector3.Dot(vehicle.Velocity, vehicle.ForwardVector), shift);
            }
            Gear = selector.Gear;
            vehicle.CurrentGear = Gear;
            vehicle.NextGear = Gear;
            float forward = Vector3.Dot(vehicle.Velocity, vehicle.ForwardVector);
            HoldStill(vehicle, Shifting ? selector.HoldsStill(forward, GameApi.GetControlValue(Control.VehicleAccelerate), GameApi.GetControlValue(Control.VehicleBrake))
                : StillPedal.None);
            if (selector.Shifted)
            {
                vehicle.Clutch = DipClutch;
            }
            LimitRevs(vehicle);
            if (Shifting)
            {
                PadActions.Disable(UpPad);
                PadActions.Disable(DownPad);
            }
        }

        /// <summary>
        /// Keeps a nearly stopped car from moving against its gear: the pedal is taken from the game, which would turn it
        /// into throttle the other way, and the handbrake holds the car.
        /// </summary>
        void HoldStill(Vehicle vehicle, StillPedal pedal)
        {
            bool hold = pedal != StillPedal.None;
            if (heldStill != null && (!hold || heldStill != vehicle))
            {
                if (heldStill.Exists())
                {
                    Function.Call(Hash.SET_VEHICLE_HANDBRAKE, heldStill, false);
                }
                heldStill = null;
            }
            if (!hold)
            {
                return;
            }
            Control control = pedal == StillPedal.Brake ? Control.VehicleBrake : Control.VehicleAccelerate;
            Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, (int)control, true);
            Function.Call(Hash.SET_VEHICLE_HANDBRAKE, vehicle, true);
            heldStill = vehicle;
        }

        void LimitRevs(Vehicle vehicle)
        {
            cut = Math.Max(0f, cut - Game.LastFrameTime);
            if (cut <= 0f && vehicle.CurrentRPM >= LimitRpm)
            {
                cut = CutTime;
                vehicle.CurrentRPM = CutRpm;
            }
            if (cut > 0f)
            {
                Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, (int)Control.VehicleAccelerate, true);
            }
        }

        public void Restore()
        {
            HoldStill(null, StillPedal.None);
            hook.Restore();
        }

        /// <summary>Gearbox code state, for the Debug menu.</summary>
        public string Report() => OtherFound ? "Manual Transmission (Gears.asi) found" : "shift hold " + hook.Report();

        /// <summary>1 for an up press this frame, -1 for down, 0 for none or both, or with a menu open.</summary>
        int ReadShift(bool menuOpen)
        {
            bool pad = Game.LastInputMethod == InputMethod.GamePad;
            bool up = IsKeyHeld(UpKey) || (pad && PadInput.Counts(UpPad));
            bool down = IsKeyHeld(DownKey) || (pad && PadInput.Counts(DownPad));
            int shift = (up && !upHeld ? 1 : 0) - (down && !downHeld ? 1 : 0);
            upHeld = up;
            downHeld = down;
            return menuOpen ? 0 : shift;
        }

        static bool IsKeyHeld(Keys key) => key != Keys.None && Nitro.IsKeyHeld(key);
    }
}
