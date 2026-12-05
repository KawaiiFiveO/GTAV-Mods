using System;
using System.Collections.Generic;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;
using Control = GTA.Control;

namespace DriftPhysics
{
    /// <summary>Per-car nitro settings, from [Nitro] with Nitro.* overrides in [Handling.NAME].</summary>
    sealed class NitroSettings
    {
        /// <summary>The car has nitro; [Nitro] Enabled is the in-game switch instead, so the global value is always true.</summary>
        public bool Enabled = true;
        public float Boost = 0.5f, Tank = 6f;

        public static NitroSettings Read(IniFile ini, string section, string prefix, NitroSettings fallback)
        {
            NitroSettings d = fallback ?? new NitroSettings();
            return new NitroSettings
            {
                Enabled = prefix.Length == 0 || ini.GetValue(section, prefix + "Enabled", d.Enabled),
                Boost = Math.Max(0f, ini.GetValue(section, prefix + "Boost", d.Boost)),
                Tank = Math.Max(0.1f, ini.GetValue(section, prefix + "Tank", d.Tank)),
            };
        }
    }

    /// <summary>
    /// Nitro after NFSU2's: a tank in seconds of firing, boost as a fraction of engine torque. Recharges over time and
    /// from tricks: drifting, air time, and near misses with traffic. Each car keeps its own level. With Charges, the
    /// tank is split into that many charges, and each press of the Nitro key burns one whole charge.
    /// </summary>
    sealed class Nitro
    {
        const int PruneMs = 5000;
        /// <summary>Most charges, as many bottles as fit on the gauge.</summary>
        public const int MaxCharges = 4;
        /// <summary>Seconds the ring stays empty after a burn before it shows the next charge.</summary>
        const float RingReturnDelay = 0.2f;
        /// <summary>Margin for a level that is a whole number of charges.</summary>
        const float ChargeEpsilon = 1e-4f;

        readonly PerHandling<NitroSettings> settings = new PerHandling<NitroSettings>("Nitro", NitroSettings.Read);
        readonly Dictionary<int, CarLevel> levels = new Dictionary<int, CarLevel>();
        int nextPrune;
        bool wasHeld;
        CarLevel lastCar;

        /// <summary>Switch; [Nitro] Enabled.</summary>
        public bool On;
        /// <summary>Charges in a full tank, 1 to MaxCharges; 0 fires the tank while the key is held.</summary>
        public int Charges;
        public float EmptyCooldown = 2f, PassiveFill, PassiveDelay = 1f, TrickFill = 11f;
        public bool DriftTrick = true, AirTrick = true, NearMissTrick = true;
        public float NearMissTime = 1f;
        /// <summary>False ignores nitro in drift mode, as NFSU2's drift events have none.</summary>
        public bool InDrift = true;

        /// <summary>The player's land vehicle this frame, or null.</summary>
        public Vehicle Vehicle { get; private set; }
        /// <summary>Level of the player's vehicle, 0 to 1.</summary>
        public float Level { get; private set; }
        public bool Firing { get; private set; }
        /// <summary>Charges ready to fire; 0 without Charges.</summary>
        public int Ready { get; private set; }
        /// <summary>With Charges: what is left of the burning charge, 0 to 1, and the next charge's refill, 0 to 1.</summary>
        public float Burn { get; private set; }
        public float Refill { get; private set; }
        /// <summary>The nitro input this frame, from the player or HeldOverride.</summary>
        public bool Held { get; private set; }
        /// <summary>During a replay, the recorded input in place of the player's; null otherwise.</summary>
        public bool? HeldOverride;
        /// <summary>
        /// Nitro ring's fill, 0 to 1: the level; with Charges, what is left of the burning charge, full while a charge
        /// is ready, else the next charge's refill.
        /// </summary>
        public float Ring { get; private set; }
        /// <summary>1 + Boost while firing, else 1.</summary>
        public float Multiplier { get; private set; } = 1f;
        /// <summary>Last trick that recharged, for the Full overlay.</summary>
        public string LastTrick { get; private set; } = "";

        sealed class CarLevel
        {
            public int Model;
            public float Level = 1f, Cooldown, SinceFiring = float.MaxValue, NearMissLeft;
            /// <summary>With Charges: what is left of the burning charge, 0 to 1, and seconds left of the ring's delay.</summary>
            public float Burn, RingHold;
        }

        public void Load(IniFile ini)
        {
            settings.Load(ini);
            On = ini.GetValue("Nitro", "Enabled", false);
            Charges = Math.Max(0, Math.Min(MaxCharges, ini.GetValue("Nitro", "Charges", 0)));
            EmptyCooldown = Math.Max(0f, ini.GetValue("Nitro", "EmptyCooldown", 2f));
            PassiveFill = Math.Max(0f, ini.GetValue("Nitro", "PassiveFill", 0f));
            PassiveDelay = Math.Max(0f, ini.GetValue("Nitro", "PassiveDelay", 1f));
            TrickFill = Math.Max(0f, ini.GetValue("Nitro", "TrickFill", 11f));
            DriftTrick = ini.GetValue("Nitro", "Drift", true);
            AirTrick = ini.GetValue("Nitro", "AirTime", true);
            NearMissTrick = ini.GetValue("Nitro", "NearMiss", true);
            NearMissTime = Math.Max(0f, ini.GetValue("Nitro", "NearMissTime", 1f));
            InDrift = ini.GetValue("Nitro", "InDrift", true);
        }

        /// <summary>Settings of the vehicle's handling.</summary>
        public NitroSettings For(string handlingName) => settings.For(handlingName);

        /// <summary>The vehicle has nitro: nitro is on and its handling doesn't turn it off.</summary>
        public bool HasNitro(Vehicle v) => On && v != null && v.Exists() && IsLand(v) && For(NameOf(v)).Enabled;

        static string NameOf(Vehicle v)
        {
            HandlingData h = v.HandlingData;
            return h.IsValid ? HandlingInfo.Name(v, h) : "";
        }

        public static bool IsLand(Vehicle v)
        {
            Model m = v.Model;
            return (m.IsCar || m.IsBike || m.IsQuadBike) && !m.IsBicycle;
        }

        /// <summary>Fills the player's vehicle's tank.</summary>
        /// <summary>Sets the current vehicle's tank, 0 to 1, as at a replay's start.</summary>
        public void SetLevel(float level)
        {
            if (Vehicle != null && levels.TryGetValue(Vehicle.Handle, out CarLevel car))
            {
                car.Level = Math.Max(0f, Math.Min(1f, level));
                car.Cooldown = 0f;
                car.Burn = 0f;
                Level = car.Level;
            }
        }

        public void Fill()
        {
            if (Vehicle != null && levels.TryGetValue(Vehicle.Handle, out CarLevel car))
            {
                car.Level = 1f;
                car.Cooldown = 0f;
                Level = 1f;
                Ready = Charges;
            }
        }

        /// <summary>
        /// Fires, empties, and recharges the player's vehicle's tank. state is this frame's measurement of the
        /// player's car, when it has one; the detectors are updated before this.
        /// </summary>
        public void Update(VehicleState state, bool hasCar, DriftDetector drift, NearMissDetector nearMiss, AirDetector air, Config config)
        {
            Firing = false;
            Multiplier = 1f;
            Vehicle = null;
            Level = Ring = Burn = Refill = 0f;
            Ready = 0;
            Prune();
            bool held = HeldOverride ?? IsInputHeld(config);
            Held = held;
            bool pressed = held && !wasHeld;
            wasHeld = held;
            Ped player = Game.Player.Character;
            Vehicle v = player.CurrentVehicle;
            if (!On || v == null || !v.Exists() || v.Driver != player || !IsLand(v) || !player.IsSittingInVehicle(v))
            {
                EndBurn(null);
                return;
            }
            string handlingName = hasCar && state.Vehicle == v ? state.HandlingName : NameOf(v);
            NitroSettings s = For(handlingName);
            if (!s.Enabled)
            {
                EndBurn(null);
                return;
            }
            Vehicle = v;
            if (!levels.TryGetValue(v.Handle, out CarLevel car) || car.Model != v.Model.Hash)
            {
                // A car not driven this session starts full.
                car = new CarLevel { Model = v.Model.Hash };
                levels[v.Handle] = car;
            }
            EndBurn(car);

            float dt = Game.LastFrameTime;
            car.Cooldown = Math.Max(0f, car.Cooldown - dt);
            if (Charges > 0)
            {
                FireCharge(car, s, pressed, dt);
            }
            else
            {
                car.Burn = car.RingHold = 0f;
                if (held && car.Level > 0f && car.Cooldown <= 0f)
                {
                    car.Level -= dt / s.Tank;
                    car.SinceFiring = 0f;
                    if (car.Level <= 0f)
                    {
                        car.Level = 0f;
                        car.Cooldown = EmptyCooldown;
                    }
                    else
                    {
                        Firing = true;
                        Multiplier = 1f + s.Boost;
                    }
                }
            }

            string trick = Tricks(car, drift, nearMiss, air, dt);
            if (!Firing)
            {
                car.SinceFiring += dt;
                float rate = 0f;
                if (PassiveFill > 0f && car.SinceFiring >= PassiveDelay)
                {
                    rate += 1f / PassiveFill;
                }
                if (TrickFill > 0f && trick != null)
                {
                    rate += 1f / TrickFill;
                }
                car.Level = Math.Min(1f, car.Level + rate * dt);
            }
            if (trick != null)
            {
                LastTrick = trick;
            }
            Level = car.Level;
            if (Charges > 0)
            {
                Ready = ReadyCharges(car.Level);
                Burn = car.Burn;
                Refill = Math.Max(0f, Math.Min(1f, car.Level * Charges - Ready));
                Ring = car.Burn > 0f ? car.Burn : car.RingHold > 0f ? 0f : Ready > 0 ? 1f : Refill;
            }
            else
            {
                Ring = car.Level;
            }
        }

        int ReadyCharges(float level) => Math.Min(Charges, (int)Math.Floor(level * Charges + ChargeEpsilon));

        /// <summary>A press takes one ready charge from the level and burns it over Tank / Charges seconds.</summary>
        void FireCharge(CarLevel car, NitroSettings s, bool pressed, float dt)
        {
            car.RingHold = Math.Max(0f, car.RingHold - dt);
            int ready = ReadyCharges(car.Level);
            if (pressed && car.Burn <= 0f && ready > 0)
            {
                // In whole charges, keeping the next charge's refill.
                float refill = Math.Max(0f, car.Level * Charges - ready);
                car.Level = Math.Min(1f, (ready - 1 + refill) / Charges);
                car.Burn = 1f;
                car.RingHold = 0f;
            }
            if (car.Burn <= 0f)
            {
                return;
            }
            car.Burn -= dt * Charges / s.Tank;
            car.SinceFiring = 0f;
            if (car.Burn > 0f)
            {
                Firing = true;
                Multiplier = 1f + s.Boost;
            }
            else
            {
                // The ring stays empty a moment, then shows the next charge.
                car.Burn = 0f;
                if (ReadyCharges(car.Level) > 0)
                {
                    car.RingHold = RingReturnDelay;
                }
            }
        }

        /// <summary>Ends the burn of the car driven last frame when the player no longer drives it.</summary>
        void EndBurn(CarLevel current)
        {
            if (lastCar != null && lastCar != current)
            {
                lastCar.Burn = lastCar.RingHold = 0f;
            }
            lastCar = current;
        }

        /// <summary>The trick that recharges this frame, or null.</summary>
        string Tricks(CarLevel car, DriftDetector drift, NearMissDetector nearMiss, AirDetector air, float dt)
        {
            car.NearMissLeft = Math.Max(0f, car.NearMissLeft - dt);
            if (NearMissTrick && nearMiss.Count > 0)
            {
                car.NearMissLeft += NearMissTime;
            }

            if (DriftTrick && drift.Active)
            {
                return "drift";
            }
            if (AirTrick && air.Active)
            {
                return "air time";
            }
            if (car.NearMissLeft > 0f)
            {
                return "near miss";
            }
            return null;
        }

        /// <summary>The Nitro key, or every NitroPad button with a gamepad as last input.</summary>
        static bool IsInputHeld(Config config)
        {
            if (config.NitroKey != Keys.None && IsKeyHeld(config.NitroKey))
            {
                return true;
            }
            if (config.NitroPad.Length == 0 || Game.LastInputMethod != InputMethod.GamePad)
            {
                return false;
            }
            foreach (Control action in config.NitroPad)
            {
                if (!GameApi.IsControlHeld(action))
                {
                    return false;
                }
            }
            return true;
        }

        static bool IsKeyHeld(Keys key)
        {
            return Game.IsKeyPressed(key & Keys.KeyCode)
                && ((key & Keys.Control) == 0 || Game.IsKeyPressed(Keys.ControlKey))
                && ((key & Keys.Shift) == 0 || Game.IsKeyPressed(Keys.ShiftKey))
                && ((key & Keys.Alt) == 0 || Game.IsKeyPressed(Keys.Menu));
        }

        /// <summary>Drops levels of vehicles that no longer exist.</summary>
        void Prune()
        {
            if (Game.GameTime < nextPrune)
            {
                return;
            }
            nextPrune = Game.GameTime + PruneMs;
            var gone = new List<int>();
            foreach (int handle in levels.Keys)
            {
                if (!Function.Call<bool>(Hash.DOES_ENTITY_EXIST, handle))
                {
                    gone.Add(handle);
                }
            }
            foreach (int handle in gone)
            {
                levels.Remove(handle);
            }
        }
    }
}
