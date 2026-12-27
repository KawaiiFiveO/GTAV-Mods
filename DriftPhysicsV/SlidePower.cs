using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;
using static DriftPhysics.MathUtil;

namespace DriftPhysics
{
    /// <summary>Slide power settings, from [SlidePower] with per-handling overrides in [Handling.NAME].</summary>
    sealed class SlidePowerSettings
    {
        public bool Enabled = true;
        public float AngleStart = 0f, AngleStartTorqueMod = 0f;
        public float AngleEnd = 15f, AngleEndTorqueMod = 2.5f;
        public float SpeedStart = 0.1f, SpeedStartTorqueMod = 1f;
        public float SpeedEnd = 35f;

        /// <summary>Reads [SlidePower], or with a prefix, the SlidePower.* keys of a handling section over fallback.</summary>
        public static SlidePowerSettings Read(IniFile ini, string section, string prefix, SlidePowerSettings fallback)
        {
            SlidePowerSettings d = fallback ?? new SlidePowerSettings();
            return new SlidePowerSettings
            {
                Enabled = ini.GetValue(section, prefix + "Enabled", d.Enabled),
                AngleStart = ini.GetValue(section, prefix + "AngleStart", d.AngleStart),
                AngleStartTorqueMod = ini.GetValue(section, prefix + "AngleStartTorqueMod", d.AngleStartTorqueMod),
                AngleEnd = ini.GetValue(section, prefix + "AngleEnd", d.AngleEnd),
                AngleEndTorqueMod = ini.GetValue(section, prefix + "AngleEndTorqueMod", d.AngleEndTorqueMod),
                SpeedStart = ini.GetValue(section, prefix + "SpeedStart", d.SpeedStart),
                SpeedStartTorqueMod = ini.GetValue(section, prefix + "SpeedStartTorqueMod", d.SpeedStartTorqueMod),
                SpeedEnd = ini.GetValue(section, prefix + "SpeedEnd", d.SpeedEnd),
            };
        }
    }

    /// <summary>One car's slide power for this frame.</summary>
    struct SlidePowerResult
    {
        /// <summary>Unsigned angle between heading and direction of travel, 0 to 180°.</summary>
        public float Angle;
        public float SpeedFactor, AngleFactor;
        /// <summary>1 + speed factor × angle factor while the angle is above AngleStart, else 1.</summary>
        public float Multiplier;
    }

    /// <summary>
    /// Torque multiplier from slide angle and speed, after InversePower 2.0.0, combined with the nitro multiplier into
    /// the one SET_VEHICLE_CHEAT_POWER_INCREASE call per car per frame.
    /// </summary>
    sealed class SlidePower
    {
        readonly Dictionary<string, SlidePowerSettings> perHandling = new Dictionary<string, SlidePowerSettings>();
        readonly Dictionary<string, SlidePowerSettings> perHandlingDrift = new Dictionary<string, SlidePowerSettings>();
        readonly Dictionary<IntPtr, string> npcHandlingNames = new Dictionary<IntPtr, string>();
        SlidePowerSettings global = new SlidePowerSettings(), globalDrift = new SlidePowerSettings();
        IniFile ini;
        int nextNpcScan;
        Vehicle[] npcs = Array.Empty<Vehicle>();

        /// <summary>In-game toggle; slide power is off while false, nitro still applies.</summary>
        public bool On = true;

        public bool Npcs;
        public float NpcRange = 100f;
        public float MaxTorqueMultiplier = 6f;
        /// <summary>Nitro module's multiplier and its [Nitro] InDrift; set by the script each frame.</summary>
        public float NitroInput = 1f;
        public bool NitroInDrift = true;

        public SlidePowerResult Player;
        /// <summary>Extra torque from slide power and the kick scales by ReferencePower ÷ fInitialDriveForce on cars above it.</summary>
        public float ReferencePower = 0.4f;
        /// <summary>The player's car's power scale this frame.</summary>
        public float PowerScale = 1f;
        public float Nitro = 1f, Total = 1f;
        /// <summary>Torque multiplier added by an Adaptive mode kick; set by the script each frame.</summary>
        public float Kick;
        /// <summary>Drift boost's torque, a floor for what slide power adds; set by the script each frame.</summary>
        public float DriftBoost;
        /// <summary>
        /// Whether Realistic power is on the player's car; its torque share, which multiplies the rest, its boost, and the
        /// degrees added to the slide angles; set by the script each frame.
        /// </summary>
        public bool Realistic;
        public float Power = 1f, Boost, SlideDeadZone;

        public void Load(IniFile ini)
        {
            this.ini = ini;
            global = SlidePowerSettings.Read(ini, "SlidePower", "", null);
            // Drift mode: Drift-prefixed keys over grip mode's, with more torque at higher speed by default.
            SlidePowerSettings driftDefaults = SlidePowerSettings.Read(ini, "SlidePower", "", null);
            driftDefaults.AngleEndTorqueMod = 3f;
            driftDefaults.SpeedEnd = 45f;
            globalDrift = SlidePowerSettings.Read(ini, "SlidePower", "Drift", driftDefaults);
            perHandling.Clear();
            perHandlingDrift.Clear();
            Npcs = ini.GetValue("SlidePower", "NPCs", false);
            NpcRange = ini.GetValue("SlidePower", "NPCRange", 100f);
            MaxTorqueMultiplier = ini.GetValue("SlidePower", "MaxTorqueMultiplier", 6f);
            ReferencePower = ini.GetValue("SlidePower", "ReferencePower", 0.4f);
        }

        /// <summary>ReferencePower ÷ the handling's fInitialDriveForce, at most 1.</summary>
        float ScaleFor(HandlingData h)
        {
            float force = h.InitialDriveForce;
            return ReferencePower > 0f && force > ReferencePower ? ReferencePower / force : 1f;
        }

        SlidePowerSettings For(string handlingName, bool drift = false)
        {
            Dictionary<string, SlidePowerSettings> cache = drift ? perHandlingDrift : perHandling;
            if (!cache.TryGetValue(handlingName, out SlidePowerSettings s))
            {
                s = SlidePowerSettings.Read(ini, "Handling." + handlingName, drift ? "SlidePower.Drift" : "SlidePower.", drift ? globalDrift : global);
                cache[handlingName] = s;
            }
            return s;
        }

        /// <summary>Applies slide power and nitro to the player's car; state must be measured this frame.</summary>
        public void UpdatePlayer(VehicleState state, bool hasCar)
        {
            Player = default;
            Nitro = 1f;
            Total = 1f;
            if (!hasCar || state.Vehicle.Driver != Game.Player.Character)
            {
                return;
            }

            Nitro = NitroInput;
            if (!NitroInDrift)
            {
                Nitro += (1f - Nitro) * state.DriftBlend;
            }
            SlidePowerSettings s = For(state.HandlingName), sd = For(state.HandlingName, true);
            float b = state.DriftBlend;
            PowerScale = ScaleFor(state.Handling);
            if (On && (s.Enabled || sd.Enabled))
            {
                // Grip and drift settings, blended by the drift blend.
                SlidePowerResult grip = s.Enabled ? Compute(s, state.LocalVelocity, SlideDeadZone) : new SlidePowerResult { Multiplier = 1f };
                SlidePowerResult drift = sd.Enabled ? Compute(sd, state.LocalVelocity, SlideDeadZone) : new SlidePowerResult { Multiplier = 1f };
                Player = b >= 0.5f ? drift : grip;
                Player.Multiplier = 1f + (grip.Multiplier - 1f + (drift.Multiplier - grip.Multiplier) * b) * PowerScale;
            }
            else
            {
                Player.Multiplier = 1f;
            }
            Total = Combine(Player.Multiplier);
            if (Total != 1f)
            {
                state.Vehicle.EngineTorqueMultiplier = Total;
            }
        }

        /// <summary>
        /// Torque multiplier from slide power's, already scaled by PowerScale, with nitro, the kick, drift boost, and Realistic
        /// power.
        /// </summary>
        internal float Combine(float slide) => Math.Min(MaxTorqueMultiplier,
            Power * (1f + (Nitro - 1f) + Math.Max(slide - 1f, DriftBoost * PowerScale) + Kick * PowerScale));

        /// <summary>Applies slide power to cars driven by NPCs within NpcRange of the player.</summary>
        public void UpdateNpcs(Vehicle playerCar)
        {
            if (!On || !Npcs)
            {
                return;
            }
            if (Game.GameTime >= nextNpcScan)
            {
                nextNpcScan = Game.GameTime + 500;
                npcs = World.GetNearbyVehicles(Game.Player.Character.Position, NpcRange, Array.Empty<Model>());
            }
            foreach (Vehicle v in npcs)
            {
                if (v == null || !v.Exists() || v == playerCar || !v.Model.IsCar || !v.IsEngineRunning)
                {
                    continue;
                }
                Ped driver = v.Driver;
                if (driver == null || !driver.Exists() || driver.IsPlayer)
                {
                    continue;
                }
                HandlingData h = v.HandlingData;
                if (!h.IsValid)
                {
                    continue;
                }
                if (!npcHandlingNames.TryGetValue(h.MemoryAddress, out string name))
                {
                    name = HandlingInfo.Name(v, h);
                    npcHandlingNames[h.MemoryAddress] = name;
                }
                SlidePowerSettings s = For(name);
                if (!s.Enabled)
                {
                    continue;
                }
                Vector3 local = Function.Call<Vector3>(Hash.GET_ENTITY_SPEED_VECTOR, v, true);
                SlidePowerResult r = Compute(s, local, 0f);
                if (r.Multiplier != 1f)
                {
                    v.EngineTorqueMultiplier = Math.Min(MaxTorqueMultiplier, 1f + (r.Multiplier - 1f) * ScaleFor(h));
                }
            }
        }

        /// <summary>One car's slide power; dead is degrees added to the settings' angles.</summary>
        internal static SlidePowerResult Compute(SlidePowerSettings s, Vector3 local, float dead)
        {
            var r = new SlidePowerResult { Multiplier = 1f };
            float speed = local.Length();
            float flat = (float)Math.Sqrt(local.X * local.X + local.Y * local.Y);
            r.Angle = flat < 0.1f ? 0f : (float)(Math.Atan2(Math.Abs(local.X), local.Y) * 180.0 / Math.PI);

            r.SpeedFactor = Clamp(Map(speed, s.SpeedStart, s.SpeedEnd, s.SpeedStartTorqueMod, 0f), 0f, s.SpeedStartTorqueMod);
            float angle = r.Angle - dead;
            r.AngleFactor = Clamp(Map(angle, s.AngleStart, s.AngleEnd, s.AngleStartTorqueMod, s.AngleEndTorqueMod),
                Math.Min(s.AngleStartTorqueMod, s.AngleEndTorqueMod), Math.Max(s.AngleStartTorqueMod, s.AngleEndTorqueMod));
            if (angle > s.AngleStart)
            {
                r.Multiplier = 1f + r.SpeedFactor * r.AngleFactor;
            }
            return r;
        }
    }
}
