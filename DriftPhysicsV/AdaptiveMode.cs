using System;
using GTA;

namespace DriftPhysics
{
    /// <summary>Adaptive mode settings, from [AdaptiveMode] with per-handling overrides in [Handling.NAME].</summary>
    sealed class AdaptiveModeSettings
    {
        /// <summary>Entries count from this speed, m/s.</summary>
        public float EntrySpeed = 8.3f;
        /// <summary>Slide angles, degrees, that start a drift: after braking, after a feint, under power, and in any case.</summary>
        public float BrakeSlide = 12f, FeintSlide = 15f, PowerSlide = 15f, AnySlide = 35f;
        /// <summary>How long braking, a feint, and a throttle stab, from below half throttle, count toward an entry, seconds.</summary>
        public float BrakeWindow = 0.8f, FeintWindow = 1f, PowerWindow = 1f;
        /// <summary>The drift ends below ExitSlide degrees for ExitTime seconds, or below ExitSpeed m/s.</summary>
        public float ExitSlide = 8f, ExitTime = 1f, ExitSpeed = 5.5f;
        /// <summary>Seconds to blend into drift settings and back to grip settings.</summary>
        public float BlendIn = 0.3f, BlendOut = 1f;
        /// <summary>
        /// The drift also ends with the throttle below LiftThrottle for LiftTime seconds, with no handbrake and not while
        /// steering at least TransferSteer against the slide; settings then blend back over LiftBlendOut seconds.
        /// </summary>
        public bool LiftExit = true;
        /// <summary>
        /// Armed: steering ArmSteer or more within BrakeWindow of braking, before a drift starts; the drift blend then
        /// moves toward ArmBlend.
        /// </summary>
        public float ArmSteer = 0.7f, ArmBlend = 0.5f;
        /// <summary>
        /// Kick, a clutch kick: the throttle rising from below half to above 0.8 within KickRise seconds, while steering
        /// KickSteer or more and not drifting, adds KickTorque to the torque multiplier and arms the entry for KickTime seconds.
        /// </summary>
        public bool Kick = true;
        public float KickRise = 0.3f, KickSteer = 0.7f, KickTorque = 1.5f, KickTime = 0.4f;
        public float LiftThrottle = 0.2f, LiftTime = 0.35f, TransferSteer = 0.3f, LiftBlendOut = 0.5f;

        public static AdaptiveModeSettings Read(ScriptSettings ini, string section, string prefix, AdaptiveModeSettings fallback)
        {
            AdaptiveModeSettings d = fallback ?? new AdaptiveModeSettings();
            return new AdaptiveModeSettings
            {
                EntrySpeed = ini.GetValue(section, prefix + "EntrySpeed", d.EntrySpeed),
                BrakeSlide = ini.GetValue(section, prefix + "BrakeSlide", d.BrakeSlide),
                FeintSlide = ini.GetValue(section, prefix + "FeintSlide", d.FeintSlide),
                PowerSlide = ini.GetValue(section, prefix + "PowerSlide", d.PowerSlide),
                AnySlide = ini.GetValue(section, prefix + "AnySlide", d.AnySlide),
                BrakeWindow = ini.GetValue(section, prefix + "BrakeWindow", d.BrakeWindow),
                FeintWindow = ini.GetValue(section, prefix + "FeintWindow", d.FeintWindow),
                PowerWindow = ini.GetValue(section, prefix + "PowerWindow", d.PowerWindow),
                ExitSlide = ini.GetValue(section, prefix + "ExitSlide", d.ExitSlide),
                ExitTime = ini.GetValue(section, prefix + "ExitTime", d.ExitTime),
                ExitSpeed = ini.GetValue(section, prefix + "ExitSpeed", d.ExitSpeed),
                BlendIn = ini.GetValue(section, prefix + "BlendIn", d.BlendIn),
                BlendOut = ini.GetValue(section, prefix + "BlendOut", d.BlendOut),
                LiftExit = ini.GetValue(section, prefix + "LiftExit", d.LiftExit),
                ArmSteer = ini.GetValue(section, prefix + "ArmSteer", d.ArmSteer),
                ArmBlend = ini.GetValue(section, prefix + "ArmBlend", d.ArmBlend),
                Kick = ini.GetValue(section, prefix + "Kick", d.Kick),
                KickRise = ini.GetValue(section, prefix + "KickRise", d.KickRise),
                KickSteer = ini.GetValue(section, prefix + "KickSteer", d.KickSteer),
                KickTorque = ini.GetValue(section, prefix + "KickTorque", d.KickTorque),
                KickTime = ini.GetValue(section, prefix + "KickTime", d.KickTime),
                LiftThrottle = ini.GetValue(section, prefix + "LiftThrottle", d.LiftThrottle),
                LiftTime = ini.GetValue(section, prefix + "LiftTime", d.LiftTime),
                TransferSteer = ini.GetValue(section, prefix + "TransferSteer", d.TransferSteer),
                LiftBlendOut = ini.GetValue(section, prefix + "LiftBlendOut", d.LiftBlendOut),
            };
        }
    }

    /// <summary>
    /// Adaptive mode: grip driving until the player enters a drift, by handbrake, braking, a feint, or a throttle stab, then drift
    /// settings until the slide ends. Gives the drift blend's target, 0 grip to 1 drift.
    /// </summary>
    sealed class AdaptiveMode
    {
        readonly PerHandling<AdaptiveModeSettings> settings = new PerHandling<AdaptiveModeSettings>("AdaptiveMode", AdaptiveModeSettings.Read);
        /// <summary>Game times, ms, of the last brake, feint, strong steering, and part throttle; long, so "never" stays far in the past.</summary>
        long lastBrakeTime = Never, lastFeintTime = Never, lastStrongSteerTime = Never, lastPartThrottleTime = Never;
        const long Never = -1000000000L;
        int lastStrongSteerSign, slideSign;
        float calmTime, liftTime;
        /// <summary>After a lift exit, until the throttle or handbrake is used again: no new drift starts.</summary>
        bool liftedOut;

        public bool Drifting;
        /// <summary>A drift entry is under way but no drift has started; see AdaptiveModeSettings.ArmSteer.</summary>
        public bool Armed;
        /// <summary>Torque multiplier added by a kick this frame; 0 without one.</summary>
        public float KickTorque;
        public bool Kicking => kickLeft > 0f;
        float kickLeft;
        bool throttleWasFull;
        /// <summary>The last drift ended by lifting off the throttle; settings blend back over LiftBlendOut.</summary>
        public bool LiftedOut => liftedOut;
        /// <summary>What started the current drift: handbrake, brake, feint, power, or slide.</summary>
        public string Trigger = "";

        public void Load(ScriptSettings ini)
        {
            settings.Load(ini);
        }

        public AdaptiveModeSettings For(string handlingName) => settings.For(handlingName);

        public void Reset()
        {
            Drifting = false;
            Armed = false;
            kickLeft = 0f;
            KickTorque = 0f;
            Trigger = "";
            calmTime = 0f;
            liftTime = 0f;
            liftedOut = false;
        }

        public void Update(VehicleState state, bool hasCar)
        {
            if (!hasCar)
            {
                Reset();
                return;
            }
            AdaptiveModeSettings s = settings.For(state.HandlingName);
            long now = Game.GameTime;
            float slide = Math.Abs(state.SlipAngle);

            if (state.BrakeInput > 0.5f)
            {
                lastBrakeTime = now;
            }
            // A kick: the throttle stabbed from below half to above 0.8 while steering hard, before a drift.
            bool full = state.ThrottleInput > 0.8f;
            if (s.Kick && full && !throttleWasFull && !Drifting && now - lastPartThrottleTime < s.KickRise * 1000f
                && Math.Abs(state.SteerInput) >= s.KickSteer && state.Speed >= s.EntrySpeed && state.Gear >= 1
                && state.LocalVelocity.Y > 0f && !state.InAir)
            {
                kickLeft = s.KickTime;
            }
            throttleWasFull = full;
            kickLeft = full ? Math.Max(0f, kickLeft - Game.LastFrameTime) : 0f;
            KickTorque = kickLeft > 0f ? s.KickTorque : 0f;
            if (state.ThrottleInput < 0.5f)
            {
                lastPartThrottleTime = now;
            }
            // A feint: strong steering one way, then strong steering the other way soon after.
            int sign = state.SteerInput > 0.5f ? 1 : state.SteerInput < -0.5f ? -1 : 0;
            if (sign != 0)
            {
                if (lastStrongSteerSign != 0 && sign != lastStrongSteerSign && now - lastStrongSteerTime < s.FeintWindow * 1000f)
                {
                    lastFeintTime = now;
                }
                lastStrongSteerSign = sign;
                lastStrongSteerTime = now;
            }

            if (liftedOut && (state.ThrottleInput >= s.LiftThrottle || state.HandbrakeInput))
            {
                liftedOut = false;
            }
            if (!Drifting)
            {
                Armed = false;
                if (liftedOut || state.Speed < s.EntrySpeed || state.LocalVelocity.Y <= 0f || state.InAir)
                {
                    return;
                }
                Armed = kickLeft > 0f || Math.Abs(state.SteerInput) >= s.ArmSteer && now - lastBrakeTime < s.BrakeWindow * 1000f;
                string trigger =
                    state.HandbrakeInput && Math.Abs(state.SteerInput) > 0.3f ? "handbrake"
                    : slide > s.BrakeSlide && now - lastBrakeTime < s.BrakeWindow * 1000f ? "brake"
                    : slide > s.FeintSlide && now - lastFeintTime < s.FeintWindow * 1000f ? "feint"
                    : slide > s.PowerSlide && state.ThrottleInput > 0.8f && now - lastPartThrottleTime < s.PowerWindow * 1000f ? "power"
                    : slide > s.AnySlide ? "slide"
                    : null;
                if (trigger != null)
                {
                    Drifting = true;
                    Armed = false;
                    Trigger = trigger;
                    calmTime = 0f;
                    liftTime = 0f;
                    slideSign = Math.Sign(state.SlipAngle);
                }
                return;
            }

            // The drift ends once the slide stays small, or the car slows down.
            float dt = Game.LastFrameTime;
            calmTime = slide < s.ExitSlide ? calmTime + dt : 0f;
            if (calmTime >= s.ExitTime || state.Speed < s.ExitSpeed || state.LocalVelocity.Y <= 0f)
            {
                Reset();
                return;
            }

            // Lifting off the throttle ends it too, to catch the car; not while steering against the slide, as for a
            // transfer, and the count restarts once the slide changes side.
            int sideNow = slide < 1f ? 0 : Math.Sign(state.SlipAngle);
            bool transfer = sideNow != 0 && state.SteerInput * sideNow <= -s.TransferSteer;
            if (sideNow != 0 && sideNow != slideSign)
            {
                slideSign = sideNow;
                liftTime = 0f;
            }
            bool lifted = s.LiftExit && state.ThrottleInput < s.LiftThrottle && !state.HandbrakeInput && !transfer;
            liftTime = lifted ? liftTime + dt : 0f;
            if (liftTime >= s.LiftTime)
            {
                Reset();
                liftedOut = true;
            }
        }
    }
}
