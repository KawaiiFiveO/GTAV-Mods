using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;
using Control = GTA.Control;

namespace DriftPhysics
{
    /// <summary>
    /// Manual transmission for the player's car: sequential shifts on keys or gamepad buttons, with a short clutch dip,
    /// shallower on a rev-matched downshift; the game's gearbox is stopped from shifting it.
    /// </summary>
    sealed class ManualTransmission
    {
        /// <summary>Clutch at a shift; the game's own value, from which it engages the clutch again.</summary>
        const float DipClutch = 0.1f, MatchedDipClutch = 0.5f;
        /// <summary>Frames a new car's gearbox is searched for, until found.</summary>
        const int SearchFrames = 30;
        const float Gravity = 9.81f;
        /// <summary>Least revs for engine braking: a gear too low for the speed has its revs at the top.</summary>
        const float BrakeRpm = 0.9f;
        /// <summary>Rev limiter: revs where it cuts the throttle, for CutTime, s, and the revs it shows then.</summary>
        const float LimitRpm = 0.999f, CutTime = 0.1f, CutRpm = 0.93f;

        readonly GearboxHook hook = new GearboxHook();
        readonly GearSelector selector = new GearSelector();
        readonly RevMatch revMatch = new RevMatch();
        /// <summary>Gearbox's offset in a car, the same in every car; -1 until found.</summary>
        int gearboxAt = -1;
        int searches;
        /// <summary>How the gearbox was found, or why not, for the Debug menu.</summary>
        string gearboxReport = "not searched";
        /// <summary>Each forward gear's top speed in the last car, m/s, for the Debug menu.</summary>
        float[] topSpeeds = Array.Empty<float>();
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
        /// <summary>Revs are rising for a downshift.</summary>
        public bool Matching => revMatch.Active;
        /// <summary>Most engine braking from a gear too low for the speed, m/s².</summary>
        public float MaxEngineBraking = 0.5f * Gravity;
        /// <summary>This frame's engine braking, m/s², and the gear's top speed, m/s; 0 when not known.</summary>
        public float EngineBrake { get; private set; }
        public float GearTop { get; private set; }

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
            MaxEngineBraking = Math.Max(0f, Math.Min(2f, ini.GetValue("Transmission", "EngineBraking", 0.5f))) * Gravity;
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
            EngineBrake = GearTop = 0f;
            if (!driving || !hook.Active)
            {
                HoldStill(null, StillPedal.None);
                Gear = -1;
                cut = 0f;
                revMatch.Stop();
                selector.Reset();
                return;
            }
            if (vehicle.Handle != car)
            {
                car = vehicle.Handle;
                searches = 0;
                topSpeeds = Array.Empty<float>();
                revMatch.Stop();
                selector.Reset();
            }
            FindGearbox(vehicle);
            int before = selector.Gear;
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
                vehicle.Clutch = StartMatch(vehicle, before, Gear) ? MatchedDipClutch : DipClutch;
            }
            BrakeOverSpeed(vehicle);
            float rpm = revMatch.Update(Game.LastFrameTime);
            if (float.IsNaN(rpm))
            {
                LimitRevs(vehicle);
            }
            else
            {
                vehicle.CurrentRPM = rpm;
            }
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

        /// <summary>Searches a car's memory for the gearbox, in its first frames, until it's found in any car.</summary>
        void FindGearbox(Vehicle vehicle)
        {
            if (gearboxAt >= 0 || searches >= SearchFrames)
            {
                return;
            }
            searches++;
            // Before this frame's writes, so the copy and the script hook's values agree.
            int next = vehicle.NextGear, top = vehicle.HighGear;
            float clutch = vehicle.Clutch;
            int hookAt = ScriptHookGearboxOffset();
            int length = Math.Max(GearboxLayout.SearchLength, hookAt + GearboxLayout.ClutchAt + 4);
            byte[] memory = Memory.TryRead(vehicle.MemoryAddress, length);
            if (memory == null)
            {
                gearboxReport = "car not readable";
                return;
            }
            string problem = hookAt < 0 ? "script hook's offset not found" : GearboxLayout.Problem(memory, hookAt, next, top, clutch);
            if (problem == null)
            {
                gearboxAt = hookAt;
                gearboxReport = $"at +{hookAt:X}, the script hook's";
                return;
            }
            gearboxAt = GearboxLayout.Find(memory, next, top, clutch);
            gearboxReport = gearboxAt >= 0 ? $"at +{gearboxAt:X}, searched; at the script hook's +{hookAt:X}: {problem}"
                : $"not found; at the script hook's +{hookAt:X}: {problem}";
        }

        /// <summary>The script hook's offset of the gearbox in a car, which it calls the engine; -1 when it can't be read.</summary>
        static int ScriptHookGearboxOffset()
        {
            try
            {
                Type vehicle = Type.GetType("SHVDN.NativeMemory+Vehicle, ScriptHookVDotNet", false);
                object offset = vehicle?.GetProperty("CVehicleEngineOffset", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                return offset is int at ? at : -1;
            }
            catch (TargetInvocationException)
            {
                return -1;
            }
            catch (FileLoadException)
            {
                return -1;
            }
        }

        /// <summary>Starts rev-matching for a downshift between forward gears; false for other shifts, or with no ratios.</summary>
        bool StartMatch(Vehicle vehicle, int from, int to)
        {
            if (gearboxAt < 0 || from <= to || to < 1)
            {
                return false;
            }
            byte[] gearbox = Memory.TryRead(vehicle.MemoryAddress + gearboxAt, GearboxLayout.RatiosAt + 4 * (from + 1));
            return gearbox != null && revMatch.Start(vehicle.CurrentRPM, GearboxLayout.Ratio(gearbox, from), GearboxLayout.Ratio(gearbox, to));
        }

        /// <summary>Slows the car in a gear too low for its speed, going forward on the ground with its revs at the top.</summary>
        void BrakeOverSpeed(Vehicle vehicle)
        {
            byte[] gearbox = gearboxAt < 0 ? null : Memory.TryRead(vehicle.MemoryAddress + gearboxAt, GearboxLayout.Length);
            if (gearbox == null)
            {
                return;
            }
            int top = Math.Min(vehicle.HighGear, (GearboxLayout.DriveSpeedAt - GearboxLayout.RatiosAt) / 4 - 1);
            topSpeeds = new float[Math.Max(0, top)];
            for (int gear = 1; gear <= top; gear++)
            {
                topSpeeds[gear - 1] = GearboxLayout.TopSpeed(gearbox, gear);
            }
            GearTop = Gear >= 1 && Gear <= top ? topSpeeds[Gear - 1] : 0f;
            Vector3 forward = vehicle.ForwardVector;
            float speed = Vector3.Dot(vehicle.Velocity, forward);
            if (vehicle.IsInAir || vehicle.CurrentRPM < BrakeRpm)
            {
                return;
            }
            EngineBrake = EngineBraking.Decel(speed, GearTop, vehicle.Clutch, MaxEngineBraking);
            if (EngineBrake > 0f)
            {
                vehicle.Velocity -= forward * Math.Min(speed, EngineBrake * Game.LastFrameTime);
            }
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
            hook.Restore();
            HoldStill(null, StillPedal.None);
        }

        /// <summary>Gearbox code state, for the Debug menu.</summary>
        public string Report() => OtherFound ? "Manual Transmission (Gears.asi) found"
            : "shift hold " + hook.Report() + "~n~gearbox " + gearboxReport
                + (topSpeeds.Length > 0 ? "~n~top speeds " + string.Join(" ", topSpeeds.Select(v => (v * 3.6f).ToString("F0", CultureInfo.InvariantCulture))) + " km/h" : "");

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
