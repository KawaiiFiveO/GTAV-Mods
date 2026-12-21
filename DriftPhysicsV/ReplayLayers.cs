// Replay cars: layers of takes played by spawned cars, their effects during playback, and the sync overlay for recording
// against them. Milestone 7 of references/car-camera-plan.md.

using System;
using System.Globalization;
using System.Collections.Generic;
using System.Drawing;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;

namespace DriftPhysics
{
    /// <summary>
    /// A take played by a replay car, beside the player's car, with the DriftFX palette and aura it shows in playback.
    /// </summary>
    sealed class ReplayLayer
    {
        public List<ReplayFrame> Take;
        public VehicleLook Look;
        public string Name;
        /// <summary>Name of the replay file it was loaded from or saved to; null for none.</summary>
        public string File;
        int palette;
        public ReplayCar Car;
        LayerFx fx;
        int index;
        bool held;

        /// <summary>DriftFX palette in playback; a change shows at once on a car playing.</summary>
        public int Palette
        {
            get => palette;
            set
            {
                palette = value;
                fx?.SetPalette(value);
            }
        }

        /// <summary>Aura's style and color in playback; null for the player's.</summary>
        public AuraStyle? AuraStyle;
        public AuraColor? AuraColor;
        /// <summary>Its backfire's mode and flame color, for the session; null for the player's.</summary>
        public BackfireMode? BackfireMode;
        public BackfireColor? BackfireColor;

        /// <summary>Aura's levels for the readout, from its last frame in playback; null with no effects.</summary>
        public string AuraReadout => fx?.AuraReadout;

        public float Length => Take[Take.Count - 1].Time;
        public Vehicle Vehicle => Car != null && Car.Usable ? Car.Car : null;

        /// <summary>The take at time t; its last frame past its end.</summary>
        public ReplayFrame Sample(float t)
        {
            if (t < Take[index].Time)
            {
                index = 0;
            }
            return Replay.Sample(Take, Math.Min(t, Length), ref index);
        }

        /// <summary>Spawns the replay car at time t, as the car the take was recorded in, or fallback's when unknown.</summary>
        public bool Spawn(float t, VehicleLook fallback)
        {
            index = 0;
            held = false;
            Car = ReplayCar.Spawn(Look ?? fallback, Sample(t), true);
            return Car != null;
        }

        /// <summary>Drives the car toward time t; past the take's end, it is held at its last frame.</summary>
        public void Drive(float t)
        {
            if (Vehicle == null)
            {
                return;
            }
            if (t >= Length)
            {
                Car.KeepClean();
                if (!held)
                {
                    held = true;
                    Replay.MoveTo(Car.Car, Take[Take.Count - 1]);
                    Freeze(true);
                }
                return;
            }
            Car.Drive(Take, t, out _, out _);
        }

        /// <summary>Puts the car at time t at once, for a skip or scrub, held there while frozen.</summary>
        public void MoveTo(float t)
        {
            if (Vehicle == null)
            {
                return;
            }
            if (held && t < Length)
            {
                held = false;
                Freeze(false);
            }
            Car.MoveTo(Take, Math.Min(t, Length));
        }

        /// <summary>
        /// Holds the car at the take's first frame, still, under the game's physics, which settle its wheels; a car frozen
        /// at once after spawning shows sunk into the ground.
        /// </summary>
        public void HoldStart()
        {
            if (Vehicle == null)
            {
                return;
            }
            ReplayFrame f = Take[0];
            Function.Call(Hash.SET_VEHICLE_HANDBRAKE, Car.Car, true);
            if ((Car.Car.Position - f.Position).Length() > 0.25f || Car.Car.Velocity.Length() > 0.5f)
            {
                f.Velocity = Vector3.Zero;
                f.Spin = Vector3.Zero;
                Replay.MoveTo(Car.Car, f);
            }
        }

        public void Freeze(bool on)
        {
            if (Vehicle != null)
            {
                Function.Call(Hash.FREEZE_ENTITY_POSITION, Car.Car, on || held);
            }
        }

        public void StartFx(LayerFx effects)
        {
            fx?.Dispose();
            fx = effects;
        }

        /// <summary>
        /// The car's DriftFX, full or lighter, light trails, and aura, full, light, or off, each if shown, at time t, with its
        /// tailing level from tail; during playback only. Exhaust flames stand still while paused. No jumps are detected while a scrub moves the car.
        /// </summary>
        public void UpdateFx(float t, bool scrubbing, bool full, bool effects = true, bool trails = true, OtherCarAura aura = OtherCarAura.Full, float tail = 0f, bool paused = false)
        {
            if (fx != null && Vehicle != null)
            {
                fx.SetFull(full);
                fx.AuraStyle = AuraStyle;
                fx.AuraColor = AuraColor;
                fx.BackfireMode = BackfireMode;
                fx.BackfireColor = BackfireColor;
                fx.Update(Car.Car, Sample(t), scrubbing, effects, trails, aura, tail, paused);
            }
        }

        /// <summary>The car drifted last frame, by its own detector, during playback.</summary>
        public bool Drifting => fx != null && fx.Drifting;

        /// <summary>
        /// The take drifts at time t, by its frame alone, at angle, deg, and speed, m/s, or more, as the path's colors show;
        /// for recording against it.
        /// </summary>
        public bool TakeDrifting(float t, float angle, float speed) => Drifts(Sample(t), angle, speed);

        /// <summary>A frame drifts: moving forward at speed or more, m/s, and sliding at angle or more, deg.</summary>
        public static bool Drifts(ReplayFrame f, float angle, float speed)
        {
            Vector3 forward = f.Rotation * Vector3.RelativeFront, side = f.Rotation * Vector3.RelativeRight;
            float ahead = Vector3.Dot(f.Velocity, forward), across = Vector3.Dot(f.Velocity, side);
            float slip = (float)(Math.Atan2(across, ahead) * 180.0 / Math.PI);
            return ahead > 0f && f.Velocity.Length() >= speed && Math.Abs(slip) >= angle;
        }

        /// <summary>No DriftFX or light trails this frame; what was drawn is gone.</summary>
        public void HideFx() => fx?.Hide();

        public void Delete()
        {
            fx?.Dispose();
            fx = null;
            Car?.Delete();
            Car = null;
            held = false;
        }
    }

    /// <summary>
    /// DriftFX on a replay car, with its own measurement and drift and jump detection, and the take's inputs in place of the
    /// player's; light trails and its aura come with it. Near misses aren't detected.
    /// </summary>
    sealed class LayerFx
    {
        readonly DriftFx fx = new DriftFx(true);
        readonly VehicleState state = new VehicleState();
        readonly DriftDetector drift = new DriftDetector();
        readonly AirDetector air = new AirDetector();
        readonly NearMissDetector nearMiss = new NearMissDetector();
        readonly DriftFx player;
        readonly AuraFx aura = new AuraFx(true), playerAura;
        readonly AuraTrigger trigger = new AuraTrigger(new Random()), playerTrigger;
        readonly Func<bool> auraOn;
        readonly BackfireFx backfire, playerBackfire;
        readonly BackfireTrigger backfireTrigger = new BackfireTrigger(new Random()), playerBackfireTrigger;
        readonly TwoStep twoStep = new TwoStep(), playerTwoStep;
        /// <summary>Exhaust light's share on replay cars other than the main one.</summary>
        const float OtherLight = 0.5f;
        float minSlipSpeed;
        /// <summary>Aura's style and color in place of the player's; null for the player's.</summary>
        public AuraStyle? AuraStyle;
        public AuraColor? AuraColor;
        /// <summary>Backfire's mode and flame color in place of the player's; null for the player's.</summary>
        public BackfireMode? BackfireMode;
        public BackfireColor? BackfireColor;

        /// <summary>
        /// Lighter than the player's, unless full: the main replay car's; with the player's choices from the menu, and the
        /// player's aura and its triggers' switches, shown while auraOn; and the player's backfire, without sound.
        /// </summary>
        public LayerFx(IniFile ini, DriftFx player, int palette, float minSlipSpeed, bool full, AuraFx playerAura, AuraTrigger playerTrigger, Func<bool> auraOn,
            BackfireFx playerBackfire, BackfireTrigger playerBackfireTrigger, TwoStep playerTwoStep)
        {
            this.playerBackfire = playerBackfire;
            backfire = new BackfireFx(playerBackfire);
            fx.Flames = backfire;
            this.playerBackfireTrigger = playerBackfireTrigger;
            this.playerTwoStep = playerTwoStep;
            this.player = player;
            this.playerAura = playerAura;
            this.playerTrigger = playerTrigger;
            this.auraOn = auraOn;
            fx.Load(ini);
            fx.Trails.Name = "replay" + palette;
            fx.Follow(player);
            fx.SetLight(!full);
            SetPalette(palette);
            drift.Load(ini);
            air.Load(ini);
            this.minSlipSpeed = minSlipSpeed;
        }

        public bool Drifting => drift.Active;

        /// <summary>Aura's level, its triggers' levels, and whether it's shown, from the last frame.</summary>
        public string AuraReadout =>
            $"aura {aura.Level:F2}   {shownAs}   combo {trigger.ComboLevel:F2}   parked {trigger.ParkedLevel:F0}   tandem {trigger.TailLevel:F2}   chase {trigger.ChaseLevel:F2}   pass {trigger.PassLevel:F0}   chain {trigger.ChainLevel:F2}   drifting {drift.Active}   {aura.Culled} culled"
            + (aura.FitCut != null ? ", ~r~" + aura.FitCut + "~s~" : "");
        string shownAs = "not updated";

        public void Update(Vehicle car, ReplayFrame f, bool scrubbing, bool effects, bool trails, OtherCarAura shown, float tail, bool paused)
        {
            bool has = state.Update(car, minSlipSpeed);
            if (has)
            {
                state.SteerInput = f.Steer;
                state.ThrottleInput = f.Throttle;
                state.BrakeInput = f.Brake;
                state.HandbrakeInput = f.Handbrake;
            }
            drift.For = car;
            air.For = car;
            drift.Update(state, has, true);
            air.Update(state, has, !scrubbing);
            nearMiss.Update(false);
            fx.Follow(player, effects);
            fx.ShowTrails = trails;
            UpdateBackfire(car, f, has && effects && !scrubbing, paused ? 0f : Game.LastFrameTime);
            fx.Update(state, has, drift, nearMiss, air, f.Nitro, false);
            backfire.Finish();
            aura.Follow(playerAura);
            aura.Light = shown == OtherCarAura.Light;
            if (AuraStyle.HasValue)
            {
                aura.Style = AuraStyle.Value;
            }
            if (AuraColor.HasValue)
            {
                aura.ColorChoice = AuraColor.Value;
            }
            trigger.Follow(playerTrigger);
            float dt = Game.LastFrameTime;
            bool on = auraOn();
            bool search = has && on && shown != OtherCarAura.Off;
            float chase = Replay.NearbyCars(has ? car : null, trigger, null, search && trigger.Chase, search && trigger.Pass, out float chasePull);
            // Parked by the take's speed, so a paused replay isn't parked.
            float level = trigger.Update(dt, has, drift.Active, f.Nitro, f.Velocity.Length(), true, tail, chase, chasePull);
            shownAs = (shown == OtherCarAura.Off ? "off" : shown == OtherCarAura.Light ? "light" : "full") + (on ? "" : ", aura off");
            aura.Update(car, shown != OtherCarAura.Off && on ? level : 0f, dt, trigger.QuickFall);
        }

        /// <summary>By the take's pedals and gear, and the car's own revs.</summary>
        void UpdateBackfire(Vehicle car, ReplayFrame f, bool on, float dt)
        {
            backfireTrigger.Follow(playerBackfireTrigger, BackfireMode);
            backfire.LightRange = playerBackfire.LightRange;
            backfire.LightIntensity = playerBackfire.LightIntensity;
            backfire.ColorChoice = BackfireColor ?? playerBackfire.ColorChoice;
            backfire.DriftFxColor = fx.PaletteColor(fx.PaletteIndex);
            twoStep.On = playerTwoStep.On;
            if (on)
            {
                float speed = f.Velocity.Length();
                bool held = twoStep.Update(true, speed, f.Throttle, f.Brake, dt);
                foreach (BackfireShot shot in backfireTrigger.Update(dt, new BackfireInput { Rpm = state.Rpm, Throttle = f.Throttle, Brake = f.Brake, Gear = f.Gear, Speed = speed, Held = held }))
                {
                    backfire.Fire(shot);
                }
            }
            else
            {
                backfireTrigger.Reset();
            }
            backfire.Update(on ? car : null, false, dt);
        }

        public void SetPalette(int palette) => fx.PaletteIndex = Math.Max(0, Math.Min(fx.PaletteNames.Length - 1, palette));

        public void SetFull(bool full)
        {
            fx.SetLight(!full);
            backfire.LightShare = full ? 1f : OtherLight;
        }

        public void Hide() => fx.Trails.Stop();

        public void Dispose()
        {
            fx.Dispose();
            aura.Dispose();
            backfire.Dispose();
        }
    }

    /// <summary>
    /// For recording against replay cars: each one's path on the road, colored by its inputs, a marker above it, and the
    /// distance to the target car with the catch-up assist's push.
    /// </summary>
    sealed class SyncOverlay
    {
        /// <summary>Segments of a path, at most, and their least length, s; half the ribbon's width and its lift off the road, m.</summary>
        const int MaxSegments = 30;
        const float Step = 0.2f, HalfWidth = 0.3f, Lift = 0.15f;
        /// <summary>How far back along a take the player's nearest point is looked for, s; and the fade at the path's ends, s.</summary>
        const float LookBack = 20f, EndFade = 0.6f;
        /// <summary>Distance from the camera over which the path fades out, m.</summary>
        const float FadeFrom = 150f, FadeTo = 220f;
        const int Alpha = 170;
        static readonly Color Drifting = Color.FromArgb(255, 196, 0), Braking = Color.FromArgb(230, 40, 40),
            Accelerating = Color.FromArgb(40, 120, 255), Coasting = Color.FromArgb(240, 240, 240);

        /// <summary>Path ahead of the replay car, s.</summary>
        public float PathAhead = 5f;
        /// <summary>Least slide angle, deg, and speed, m/s, that color the path as drifting; DriftDetector's.</summary>
        public float DriftAngle = 15f, DriftSpeed = 8f;

        readonly TextElement info = new TextElement("", new PointF(640f, 640f), 0.45f, Color.White, GTA.UI.Font.ChaletLondon, Alignment.Center) { Shadow = true, Outline = true };
        readonly TextElement number = new TextElement("", PointF.Empty, 0.4f, Color.White, GTA.UI.Font.ChaletLondon, Alignment.Center) { Shadow = true, Outline = true };

        /// <summary>
        /// Draws, for this frame, at replay time t: paths and markers of each layer's car, and the info line; target is the
        /// car the catch-up assist pushes toward, at distance m, with push 0 to 1.
        /// </summary>
        public void Draw(List<ReplayLayer> layers, Vehicle own, float t, int target, float distance, float push, Func<int, Color> colors, string countdown)
        {
            Vector3 camera = Function.Call<Vector3>(Hash.GET_FINAL_RENDERED_CAM_COORD);
            for (int i = 0; i < layers.Count; i++)
            {
                Vehicle car = layers[i].Vehicle;
                if (car == null)
                {
                    continue;
                }
                DrawPath(layers[i], car, own, t, camera);
                DrawMarker(car, i + 1, colors(layers[i].Palette));
            }
            if (countdown != null)
            {
                info.Caption = countdown;
            }
            else if (target >= 0)
            {
                info.Caption = $"Car {target + 1}  {distance:0} m" + (push > 0.01f ? $"  catch-up {push * 100f:0}%" : "");
            }
            else
            {
                return;
            }
            info.Draw();
        }

        void DrawMarker(Vehicle car, int n, Color color)
        {
            car.Model.GetDimensions(out _, out Vector3 max);
            Vector3 top = car.Position + new Vector3(0f, 0f, max.Z + 1.1f);
            // 2: the thick chevron, upside down.
            World.DrawMarker((MarkerType)2, top, Vector3.Zero, new Vector3(180f, 0f, 0f), new Vector3(0.8f, 0.8f, 0.8f),
                Color.FromArgb(200, color), false, true);
            PointF screen = GTA.UI.Screen.WorldToScreen(top + new Vector3(0f, 0f, 0.7f));
            if (screen.X > 0f || screen.Y > 0f)
            {
                number.Caption = n.ToString(CultureInfo.InvariantCulture);
                number.Position = screen;
                number.Color = color;
                number.Draw();
            }
        }

        /// <summary>The layer's path from the player's nearest point on it to PathAhead s past its car, on the road.</summary>
        void DrawPath(ReplayLayer layer, Vehicle car, Vehicle own, float t, Vector3 camera)
        {
            List<ReplayFrame> take = layer.Take;
            float now = Math.Min(t, layer.Length);
            float end = Math.Min(now + PathAhead, layer.Length);
            float start = Nearest(take, own.Position, now);
            if (end - start < Step)
            {
                return;
            }
            car.Model.GetDimensions(out Vector3 min, out _);
            float height = -min.Z - Lift;
            int segments = Math.Min(MaxSegments, (int)Math.Ceiling((end - start) / Step));
            float step = (end - start) / segments;
            ReplayFrame f = SampleAt(take, start);
            Point(f, height, out Vector3 left, out Vector3 right);
            Color color = ColorOf(f);
            for (int i = 1; i <= segments; i++)
            {
                float s = start + step * i;
                ReplayFrame g = SampleAt(take, s);
                Point(g, height, out Vector3 nextLeft, out Vector3 nextRight);
                Color nextColor = ColorOf(g);
                float fade = Math.Min(1f, Math.Min(s - start, end - s + step) / EndFade);
                float distance = (left - camera).Length();
                fade *= Clamp((FadeTo - distance) / (FadeTo - FadeFrom), 0f, 1f);
                if (fade > 0.01f)
                {
                    Color mix = Color.FromArgb((int)(Alpha * fade), (color.R + nextColor.R) / 2, (color.G + nextColor.G) / 2, (color.B + nextColor.B) / 2);
                    if (!Triangle(left, right, nextRight, mix, camera) || !Triangle(left, nextRight, nextLeft, mix, camera))
                    {
                        return;
                    }
                }
                left = nextLeft;
                right = nextRight;
                color = nextColor;
            }
        }

        /// <summary>Time on the take nearest to p, from LookBack s before now up to now.</summary>
        static float Nearest(List<ReplayFrame> take, Vector3 p, float now)
        {
            int i = Find(take, now);
            float best = float.MaxValue, at = now;
            for (; i >= 0 && take[i].Time >= now - LookBack; i--)
            {
                float d = (take[i].Position - p).LengthSquared();
                if (d < best)
                {
                    best = d;
                    at = take[i].Time;
                }
            }
            return at;
        }

        /// <summary>Index of the last frame at or before t.</summary>
        static int Find(List<ReplayFrame> take, float t)
        {
            int low = 0, high = take.Count - 1;
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                if (take[mid].Time <= t)
                {
                    low = mid;
                }
                else
                {
                    high = mid - 1;
                }
            }
            return low;
        }

        static ReplayFrame SampleAt(List<ReplayFrame> take, float t)
        {
            int i = Math.Min(Find(take, t), take.Count - 2);
            return Replay.Sample(take, t, ref i);
        }

        /// <summary>The road's left and right edges of the ribbon under a frame's car.</summary>
        static void Point(ReplayFrame f, float height, out Vector3 left, out Vector3 right)
        {
            Vector3 up = f.Rotation * Vector3.RelativeTop, across = f.Rotation * Vector3.RelativeRight * HalfWidth;
            Vector3 ground = f.Position - up * height;
            left = ground - across;
            right = ground + across;
        }

        /// <summary>Gold while drifting; else red braking, blue accelerating, white with little or no input.</summary>
        Color ColorOf(ReplayFrame f)
        {
            if (ReplayLayer.Drifts(f, DriftAngle, DriftSpeed))
            {
                return Drifting;
            }
            if (f.Brake > 0.1f || f.Handbrake)
            {
                return Braking;
            }
            return f.Throttle > 0.1f ? Accelerating : Coasting;
        }

        /// <summary>A triangle facing the camera, counted against DriftFX's triangle limit; false when none are left.</summary>
        static bool Triangle(Vector3 a, Vector3 b, Vector3 c, Color color, Vector3 camera)
        {
            if (!DriftFx.TakeTriangle())
            {
                return false;
            }
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), camera - a) < 0f)
            {
                Vector3 swap = b;
                b = c;
                c = swap;
            }
            Function.Call(Hash.DRAW_POLY, a.X, a.Y, a.Z, b.X, b.Y, b.Z, c.X, c.Y, c.Z, (int)color.R, (int)color.G, (int)color.B, (int)color.A);
            return true;
        }

        static float Clamp(float x, float low, float high) => x < low ? low : x > high ? high : x;
    }
}
