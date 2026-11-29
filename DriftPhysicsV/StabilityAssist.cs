using System;
using GTA;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>Stability assist settings, from [StabilityAssist] with per-handling overrides in [Handling.NAME].</summary>
    sealed class StabilityAssistSettings
    {
        public bool Enabled = true;
        /// <summary>Strength all the time, and extra strength × collision pulse; in reverse, both all the time.</summary>
        public float Base = 0f, Collision = 2.5f;
        /// <summary>Largest boost from sliding, and the speed in m/s where speed scaling reaches 1.</summary>
        public float MaxBoost = 0.35f, FullSpeed = 30f;
        /// <summary>Adds |sin pitch| to the boost, as NFSU2.</summary>
        public bool Pitch = true;

        public static StabilityAssistSettings Read(ScriptSettings ini, string section, string prefix, StabilityAssistSettings fallback)
        {
            StabilityAssistSettings d = fallback ?? new StabilityAssistSettings();
            return new StabilityAssistSettings
            {
                Enabled = ini.GetValue(section, prefix + "Enabled", d.Enabled),
                Base = ini.GetValue(section, prefix + "Base", d.Base),
                Collision = ini.GetValue(section, prefix + "Collision", d.Collision),
                MaxBoost = ini.GetValue(section, prefix + "MaxBoost", d.MaxBoost),
                FullSpeed = ini.GetValue(section, prefix + "FullSpeed", d.FullSpeed),
                Pitch = ini.GetValue(section, prefix + "Pitch", d.Pitch),
            };
        }
    }

    /// <summary>Grip balance settings, from [GripBalance] with per-handling overrides in [Handling.NAME].</summary>
    sealed class GripBalanceSettings
    {
        public bool Enabled = true;
        /// <summary>Understeer: front slip at FrontSlipFactor × peak-grip angle or more, and Margin degrees more than the rear.</summary>
        public float FrontSlipFactor = 0.9f, Margin = 8f;
        /// <summary>Largest extra front grip, as a fraction, and how fast it builds up and falls away, per second.</summary>
        public float MaxBoost = 0.25f, Rise = 0.5f, Fall = 1f;

        public static GripBalanceSettings Read(ScriptSettings ini, string section, string prefix, GripBalanceSettings fallback)
        {
            GripBalanceSettings d = fallback ?? new GripBalanceSettings();
            return new GripBalanceSettings
            {
                Enabled = ini.GetValue(section, prefix + "Enabled", d.Enabled),
                FrontSlipFactor = ini.GetValue(section, prefix + "FrontSlipFactor", d.FrontSlipFactor),
                Margin = ini.GetValue(section, prefix + "Margin", d.Margin),
                MaxBoost = ini.GetValue(section, prefix + "MaxBoost", d.MaxBoost),
                Rise = ini.GetValue(section, prefix + "Rise", d.Rise),
                Fall = ini.GetValue(section, prefix + "Fall", d.Fall),
            };
        }
    }

    /// <summary>Edge of grip settings, from [Edge] with per-handling overrides in [Handling.NAME].</summary>
    sealed class EdgeSettings
    {
        public bool Enabled = true;
        /// <summary>Acts moving forward, on the ground; fades in from none at MinSpeed to full at FullSpeed, m/s.</summary>
        public float MinSpeed = 6.9f, FullSpeed = 11f;
        /// <summary>Rear trim: rear grip falls by up to MaxTrim while the front tires are at their peak, building at TrimRise and falling at TrimFall per second.</summary>
        public float MaxTrim = 0.1f, TrimRise = 1f, TrimFall = 2f;
        /// <summary>Soft limit: from BandStart to BandEnd degrees of slide, rear grip rises by up to LimitBoost and yaw damping by up to LimitDamping, 1/s.</summary>
        public float BandStart = 8f, BandEnd = 14f, LimitBoost = 0.25f, LimitDamping = 10f;
        /// <summary>Countersteer latch angle, degrees, with grip settings.</summary>
        public float LatchAngle = 8f;

        public static EdgeSettings Read(ScriptSettings ini, string section, string prefix, EdgeSettings fallback)
        {
            EdgeSettings d = fallback ?? new EdgeSettings();
            return new EdgeSettings
            {
                Enabled = ini.GetValue(section, prefix + "Enabled", d.Enabled),
                MinSpeed = ini.GetValue(section, prefix + "MinSpeed", d.MinSpeed),
                FullSpeed = ini.GetValue(section, prefix + "FullSpeed", d.FullSpeed),
                MaxTrim = ini.GetValue(section, prefix + "MaxTrim", d.MaxTrim),
                TrimRise = ini.GetValue(section, prefix + "TrimRise", d.TrimRise),
                TrimFall = ini.GetValue(section, prefix + "TrimFall", d.TrimFall),
                BandStart = ini.GetValue(section, prefix + "BandStart", d.BandStart),
                BandEnd = ini.GetValue(section, prefix + "BandEnd", d.BandEnd),
                LimitBoost = ini.GetValue(section, prefix + "LimitBoost", d.LimitBoost),
                LimitDamping = ini.GetValue(section, prefix + "LimitDamping", d.LimitDamping),
                LatchAngle = ini.GetValue(section, prefix + "LatchAngle", d.LatchAngle),
            };
        }
    }

    /// <summary>The stability assist's work on the player's car this frame.</summary>
    struct StabilityAssistResult
    {
        public bool Active;
        /// <summary>Collision pulse, 0 to 1, and the factor on the handling's rear traction bias.</summary>
        public float Pulse, GripFactor;
        /// <summary>Grip balance: factor on the handling's front traction bias.</summary>
        public float FrontFactor;
        /// <summary>Edge of grip: rear trim factor, soft limit level 0 to 1, and its yaw damping rate, 1/s.</summary>
        public float EdgeTrim, EdgeLimit, EdgeDampRate;
        /// <summary>Edge of grip speed fade, 0 to 1.</summary>
        public float EdgeFade;
    }

    /// <summary>
    /// NFSU2's stability assist, in grip mode: rear grip rises with slide and speed, by up to MaxBoost, at a strength
    /// that is Base all the time and Collision for 2 s after hitting another car, and in reverse. Holding the
    /// handbrake fades it to half. Rear grip changes through the rear traction bias field of the player's handling.
    /// Also grip balance, a GTA-side addition: while the front tires slip at their peak-grip angle and well more than
    /// the rear, front grip rises, through the front traction bias field, up to MaxBoost.
    /// Writes rear and front grip in every mode: by the drift blend, rear grip moves toward the drift assist's and
    /// grip balance fades out.
    /// Also edge of grip, a GTA-side addition: rear grip trims while the front tires are at their peak, so the rear
    /// steps out, and a soft limit of rear grip and yaw damping holds the slide below BandEnd degrees.
    /// See references/nfsu2-physics.md, Stability assist.
    /// </summary>
    sealed class StabilityAssist
    {
        const int TractionBiasRearOffset = 0xB4, TractionBiasFrontOffset = 0xB0;

        readonly PerHandling<StabilityAssistSettings> settings =
            new PerHandling<StabilityAssistSettings>("StabilityAssist", StabilityAssistSettings.Read);
        readonly HandlingOverride rearGrip = new HandlingOverride(TractionBiasRearOffset);
        readonly PerHandling<GripBalanceSettings> balanceSettings =
            new PerHandling<GripBalanceSettings>("GripBalance", GripBalanceSettings.Read);
        readonly HandlingOverride frontGrip = new HandlingOverride(TractionBiasFrontOffset);
        readonly PerHandling<EdgeSettings> edgeSettings = new PerHandling<EdgeSettings>("Edge", EdgeSettings.Read);
        float edgeTrim;

        /// <summary>Edge of grip toggle.</summary>
        public bool EdgeOn = true;
        float frontBoost;
        int lastHitTime = int.MinValue;
        float handbrakeFade = 1f;

        public StabilityAssistResult Player;

        public void Load(ScriptSettings ini)
        {
            settings.Load(ini);
            balanceSettings.Load(ini);
            edgeSettings.Load(ini);
        }

        /// <summary>
        /// Writes rear and front grip for both modes. Rear grip blends the stability assist's factor toward the drift
        /// assist's (driftRear, or 0 when the drift assist sets none) by the drift blend; grip balance fades out with it.
        /// </summary>
        public void Update(VehicleState state, bool hasCar, float driftBlend, float driftRear, bool entryArmed)
        {
            Player = default;
            if (!hasCar || state.Vehicle.Driver != Game.Player.Character)
            {
                Restore();
                return;
            }
            StabilityAssistSettings s = settings.For(state.HandlingName);
            rearGrip.Track(state.Handling.MemoryAddress);
            frontGrip.Track(state.Handling.MemoryAddress);
            float gripShare = 1f - driftBlend;

            float stability = gripShare > 0f && s.Enabled ? StabilityFactor(state, s) : 1f;
            float drift = driftRear > 0f ? driftRear : 1f;
            float edge = gripShare > 0f ? EdgeFactor(state, gripShare, entryArmed) : 1f;
            float rear = stability * edge * gripShare + drift * driftBlend;
            Player.GripFactor = stability;
            if (rear == 1f)
            {
                rearGrip.Reset();
            }
            else
            {
                rearGrip.Set(rearGrip.Base * rear);
            }

            float front = 1f + BalanceBoost(state) * gripShare;
            Player.FrontFactor = front;
            if (front == 1f)
            {
                frontGrip.Reset();
            }
            else
            {
                frontGrip.Set(frontGrip.Base * front);
            }
        }

        /// <summary>Countersteer latch angle of edge of grip, degrees; 0 while edge of grip is off.</summary>
        public float EdgeLatchAngle(string handlingName)
        {
            EdgeSettings e = edgeSettings.For(handlingName);
            return EdgeOn && e.Enabled ? e.LatchAngle : 0f;
        }

        /// <summary>
        /// Edge of grip factor on rear grip; adds the soft limit's yaw damping, scaled by gripShare. None while an
        /// Adaptive mode entry is armed.
        /// </summary>
        float EdgeFactor(VehicleState state, float gripShare, bool entryArmed)
        {
            EdgeSettings e = edgeSettings.For(state.HandlingName);
            float dt = Game.LastFrameTime;
            if (!EdgeOn || !e.Enabled || entryArmed || state.LocalVelocity.Y <= 1f || state.InAir || state.Speed < e.MinSpeed)
            {
                edgeTrim = 0f;
                return 1f;
            }
            float fade = state.Speed >= e.FullSpeed ? 1f : MathUtil.Ramp(state.Speed, e.MinSpeed, e.FullSpeed, 0f, 1f);
            Player.EdgeFade = fade;
            GripBalanceSettings b = balanceSettings.For(state.HandlingName);
            float peak = state.Handling.TractionCurveLateral / MathUtil.Rad;
            bool atLimit = AxleSlip(state, VehicleState.LF, VehicleState.RF) >= b.FrontSlipFactor * peak;
            edgeTrim = atLimit ? Math.Min(1f, edgeTrim + e.TrimRise * dt) : Math.Max(0f, edgeTrim - e.TrimFall * dt);

            float slide = Math.Abs(state.SlipAngle);
            float level = MathUtil.Ramp(slide, e.BandStart, e.BandEnd, 0f, 1f);
            float trim = 1f - e.MaxTrim * edgeTrim * (1f - level) * fade;
            Player.EdgeTrim = trim;
            Player.EdgeLimit = level;
            // Slip and yaw rate share a sign while the nose turns further from the direction of travel.
            if (level > 0f && state.SlipAngle * state.YawRate > 0f)
            {
                float rate = gripShare * e.LimitDamping * level * fade;
                Player.EdgeDampRate = rate;
                float wz = state.LocalSpin.Z;
                state.SpinDelta += new Vector3(0f, 0f, wz * ((float)Math.Exp(-rate * dt) - 1f));
            }
            return trim * (1f + e.LimitBoost * level * fade);
        }

        /// <summary>NFSU2's stability assist factor on rear grip.</summary>
        float StabilityFactor(VehicleState state, StabilityAssistSettings s)
        {
            Vehicle v = state.Vehicle;
            if (v.HasCollided && TouchingCar(v))
            {
                lastHitTime = Game.GameTime;
            }
            // Collision pulse: rises 0 to 1 over 0.4 s, holds to 1 s, falls to 0 at 2 s.
            float t = (Game.GameTime - (long)lastHitTime) / 1000f;
            float pulse = t < 0f ? 0f : t < 0.4f ? t / 0.4f : t < 1f ? 1f : t < 2f ? 2f - t : 0f;
            bool reverse = state.Gear == 0;
            float strength = reverse ? s.Base + s.Collision : s.Base + s.Collision * pulse;

            // Slip angle counts as 0 below 1 m/s forward speed.
            float slipRad = state.LocalVelocity.Y < 1f ? 0f : Math.Abs(state.SlipAngle) * MathUtil.Rad;
            float boost = Math.Min(s.MaxBoost, strength * state.Speed / s.FullSpeed * slipRad);
            if (s.Pitch)
            {
                boost += Math.Abs(v.ForwardVector.Z);
            }

            // Holding the handbrake fades the boost to half at 20 per second; releasing restores it at 1 per second.
            float dt = Game.LastFrameTime;
            handbrakeFade = state.HandbrakeInput ? Math.Max(0.5f, handbrakeFade - 20f * dt) : Math.Min(1f, handbrakeFade + dt);
            if (state.HandbrakeInput && Math.Abs(state.SlipAngle) < 20f)
            {
                boost = 0f;
            }
            Player.Active = true;
            Player.Pulse = pulse;
            return 1f + boost * handbrakeFade;
        }

        /// <summary>Grip balance: front grip boost, rising while the front tires are at their peak and the rear has grip to spare.</summary>
        float BalanceBoost(VehicleState state)
        {
            GripBalanceSettings b = balanceSettings.For(state.HandlingName);
            float dt = Game.LastFrameTime;
            float peak = state.Handling.TractionCurveLateral / MathUtil.Rad;
            float front = AxleSlip(state, VehicleState.LF, VehicleState.RF);
            float rear = AxleSlip(state, VehicleState.LR, VehicleState.RR);
            bool understeer = b.Enabled && state.LocalVelocity.Y > 1f && !state.InAir
                && front >= b.FrontSlipFactor * peak && front - rear >= b.Margin;
            frontBoost = understeer ? Math.Min(b.MaxBoost, frontBoost + b.Rise * dt) : Math.Max(0f, frontBoost - b.Fall * dt);
            return frontBoost;
        }

        /// <summary>Mean slip angle of an axle's wheels on the ground, degrees.</summary>
        static float AxleSlip(VehicleState state, int a, int b)
        {
            float sum = 0f;
            int n = 0;
            foreach (int i in new[] { a, b })
            {
                WheelState w = state.Wheels[i];
                if (w.Exists && w.Contact)
                {
                    sum += Math.Abs(w.SlipAngle);
                    n++;
                }
            }
            return n == 0 ? 0f : sum / n;
        }

        public void Restore()
        {
            rearGrip.Restore();
            frontGrip.Restore();
            handbrakeFade = 1f;
            frontBoost = 0f;
        }

        /// <summary>True when the car touches another vehicle; checked only on frames with a collision.</summary>
        static bool TouchingCar(Vehicle v)
        {
            foreach (Vehicle other in World.GetNearbyVehicles(v.Position, 10f))
            {
                if (other != v && other.Exists() && v.IsTouching(other))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
