using System;
using System.Globalization;
using System.Drawing;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using T = DriftPhysics.GaugeTextures;

namespace DriftPhysics
{
    /// <summary>Corner or edge the gauge's position is measured from.</summary>
    enum GaugeAnchor { BottomRight, BottomCenter, BottomLeft, TopRight, TopLeft }

    /// <summary>Whether driftgauge.ytd is installed: Unknown until it loads or the probe gives up.</summary>
    enum GaugeTexturesState { Unknown, Installed, Missing }

    /// <summary>
    /// Gauge overlay: round tachometer with speed and gear, a nitro ring, and a car health arc, after NFS Heat's layout.
    /// Drawn from driftgauge.ytd; build_gauge_textures.py draws the textures and GaugeTextures.cs places them. Sizes
    /// are in pixels of a 720-high screen at scale 1, from the gauge's center.
    /// </summary>
    sealed class Gauge
    {
        // Dial: 0 to 10, clockwise from SweepStart to SweepEnd.
        const float SweepStart = -135f, SweepEnd = 135f;

        // HealthTrack: the missing health's red track.
        const int RpmGlowAlpha = 115, NitroGlowAlpha = 204, NitroFiringGlowAlpha = 255, HealthGlowAlpha = 64, HealthTrackAlpha = 115;
        /// <summary>Nitro bottle's alpha: slightly see-through.</summary>
        const int BottleAlpha = 225;
        /// <summary>With nitro charges: each bottle's size against the one bottle, and the space between them, pixels.</summary>
        const float ChargeBottleScale = 0.7f, ChargeBottleSpace = 3.5f;
        /// <summary>Blue glow behind the speed while nitro fires, pixels.</summary>
        const float SpeedGlowWidth = 84f, SpeedGlowHeight = 44f;

        // Timing, seconds.
        const float FadeTime = 0.3f, RpmDamping = 0.05f, FlashTime = 0.25f, GlowTime = 0.15f, GlowPulseHz = 4f;
        /// <summary>While nitro fires, the ring flashes on and off this often, this much white when on.</summary>
        const float FiringFlashHz = 10f, FiringFlash = 0.5f;
        const float TrailHold = 0.3f, TrailDamping = 0.15f;

        // Sway: the gauge on a spring, pushed by the car's acceleration. Pixels per g sideways and up and down, the
        // largest acceleration counted, the largest distance, the spring's frequency and damping ratio, the
        // acceleration's smoothing, and the longest spring step, seconds.
        const float SwayLateral = 4f, SwayLongitudinal = 2f, SwayMaxG = 1.5f, SwayMax = 8f;
        const float SwayHz = 3f, SwayDamping = 0.4f, SwayAccelSmoothing = 0.04f, SwayStep = 1f / 120f;
        const float G = 9.81f;
        /// <summary>How long to wait for driftgauge.ytd to load before taking it as not installed.</summary>
        const int MissingAfterMs = 5000;

        // SET_SCRIPT_GFX_DRAW_ORDER layers: before the HUD, so street names and help text draw over the gauge, and the
        // default, after the HUD.
        const int DrawOrderBeforeHud = 1, DrawOrderDefault = 4;

        static readonly Color White = Color.FromArgb(255, 255, 255, 255);
        static readonly Color TextColor = Color.FromArgb(255, 250, 250, 250);
        static readonly Color Red = Color.FromArgb(255, 235, 45, 45);
        static readonly Color Blue = Color.FromArgb(255, 55, 160, 248);
        static readonly Color BlueFiring = Color.FromArgb(255, 95, 185, 255);
        static readonly Color SpeedGlow = Color.FromArgb(180, 60, 150, 255);
        /// <summary>Empty part of the nitro bottle.</summary>
        static readonly Color Navy = Color.FromArgb(255, 20, 50, 110);

        // Rev beep: fade-out when it stops, seconds; hysteresis below the threshold RPM; after sounding SustainDelay s,
        // the volume falls to the sustain fraction over SustainFade s.
        const float BeepFadeOut = 0.02f, BeepHysteresis = 0.03f, SustainDelay = 1f, SustainFade = 2f;
        /// <summary>Throttle input that counts as the accelerator held, 0 to 1.</summary>
        const float BeepThrottle = 0.1f;

        readonly HudDraw hud = new HudDraw();
        readonly ScriptAudio audio;
        SoundClip beep;
        SoundVoice beepVoice;
        int beepGear;
        float beepTime;
        bool requested;
        int requestTime, vehicle, swayVehicle;

        /// <summary>Whether driftgauge.ytd is installed; Probe finds out.</summary>
        public GaugeTexturesState Textures { get; private set; }
        /// <summary>The gauge shows a car this frame, faded in or not; set by Update.</summary>
        public bool Showing { get; private set; }
        /// <summary>The gauge drew this frame; set by Update.</summary>
        public bool Drawn { get; private set; }
        /// <summary>Where it drew last, as shares of the screen.</summary>
        public RectangleF Area { get; private set; }
        float visibility, time;

        // Last shown values, kept for the fade-out.
        float rpm, speed, nitro, nitroBurn, nitroRefill, health = 1f, trail = 1f, trailHold, flash, bottleFlash, glow, firingTime;
        int gear, charges, nitroReady, wasReady, flashBottle;
        bool hasNitro, firing, wasFull;

        // Sway: last velocity, smoothed acceleration in g along the car's right and forward, and the spring's state.
        Vector3 lastVelocity;
        float accelRight, accelForward;
        PointF sway, swaySpeed;

        public Gauge(ScriptAudio audio)
        {
            this.audio = audio;
        }

        /// <summary>Measures and draws the gauge for this frame.</summary>
        public void Update(VehicleState s, bool hasCar, Config config, Nitro nitroModule)
        {
            float dt = Game.LastFrameTime;
            time += dt;
            bool show = hasCar && s.Vehicle.Driver == Game.Player.Character && !IsHudHidden();
            Showing = show && Textures == GaugeTexturesState.Installed;
            Drawn = false;
            if (show)
            {
                Measure(s, dt, nitroModule);
                Sway(s, dt, config);
            }
            visibility = Approach(visibility, show ? 1f : 0f, dt / FadeTime);
            if (visibility <= 0f)
            {
                return;
            }
            if (Textures != GaugeTexturesState.Installed || !HudDraw.IsLoaded())
            {
                return;
            }
            // The draw order is shared by every SHVDN script, the menu included, so it's put back right after.
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_ORDER, DrawOrderBeforeHud);
            Draw(config);
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_ORDER, DrawOrderDefault);
            Drawn = true;
        }

        /// <summary>
        /// Rev beep, a looped buzzer while RPM is at GaugeRevBeepRpm or above in a forward gear with the accelerator
        /// held, while the gauge shows, or with GaugeRevBeepAlways. Call every frame; showing is false when the gauge isn't
        /// the overlay.
        /// </summary>
        public void RevBeep(VehicleState s, bool showing, Config config)
        {
            bool on = config.GaugeRevBeep && (showing || config.GaugeRevBeepAlways) && s.Vehicle != null && s.Gear >= 1 && s.ThrottleInput >= BeepThrottle;
            if (beepVoice != null && (!on || s.Gear != beepGear || s.Rpm < config.GaugeRevBeepRpm - BeepHysteresis || !beepVoice.Playing))
            {
                audio.Stop(beepVoice, BeepFadeOut);
                beepVoice = null;
            }
            else if (beepVoice == null && on && s.Rpm >= config.GaugeRevBeepRpm)
            {
                beep = beep ?? audio.Load("rev_beep");
                beepVoice = audio.Play(beep, true, config.GaugeRevBeepVolume);
                beepGear = s.Gear;
                beepTime = 0f;
            }
            if (beepVoice != null)
            {
                beepTime += Game.LastFrameTime;
                float sustain = MathUtil.Ramp(beepTime, SustainDelay, SustainDelay + SustainFade, 1f, config.GaugeRevBeepSustain);
                audio.SetVolume(beepVoice, config.GaugeRevBeepVolume * sustain);
            }
        }

        /// <summary>
        /// Requests driftgauge.ytd, and finds out whether it's installed: a missing dictionary never loads. Keeps it
        /// loaded when it is. Call every frame.
        /// </summary>
        public void Probe()
        {
            if (Textures != GaugeTexturesState.Unknown)
            {
                return;
            }
            if (!requested)
            {
                requested = true;
                requestTime = Game.GameTime;
                HudDraw.Request();
            }
            if (HudDraw.IsLoaded())
            {
                Textures = GaugeTexturesState.Installed;
            }
            else if (Game.GameTime - requestTime > MissingAfterMs)
            {
                Textures = GaugeTexturesState.Missing;
                HudDraw.Release();
                requested = false;
            }
        }

        public void Release()
        {
            if (requested)
            {
                HudDraw.Release();
                requested = false;
            }
        }

        static bool IsHudHidden()
        {
            return Function.Call<bool>(Hash.IS_HUD_HIDDEN) || Function.Call<bool>(Hash.IS_PAUSE_MENU_ACTIVE)
                || Function.Call<bool>(Hash.IS_CUTSCENE_PLAYING) || Function.Call<bool>(Hash.IS_PLAYER_SWITCH_IN_PROGRESS)
                || Function.Call<bool>(Hash.IS_SCREEN_FADED_OUT);
        }

        void Measure(VehicleState s, float dt, Nitro module)
        {
            Vehicle v = s.Vehicle;
            float h = Clamp01(Math.Min(v.BodyHealth, v.EngineHealth) / 1000f);
            bool newCar = v.Handle != vehicle || visibility <= 0f;
            hasNitro = module.Vehicle == v;
            float ring = hasNitro ? module.Ring : 0f;
            bool full = ring >= 0.999f;
            int ready = hasNitro ? module.Ready : 0;
            bool nowFiring = hasNitro && module.Firing;
            if (newCar)
            {
                vehicle = v.Handle;
                rpm = s.Rpm;
                health = trail = h;
                trailHold = 0f;
                flash = bottleFlash = glow = 0f;
                wasFull = full;
                wasReady = ready;
                firing = nowFiring;
            }

            rpm += (s.Rpm - rpm) * (1f - (float)Math.Exp(-dt / RpmDamping));
            speed = s.Speed;
            gear = s.Gear;

            // Nitro: a white flash of the ring when it fills or a charge refills, and of the bottle that filled: the one
            // bottle when the tank fills, or the charge's. Repeated flashes while it fires.
            charges = hasNitro ? module.Charges : 0;
            bool ringFilled = hasNitro && full && !wasFull && !nowFiring;
            bool chargeFilled = hasNitro && ready > wasReady;
            if (ringFilled || chargeFilled)
            {
                flash = 1f;
            }
            if (charges == 0 ? ringFilled : chargeFilled)
            {
                bottleFlash = 1f;
                flashBottle = ready - 1;
            }
            firingTime = nowFiring && !firing ? 0f : firingTime + dt;
            firing = nowFiring;
            wasFull = full;
            wasReady = ready;
            nitro = ring;
            nitroReady = ready;
            nitroBurn = hasNitro ? module.Burn : 0f;
            nitroRefill = hasNitro ? module.Refill : 0f;
            flash = Math.Max(0f, flash - dt / FlashTime);
            bottleFlash = Math.Max(0f, bottleFlash - dt / FlashTime);
            glow = Approach(glow, firing ? 1f : 0f, dt / GlowTime);

            // Health: the lost part stays as a trail, then shrinks to the new level.
            if (h < health)
            {
                trailHold = TrailHold;
            }
            health = h;
            if (trail < health)
            {
                trail = health;
            }
            else if (trailHold > 0f)
            {
                trailHold -= dt;
            }
            else
            {
                trail += (health - trail) * (1f - (float)Math.Exp(-dt / TrailDamping));
            }
        }

        /// <summary>Moves the gauge on a lightly damped spring toward an offset opposite the car's acceleration.</summary>
        void Sway(VehicleState s, float dt, Config config)
        {
            Vehicle v = s.Vehicle;
            Vector3 velocity = v.Velocity;
            // Also after the gauge was hidden, when the last velocity is old.
            bool reset = !config.GaugeSway || v.Handle != swayVehicle || visibility <= 0f;
            swayVehicle = v.Handle;
            if (reset || dt <= 0f)
            {
                if (reset)
                {
                    accelRight = accelForward = 0f;
                    sway = swaySpeed = PointF.Empty;
                }
                lastVelocity = velocity;
                return;
            }

            // Acceleration from the change in velocity, without gravity, along the car's right and forward; none in the air.
            Vector3 accel = (velocity - lastVelocity) / dt;
            lastVelocity = velocity;
            float right = 0f, forward = 0f;
            if (!s.InAir)
            {
                right = Clamp(Vector3.Dot(accel, v.RightVector) / G, SwayMaxG);
                forward = Clamp(Vector3.Dot(accel, v.ForwardVector) / G, SwayMaxG);
            }
            float k = 1f - (float)Math.Exp(-dt / SwayAccelSmoothing);
            accelRight += (right - accelRight) * k;
            accelForward += (forward - accelForward) * k;

            // Cornering right pushes it left; speeding up pushes it down.
            float amount = config.GaugeSwayAmount;
            float tx = -accelRight * SwayLateral * amount, ty = accelForward * SwayLongitudinal * amount;
            float w = 2f * (float)Math.PI * SwayHz;
            for (float left = dt; left > 0f; left -= SwayStep)
            {
                float h = Math.Min(left, SwayStep);
                swaySpeed.X += (w * w * (tx - sway.X) - 2f * SwayDamping * w * swaySpeed.X) * h;
                swaySpeed.Y += (w * w * (ty - sway.Y) - 2f * SwayDamping * w * swaySpeed.Y) * h;
                sway.X += swaySpeed.X * h;
                sway.Y += swaySpeed.Y * h;
            }
            float max = SwayMax * amount, length = (float)Math.Sqrt(sway.X * sway.X + sway.Y * sway.Y);
            if (length > max)
            {
                sway.X *= max / length;
                sway.Y *= max / length;
            }
        }

        static float Clamp(float x, float limit) => Math.Max(-limit, Math.Min(limit, x));

        PointF Center(Config config)
        {
            float w = hud.Width, h = HudDraw.Height;
            switch (config.GaugeAnchor)
            {
                case GaugeAnchor.BottomCenter: return new PointF(w / 2f + config.GaugeX, h - config.GaugeY);
                case GaugeAnchor.BottomLeft: return new PointF(config.GaugeX, h - config.GaugeY);
                case GaugeAnchor.TopRight: return new PointF(w - config.GaugeX, config.GaugeY);
                case GaugeAnchor.TopLeft: return new PointF(config.GaugeX, config.GaugeY);
                default: return new PointF(w - config.GaugeX, h - config.GaugeY);
            }
        }

        static float Angle(float dial) => SweepStart + (SweepEnd - SweepStart) * dial / 10f;

        static int FrameOf(float fraction) => (int)Math.Round(Clamp01(fraction) * (T.Frames - 1));

        void Draw(Config config)
        {
            hud.BeginFrame();
            hud.Alpha = visibility;
            PointF c = Center(config);
            float k = config.GaugeScale, cx = c.X + sway.X * k, cy = c.Y + sway.Y * k;
            // The health arc's glow reaches farthest.
            Area = HudAreas.Around(cx, cy, T.HealthGlowHalf * k, hud.Width, HudDraw.Height);
            float dial = GaugeDial.Of(rpm);
            float dv = Angle(dial);

            // Face: tracks, ticks, numbers, red zone, label, and shade.
            hud.Sprite("face", cx, cy, 2f * T.FaceHalf * k, 2f * T.FaceHalf * k, White);

            // Health arc: white for what's left, with a glow, red for the trail, and dim red for the rest.
            float hv = T.HealthStart + (T.HealthEnd - T.HealthStart) * health;
            float tv = T.HealthStart + (T.HealthEnd - T.HealthStart) * trail;
            hud.Frame("health_glow", FrameOf(health), cx, cy, T.HealthGlowHalf, k, WithAlpha(White, HealthGlowAlpha));
            hud.Arc(cx, cy, T.HealthRadius * k, T.HealthWidth * k, tv, T.HealthEnd, WithAlpha(Red, HealthTrackAlpha));
            hud.Arc(cx, cy, T.HealthRadius * k, T.HealthWidth * k, T.HealthStart, hv, White);
            hud.Arc(cx, cy, T.HealthRadius * k, T.HealthWidth * k, hv, tv, Red);

            // Nitro ring, split at the face's gaps, with a glow that brightens while firing.
            float strobe = firing && firingTime * FiringFlashHz % 1f < 0.5f ? FiringFlash : 0f;
            Color nitroColor = Lerp(firing ? BlueFiring : Blue, Color.White, Math.Max(flash, strobe));
            if (hasNitro)
            {
                int glowAlpha = firing ? NitroFiringGlowAlpha : (int)Math.Min(255f, NitroGlowAlpha + 51f * flash);
                hud.Frame("nitro_glow", FrameOf(nitro), cx, cy, T.NitroGlowHalf, k, WithAlpha(nitroColor, glowAlpha));
                float nv = Angle(Clamp01(nitro) * 10f);
                float start = SweepStart;
                for (int i = 1; i <= 10 && start < nv; i++)
                {
                    float gap = Angle(i);
                    float end = i < 10 ? Math.Min(nv, gap - T.NitroGap / 2f) : nv;
                    hud.Arc(cx, cy, T.NitroRadius * k, T.NitroWidth * k, start, end, nitroColor);
                    start = gap + T.NitroGap / 2f;
                }
            }

            // Tachometer: glow and inner light, then the line, to the needle.
            hud.Frame("rpm_glow", FrameOf(dial / T.Redline), cx, cy, T.RpmGlowHalf, k, WithAlpha(White, RpmGlowAlpha));
            hud.Arc(cx, cy, T.TachRadius * k, T.TachWidth * k, SweepStart, dv, White);

            // Needle: one texture, turned to the RPM.
            PointF n = HudDraw.Polar(cx, cy, (T.NeedleInner + T.NeedleOuter) / 2f * k, dv);
            hud.Sprite("needle", n.X, n.Y, T.NeedleWidth * k, (T.NeedleOuter - T.NeedleInner) * k, White, dv);

            hud.Text("RPM", cx, cy + T.LabelY * k, T.LabelCap * k, TextColor);
            hud.Text("x1000", cx, cy + T.SubY * k, T.SubCap * k, TextColor);

            // Center: speed with a blue glow while nitro fires, unit, and gear.
            if (glow > 0f)
            {
                float pulse = 0.75f + 0.25f * (float)Math.Sin(2.0 * Math.PI * GlowPulseHz * time);
                hud.Sprite("blob", cx, cy + T.SpeedY * k, SpeedGlowWidth * k, SpeedGlowHeight * k,
                    WithAlpha(SpeedGlow, (int)(SpeedGlow.A * glow * pulse)));
            }
            bool mph = config.SpeedMph;
            hud.Text(((int)Math.Round(speed * (mph ? 2.23694f : 3.6f))).ToString(CultureInfo.InvariantCulture), cx, cy + T.SpeedY * k, T.SpeedCap * k, TextColor);
            hud.Text(mph ? "mph" : "km/h", cx, cy + T.UnitY * k, T.WordCap * k, TextColor);
            hud.Text(gear == 0 ? "R" : gear.ToString(CultureInfo.InvariantCulture), cx, cy + T.GearY * k, T.GearCap * k, TextColor);

            if (hasNitro)
            {
                // Bottle: dark navy, filled from the bottom to the nitro level; with charges, a smaller bottle for each.
                float by = cy + T.BottleY * k, bw = T.BottleWidth * k, bh = T.BottleHeight * k;
                Color empty = WithAlpha(Navy, BottleAlpha);
                if (charges > 0)
                {
                    // Only the burning bottle flashes while firing.
                    NitroBottles.Row(hud, cx, by + bh / 2f, bw * ChargeBottleScale, bh * ChargeBottleScale, ChargeBottleSpace * k,
                        charges, nitroReady, nitroBurn, nitroRefill, empty, WithAlpha(Blue, BottleAlpha), flashBottle,
                        WithAlpha(Lerp(Blue, Color.White, bottleFlash), BottleAlpha),
                        WithAlpha(Lerp(BlueFiring, Color.White, strobe), BottleAlpha));
                }
                else
                {
                    Color baseColor = firing ? BlueFiring : Blue;
                    NitroBottles.Draw(hud, cx, by, bw, bh, nitro, empty,
                        WithAlpha(Lerp(baseColor, Color.White, Math.Max(bottleFlash, strobe)), BottleAlpha));
                }
            }
            PointF w = HudDraw.Polar(cx, cy, T.WrenchRadius * k, T.WrenchAngle);
            hud.Sprite("wrench", w.X, w.Y, T.WrenchSize * k, T.WrenchSize * k, health < 0.3f ? Red : White);
        }

        static Color WithAlpha(Color c, int alpha) => Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), c);

        static float Approach(float value, float target, float step)
        {
            return value < target ? Math.Min(target, value + step) : Math.Max(target, value - step);
        }

        static float Clamp01(float x) => x < 0f ? 0f : x > 1f ? 1f : x;

        static Color Lerp(Color a, Color b, float t)
        {
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }
    }
}
