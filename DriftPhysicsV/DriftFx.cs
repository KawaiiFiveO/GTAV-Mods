using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;

namespace DriftPhysics
{
    /// <summary>Smoke colors from new to old, two or three, and the two accent colors.</summary>
    sealed class DriftPalette
    {
        public readonly string Name;
        readonly Color[] smoke;
        public readonly Color[] Accents;

        public DriftPalette(string name, int[] smoke, int accent, int accent2)
        {
            Name = name;
            this.smoke = Array.ConvertAll(smoke, FromRgb);
            Accents = new[] { FromRgb(accent), FromRgb(accent2) };
        }

        static Color FromRgb(int rgb) => Color.FromArgb(rgb >> 16 & 255, rgb >> 8 & 255, rgb & 255);

        /// <summary>The presets, as in PALETTES of build_driftfx_textures.py; the first is the default.</summary>
        public static readonly DriftPalette[] Presets =
        {
            new DriftPalette("Yellow", new[] { 0xF0E708, 0x04DC04, 0x808280 }, 0xF0E708, 0x04DC04),
            new DriftPalette("YellowGrey", new[] { 0xF0E708, 0x808280 }, 0xF0E708, 0x04DC04),
            new DriftPalette("LimeBlue", new[] { 0xB4D81E, 0x2C6EB0 }, 0xC8E630, 0x8CC8F0),
            new DriftPalette("PinkPurple", new[] { 0xFF4FA8, 0x5B3AA8 }, 0xFF7AC0, 0x6CE0F0),
            new DriftPalette("OrangeRed", new[] { 0xFFA018, 0xA82824 }, 0xFFC840, 0xFFFFFF),
            new DriftPalette("White", new[] { 0xF4F4F0, 0x8C9098 }, 0xFFFFFF, 0xC0C4CC),
            new DriftPalette("RedBlue", new[] { 0xF02830, 0x2450D0 }, 0xFF5050, 0x60A0FF),
            new DriftPalette("GreenPink", new[] { 0x90F098, 0xFFF0C0, 0xFF70B8 }, 0xB0FFB0, 0xFF98D0),
            new DriftPalette("PurpleGrey", new[] { 0x9840F0, 0x808280 }, 0xB878FF, 0xE0E0E8),
            new DriftPalette("CottonCandy", new[] { 0x84D4FF, 0xFF94CC, 0xFFF4FA }, 0xA8E4FF, 0xFFB0DC),
            new DriftPalette("BlueSky", new[] { 0x2464D8, 0x78C8F8, 0xF6FBFF }, 0x78C8F8, 0xFFFFFF),
        };

        /// <summary>The Custom palette, from the Color keys of [DriftFx]; without a readable ColorMiddle, it has two smoke colors.</summary>
        public static DriftPalette ReadCustom(IniFile ini)
        {
            int first = Read(ini, "ColorNew", 0xF0E708), middle = Read(ini, "ColorMiddle", -1), last = Read(ini, "ColorOld", 0x808280);
            return new DriftPalette("Custom", middle < 0 ? new[] { first, last } : new[] { first, middle, last },
                Read(ini, "ColorAccent", 0xF0E708), Read(ini, "ColorAccent2", 0x04DC04));
        }

        static int Read(IniFile ini, string name, int fallback)
        {
            string text = ini.GetValue("DriftFx", name, "").Trim().TrimStart('#');
            return text.Length == 6 && int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb) ? rgb : fallback;
        }

        /// <summary>Smoke color at t, 0 new to 1 old.</summary>
        public Color At(float t)
        {
            float x = t * (smoke.Length - 1);
            int i = Math.Min(smoke.Length - 2, (int)x);
            Color a = smoke[i], b = smoke[i + 1];
            x -= i;
            return Color.FromArgb((int)(a.R + (b.R - a.R) * x), (int)(a.G + (b.G - a.G) * x), (int)(a.B + (b.B - a.B) * x));
        }
    }

    /// <summary>
    /// Cartoon effects, after NFS Unbound's: while drifting, puffs of smoke with ink outlines from the tires, with an arm of
    /// it to each side of the car on a near miss; accents during drifts, when a drift or nitro starts, and on near misses;
    /// and wings on jumps. Drawn as textured triangles in the world from driftfx.ytd. Motion is in Wind, DriftSmoke, and
    /// DriftAccents. Light trails from the taillights are the game's own effect, in LightTrails.
    /// </summary>
    sealed class DriftFx
    {
        const string Dict = "driftfx";

        /// <summary>
        /// Most triangles sent per frame. The game's buffer for them has a fixed size and no check: on Legacy, up to 1200
        /// ran, and up to 3200 overwrote other memory and crashed the game.
        /// </summary>
        const int MaxTriangles = 600;
        /// <summary>
        /// Most accents, of two triangles; triangles of the two wings; and most puffs drawn, of two for the outline and two
        /// for the puff.
        /// </summary>
        const int WingTriangles = 4, MaxDrawn = (MaxTriangles - 2 * DriftAccents.MaxAccents - WingTriangles) / 4;

        // Puff atlas, as in build_driftfx_textures.py: Cover is a puff's radius over its cell's half width.
        const int Cells = 8;
        const float AtlasSize = 2048f, Cover = 0.78f;
        // Accent atlas: a row for each kind, as in DriftAccents.
        const int AccentCells = 4;
        const float AccentAtlasSize = 512f;
        // Wing atlas: the right wing's frames, two opening and two spread, which take turns while in the air.
        const int WingFrames = 4, WingCells = 2;
        const float WingAtlasWidth = 2048f, WingAtlasHeight = 1024f;
        /// <summary>Wing cell's size, meters, and how far down it the top of the wing is; and that point's place: beside the car's side, ahead of its center, and above its roof.</summary>
        const float WingWidth = 3.3f, WingHeight = 1.65f, WingRoot = 0.45f, WingX = 0f, WingY = -0.4f, WingZ = 0.1f;

        /// <summary>Part of the life over which the color changes from new to old, at PaceSpeed or less.</summary>
        const float ColorFrom = 0.1f, ColorTo = 0.36f;
        const int TestBurstMs = 2000;
        /// <summary>Accents shrink from AccentFar to nothing at CameraNear, m.</summary>
        const float CameraNear = DriftSmoke.CameraNear, AccentFar = 3f;
        /// <summary>
        /// Range around each wheel's center in which the game's tire smoke is removed; less at the front, to keep the
        /// engine's smoke.
        /// </summary>
        const float RemoveRadius = 1f, RemoveRadiusFront = 0.5f;
        // Brightness falls from Dusk to Dusk + Twilight, and rises from Dawn to Dawn + Twilight, hours.
        const float Dawn = 5.5f, Dusk = 19f, Twilight = 1.5f;
        /// <summary>How long to wait for driftfx.ytd to load before taking it as not installed.</summary>
        const int MissingAfterMs = 5000;

        /// <summary>
        /// Accents that the ground must not hide are drawn at this part of their distance from the camera, and as much smaller:
        /// they look the same, but are above the ground.
        /// </summary>
        const float OnTopDistance = 0.4f;
        /// <summary>Drift time before its accents, so short slides have none, and least time between those of two drifts.</summary>
        const float DriftAccentDelay = 0.2f;
        const int DriftAccentMs = 2000;
        /// <summary>Time over which the road's plane under the car is averaged, s.</summary>
        const float GroundTime = 0.08f;
        /// <summary>Least speed for the accents of a near miss when not drifting, m/s.</summary>
        const float NearMissOwnSpeed = 12f;

        // Test cloud: puffs, distance ahead of the player, and half its size.
        const int CloudPuffs = 75;
        const float CloudDistance = 8f, CloudWidth = 2.5f, CloudHeight = 1f;

        static readonly Color Ink = Color.FromArgb(0x08, 0x07, 0x08);
        /// <summary>Wheels that smoke, in DriftSmoke's order.</summary>
        static readonly string[] Bones = { "wheel_lr", "wheel_rr", "wheel_lf", "wheel_rf" };
        static readonly int[] Wheels = { VehicleState.LR, VehicleState.RR, VehicleState.LF, VehicleState.RF };

        static readonly float[] Scales = { 1f, 1.25f, 1.5f, 0.5f, 0.75f }, BurstSizes = { 1.4f, 1.6f, 1.8f, 1f, 1.2f }, Nights = { 0.75f, 1f, 0.35f, 0.5f };
        static readonly float[] FaintStrengths = { 0.25f, 0.35f, 0.5f, 0.1f, 0.15f };
        static readonly float[] Winds = { 1f, 1.5f, 0f, 0.5f };
        static readonly int[] FrameRates = { 8, 10, 12, 6 };

        readonly List<Puff> cloud = new List<Puff>();
        readonly List<Puff> drawn = new List<Puff>();
        readonly Random random = new Random();
        readonly Wind wind;
        readonly DriftSmoke smoke;
        readonly DriftAccents accents;
        readonly Vector3[] hubs = new Vector3[DriftSmoke.Wheels];
        readonly bool[] contact = new bool[DriftSmoke.Wheels];
        readonly TextElement text = new TextElement("", PointF.Empty, 0.32f, Color.White, GTA.UI.Font.ChaletLondon) { Shadow = true, Outline = true };

        // Native arguments, reused: a frame can have hundreds of triangles. The names stay allocated until Dispose.
        readonly InputArgument[] args = new InputArgument[24];
        IntPtr dictName = Marshal.StringToHGlobalAnsi(Dict), accentsName = Marshal.StringToHGlobalAnsi("accents"), wingsName = Marshal.StringToHGlobalAnsi("wings");
        IntPtr puffsName = Marshal.StringToHGlobalAnsi("puffs"), inkName = Marshal.StringToHGlobalAnsi("puffs_ink");

        Vehicle holdVehicle;
        float holdLeft, accentTime;
        int nextTestBurst;

        /// <summary>The car this frame, when there is one; its Handle is 0 without.</summary>
        FxCar car;
        bool wasFiring;
        /// <summary>Time the car has smoked without a break, seconds; its accents have shown.</summary>
        float smokingTime;
        bool driftAccented;
        /// <summary>Game time from which accents of each event may show again, ms.</summary>
        int driftReadyTime, nearMissReadyTime, nitroReadyTime;
        /// <summary>Last accents' event, for the test.</summary>
        string lastEvent = "none";
        /// <summary>Wings' frame, or -1 for none; and which accent color they have.</summary>
        int wingFrame = -1, wingColor;

        bool requested, missing, missingNotified;
        int requestTime;

        Vector3 camera, forward, right, up;
        FxView view;
        int triangles;

        readonly Stopwatch clock = Stopwatch.StartNew();
        double windowStart, scriptTime;
        int windowFrames;
        float fps, scriptMs;

        /// <summary>In-game switch; [DriftFx] Enabled at game start.</summary>
        public bool On { get; private set; }
        DriftPalette[] palettes = DriftPalette.Presets;
        DriftPalette palette = DriftPalette.Presets[0];
        bool outline = true, burst = true, driftAccents = true, hideStockSmoke = true;
        float nitroCooldown = 3f, nearMissCooldown = 3f, nearMissGap = 0.5f, nearMissSpeed = 15f;
        float nightBrightness = 0.75f;
        int accentFps = 8;
        /// <summary>Test: bursts every TestBurstMs of a drift.</summary>
        bool testBursts;
        /// <summary>Test: wings with no jump; and the next accents to play.</summary>
        bool testWings;
        AccentEvent testEvent;
        int testVariant;

        public bool ShowAccents = true, ShowWings = true;
        public readonly LightTrails Trails = new LightTrails();
        public string[] PaletteNames => Array.ConvertAll(palettes, p => p.Name);
        public int PaletteIndex
        {
            get => Array.IndexOf(palettes, palette);
            set => palette = palettes[value];
        }
        public DriftFxPreset Preset
        {
            get => accents.Preset;
            set => accents.Preset = value;
        }

        public DriftFx()
        {
            wind = new Wind(random);
            smoke = new DriftSmoke(random, wind);
            accents = new DriftAccents(random, wind);
        }

        public void Load(IniFile ini, bool atStart)
        {
            if (atStart)
            {
                On = ini.GetValue("DriftFx", "Enabled", false);
            }
            palettes = new DriftPalette[DriftPalette.Presets.Length + 1];
            DriftPalette.Presets.CopyTo(palettes, 0);
            palettes[palettes.Length - 1] = DriftPalette.ReadCustom(ini);
            string name = ini.GetValue("DriftFx", "Palette", "Yellow").Trim();
            palette = Array.Find(palettes, p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? palettes[0];
            outline = ini.GetValue("DriftFx", "Outline", true);
            string preset = ini.GetValue("DriftFx", "Preset", "Full").Trim();
            accents.Preset = preset.Equals("Light", StringComparison.OrdinalIgnoreCase) ? DriftFxPreset.Light : DriftFxPreset.Full;
            wind.Scale = Clamp(ini.GetValue("DriftFx", "Wind", 1f), 0f, 2f);
            wind.BrakeGust = ini.GetValue("DriftFx", "BrakeGust", true);
            smoke.Size = Clamp(ini.GetValue("DriftFx", "Size", 1f), 0.1f, 3f);
            smoke.Density = Clamp(ini.GetValue("DriftFx", "Density", 1f), 0.1f, 2f);
            nightBrightness = Clamp(ini.GetValue("DriftFx", "NightBrightness", 0.75f), 0f, 1f);
            smoke.FrontTires = ini.GetValue("DriftFx", "FrontTires", true);
            burst = ini.GetValue("DriftFx", "Burst", true);
            smoke.BurstSize = Clamp(ini.GetValue("DriftFx", "BurstSize", 1.4f), 0.5f, 4f);
            smoke.BurstSpread = Clamp(ini.GetValue("DriftFx", "BurstSpread", 1f), 0f, 3f);
            ShowAccents = ini.GetValue("DriftFx", "Accents", true);
            driftAccents = ini.GetValue("DriftFx", "DriftAccents", true);
            nitroCooldown = Math.Max(0f, ini.GetValue("DriftFx", "NitroAccentCooldown", 3f));
            nearMissCooldown = Math.Max(0f, ini.GetValue("DriftFx", "NearMissAccentCooldown", 3f));
            nearMissGap = ini.GetValue("DriftFx", "NearMissAccentGap", 0.5f);
            nearMissSpeed = ini.GetValue("DriftFx", "NearMissAccentSpeed", 15f);
            ShowWings = ini.GetValue("DriftFx", "Wings", true);
            string brake = ini.GetValue("DriftFx", "BrakeTrails", "On").Trim();
            Trails.Brake = Enum.TryParse(brake, true, out BrakeTrails b) && Enum.IsDefined(typeof(BrakeTrails), b) ? b : BrakeTrails.On;
            Trails.Faint = ini.GetValue("DriftFx", "LightTrails", false);
            Trails.FaintStrength = Clamp(ini.GetValue("DriftFx", "LightTrailStrength", 0.25f), 0f, 1f);
            accentFps = Math.Max(1, Math.Min(60, ini.GetValue("DriftFx", "AccentFps", 8)));
            hideStockSmoke = ini.GetValue("DriftFx", "HideStockSmoke", true);
        }

        /// <summary>Menu with settings to try while driving, and test helpers.</summary>
        public DriftMenu BuildTestMenu()
        {
            var m = new DriftMenu("Drift effects test");
            m.AddToggle("Burst every 2 s", "While drifting, with no traffic needed.", () => testBursts, on => testBursts = on);
            m.AddAction(() => "Wind: " + Percent(wind.Scale), "Swirls, turbulence, and gusts that move the smoke; 0% is the motion before them.", () => wind.Scale = Next(Winds, wind.Scale), false);
            m.AddToggle("Brake gust", "Smoke drafts forward past the car when it brakes.", () => wind.BrakeGust, on => wind.BrakeGust = on);
            m.AddToggle("Stretch", "Puffs stretch along their motion.", () => smoke.Stretch, on => smoke.Stretch = on);
            m.AddToggle("Keep view clear", "Smoke between the camera and the car stays small and below the roof.", () => smoke.KeepClear, on => smoke.KeepClear = on);
            m.AddAction(() => "Brake trails: " + Trails.Brake, "Light trails behind the taillights while braking.", () => Trails.Brake = (BrakeTrails)(((int)Trails.Brake + 1) % 3), false);
            m.AddToggle("Faint light trails", "Faint trails above 72 km/h with the lights on, not braking.", () => Trails.Faint, on => Trails.Faint = on);
            m.AddAction(() => "Faint trail strength: " + Percent(Trails.FaintStrength), "Against brake Trails.", () => Trails.FaintStrength = Next(FaintStrengths, Trails.FaintStrength), false);
            m.AddAction(() => "Burst size: " + Percent(smoke.BurstSize), "Size of the puffs in a burst's arms.", () => smoke.BurstSize = Next(BurstSizes, smoke.BurstSize), false);
            m.AddAction(() => "Burst spread: " + Percent(smoke.BurstSpread), "How far a burst's arms reach to the sides.", () => smoke.BurstSpread = Next(Scales, smoke.BurstSpread), false);
            m.AddToggle("Front tires", "Thin smoke from the front tires.", () => smoke.FrontTires, on => smoke.FrontTires = on);
            m.AddAction(() => "Size: " + Percent(smoke.Size), "Size of the puffs.", () => smoke.Size = Next(Scales, smoke.Size), false);
            m.AddAction(() => "Density: " + Percent(smoke.Density), "Number of puffs.", () => smoke.Density = Next(Scales, smoke.Density), false);
            m.AddToggle("Accents", "Accents during drifts, when a drift or nitro starts, and on near misses.", () => ShowAccents, on => ShowAccents = on);
            m.AddToggle("Accents during drifts", "Single accents now and then while drifting.", () => driftAccents, on => driftAccents = on);
            m.AddAction(() => $"Play accents: {testEvent} {testVariant + 1}", "Plays these accents on the car, then goes to the next.", PlayTestAccents, false);
            m.AddToggle("Wings", "Wings on jumps.", () => ShowWings, on => ShowWings = on);
            m.AddToggle("Hold wings open", "Shows the wings with no jump.", () => testWings, on => testWings = on);
            m.AddAction(() => "Accent frame rate: " + accentFps, "Drawings per second.", () => accentFps = Next(FrameRates, accentFps), false);
            m.AddAction(() => "Night brightness: " + Percent(nightBrightness), "Brightness at night; full by day.", () => nightBrightness = Next(Nights, nightBrightness), false);
            m.AddToggle("Outline", "Ink outline around the smoke.", () => outline, on => outline = on);
            m.AddToggle("Hide stock smoke", "Removes the game's tire smoke while the drift smoke shows.", () => hideStockSmoke, on => hideStockSmoke = on);
            m.AddToggle("Test cloud", "A still cloud of puffs where the player faces.", () => cloud.Count > 0, SetCloud);
            return m;
        }

        static string Percent(float x) => Math.Round(x * 100f) + "%";

        static T Next<T>(T[] values, T value) => values[(Array.IndexOf(values, value) + 1) % values.Length];

        public void SetOn(bool on)
        {
            On = on;
            Retry();
        }

        /// <summary>Ends what only the test menu can start.</summary>
        public void StopTests()
        {
            testBursts = testWings = false;
            cloud.Clear();
        }

        void PlayTestAccents()
        {
            StartAccents(testEvent, testVariant, random.Next(2) == 0 ? -1 : 1, "test");
            testVariant = (testVariant + 1) % DriftAccents.Variants;
            if (testVariant == 0)
            {
                testEvent = (AccentEvent)(((int)testEvent + 1) % DriftAccents.Events);
            }
        }

        void SetCloud(bool on)
        {
            cloud.Clear();
            Retry();
            if (!on)
            {
                return;
            }
            Entity player = (Entity)Game.Player.Character.CurrentVehicle ?? Game.Player.Character;
            Vector3 center = player.Position + player.ForwardVector * CloudDistance + new Vector3(0f, 0f, CloudHeight / 2f);
            for (int i = 0; i < CloudPuffs; i++)
            {
                Puff p = smoke.NewPuff(center + new Vector3(Signed() * CloudWidth, Signed() * CloudWidth, Signed() * CloudHeight), Vector3.Zero, 1f);
                p.Time = Between(0f, p.Life);
                cloud.Add(p);
            }
        }

        /// <summary>Looks for driftfx.ytd again, and can notify again.</summary>
        void Retry()
        {
            missing = missingNotified = false;
            requestTime = Game.GameTime;
        }

        float Between(float low, float high) => low + (high - low) * (float)random.NextDouble();

        /// <summary>Random, -1 to 1.</summary>
        float Signed() => Between(-1f, 1f);

        /// <summary>Moves and draws the effects for this frame; showInfo shows measurements at the top of the screen.</summary>
        public void Update(VehicleState state, bool hasCar, DriftDetector drift, NearMissDetector nearMiss, AirDetector air, bool firing, bool showInfo)
        {
            double start = clock.Elapsed.TotalSeconds;
            float dt = Game.LastFrameTime;
            bool loaded = (On || testWings || cloud.Count > 0 || smoke.Puffs.Count > 0 || accents.Busy || wingFrame >= 0) && LoadTextures();
            SetCar(state, hasCar);
            wind.Update(hasCar, car, firing, dt);
            smoke.Move(hasCar, car, dt);
            accents.Move(dt);

            // Brief wheel lifts don't end the drift.
            bool sameCar = hasCar && holdVehicle != null && holdVehicle.Handle == state.Vehicle.Handle;
            if (hasCar && drift.Active)
            {
                holdVehicle = state.Vehicle;
                holdLeft = DriftSmoke.HoldTime;
            }
            else
            {
                holdLeft = sameCar ? Math.Max(0f, holdLeft - dt) : 0f;
            }
            bool smoking = On && loaded && holdLeft > 0f;
            if (smoking && hideStockSmoke)
            {
                RemoveStockSmoke(state.Vehicle);
            }
            bool test = testBursts && Game.GameTime >= nextTestBurst;
            if (smoking && (test || (burst && nearMiss.Count > 0)))
            {
                nextTestBurst = Game.GameTime + TestBurstMs;
                smoke.Burst(car);
            }
            smoke.Emit(smoking, car, hubs, contact);
            smokingTime = smoking ? smokingTime + dt : 0f;
            driftAccented &= smoking;
            if (On && loaded && ShowAccents)
            {
                TriggerAccents(state, smoking, nearMiss, firing);
                accents.UpdateDrifting(smoking && driftAccents, dt);
            }
            wasFiring = firing;
            UpdateAccents(hasCar, hasCar && loaded && (testWings || (On && ShowWings && air.Active)), dt);
            Trails.Update(state, On && hasCar, Daylight() < 0.5f, dt);

            triangles = 0;
            drawn.Clear();
            if (loaded && (smoke.Puffs.Count + cloud.Count + accents.Accents.Count > 0 || wingFrame >= 0))
            {
                Draw();
            }
            Measure(start);
            if (showInfo)
            {
                DrawInfo(smoking);
            }
        }

        /// <summary>True once driftfx.ytd is loaded; notifies once when it isn't installed.</summary>
        bool LoadTextures()
        {
            if (Function.Call<bool>(Hash.HAS_STREAMED_TEXTURE_DICT_LOADED, Dict))
            {
                return true;
            }
            if (!requested)
            {
                requested = true;
                requestTime = Game.GameTime;
            }
            if (!missing)
            {
                Function.Call(Hash.REQUEST_STREAMED_TEXTURE_DICT, Dict, false);
                missing = Game.GameTime - requestTime > MissingAfterMs;
            }
            if (missing && !missingNotified)
            {
                missingNotified = true;
                GameApi.Notify("~b~DriftPhysicsV~w~: drift effect textures not found. Install driftfx.ytd.");
            }
            return false;
        }

        /// <summary>Measures the car for the motion. What is on another car than before stops.</summary>
        void SetCar(VehicleState state, bool hasCar)
        {
            int handle = hasCar ? state.Vehicle.Handle : 0;
            if (handle != car.Handle)
            {
                accents.Stop();
                wingFrame = -1;
                car = new FxCar { Handle = handle };
                if (hasCar)
                {
                    state.Vehicle.Model.GetDimensions(out car.Min, out car.Max);
                    car.Height = -car.Min.Z;
                }
            }
            if (!hasCar)
            {
                return;
            }
            Vehicle v = state.Vehicle;
            car.Position = v.Position;
            car.Right = v.RightVector;
            car.Forward = v.ForwardVector;
            car.Up = v.UpVector;
            car.Velocity = v.Velocity;
            car.Speed = state.Speed;
            car.SlipAngle = state.SlipAngle;
            car.Yaw = state.YawRate * (float)(Math.PI / 180.0);
            // Stays while a wheel is off the road; a car that is far from it, as in a roll, has its own.
            if (Vector3.Dot(car.GroundUp, car.Up) < 0.9f)
            {
                car.GroundUp = car.Up;
            }
            if (On)
            {
                MeasureWheels(state);
            }
        }

        /// <summary>Finds the wheels, and the road's plane when all four are on it.</summary>
        void MeasureWheels(VehicleState state)
        {
            bool all = true;
            for (int i = 0; i < Bones.Length; i++)
            {
                contact[i] = state.Wheels[Wheels[i]].Contact;
                hubs[i] = contact[i] ? state.Vehicle.Bones[Bones[i]].Position : Vector3.Zero;
                all &= contact[i];
            }
            if (!all)
            {
                return;
            }
            // In the order of Bones: rear left, rear right, front left, front right.
            Vector3 normal = Vector3.Cross(hubs[1] + hubs[3] - hubs[0] - hubs[2], hubs[2] + hubs[3] - hubs[0] - hubs[1]);
            float length = normal.Length();
            if (length < 0.1f || Vector3.Dot(normal, car.Up) < 0.8f * length)
            {
                return;
            }
            // Over a short time, so curbs don't shake the smoke.
            float follow = 1f - (float)Math.Exp(-Game.LastFrameTime / GroundTime);
            car.GroundUp += (normal * (1f / length) - car.GroundUp) * follow;
            car.GroundUp.Normalize();
            Vector3 middle = (hubs[0] + hubs[1] + hubs[2] + hubs[3]) * 0.25f;
            car.Height += (Vector3.Dot(car.Position - middle, car.GroundUp) + DriftSmoke.WheelRadius - car.Height) * follow;
        }

        void RemoveStockSmoke(Vehicle v)
        {
            for (int i = 0; i < Bones.Length; i++)
            {
                bool front = i >= DriftSmoke.RearWheels;
                EntityBone b = v.Bones[Bones[i]];
                if (b.IsValid && (!front || smoke.FrontTires))
                {
                    Vector3 p = b.Position;
                    Function.Call(Hash.REMOVE_PARTICLE_FX_IN_RANGE, p.X, p.Y, p.Z, front || Trails.Running ? RemoveRadiusFront : RemoveRadius);
                }
            }
        }

        /// <summary>
        /// Starts accents when a drift or nitro starts, and on a near miss: nitro's while drifting, else a closer and faster
        /// one. Each event has its own cooldown.
        /// </summary>
        void TriggerAccents(VehicleState state, bool smoking, NearMissDetector nearMiss, bool firing)
        {
            if (smokingTime >= DriftAccentDelay && !driftAccented)
            {
                driftAccented = true;
                if (Game.GameTime >= driftReadyTime && accents.DriftStartShows())
                {
                    StartAccents(AccentEvent.DriftStart, -1, 0, $"{Math.Abs(state.SlipAngle):F0} deg");
                }
                driftReadyTime = Game.GameTime + DriftAccentMs;
            }
            if (nearMiss.Count > 0 && Game.GameTime >= nearMissReadyTime)
            {
                NearMissPass p = nearMiss.LastNearMiss;
                if (smoking || (p.Gap <= nearMissGap && p.RelativeSpeed >= nearMissSpeed && state.Speed >= NearMissOwnSpeed))
                {
                    nearMissReadyTime = Game.GameTime + (int)(nearMissCooldown * accents.CooldownScale * 1000f);
                    StartAccents(AccentEvent.NearMiss, -1, p.Side, $"{p.Gap:F2} m, {p.RelativeSpeed:F0} m/s");
                }
            }
            if (firing && !wasFiring && Game.GameTime >= nitroReadyTime)
            {
                nitroReadyTime = Game.GameTime + (int)(nitroCooldown * accents.CooldownScale * 1000f);
                StartAccents(AccentEvent.Nitro, -1, 0, "start");
            }
        }

        /// <summary>Starts accents; a variant of -1 is random.</summary>
        void StartAccents(AccentEvent e, int variant, int side, string cause)
        {
            if (car.Handle == 0)
            {
                return;
            }
            if (variant < 0)
            {
                variant = accents.PickVariant(e);
            }
            lastEvent = $"{e} {variant + 1}, {cause}";
            if (!accents.Busy && wingFrame < 0)
            {
                // Nothing is shown that this would cut short: draw at once.
                accentTime = 1f / accentFps;
            }
            accents.Start(e, variant, side);
        }

        /// <summary>Changes accents and wings accentFps times a second; wings open and beat while wingsOpen, then fold.</summary>
        void UpdateAccents(bool hasCar, bool wingsOpen, float dt)
        {
            float interval = 1f / accentFps;
            accentTime += dt;
            if (accentTime < interval)
            {
                return;
            }
            accentTime = Math.Min(accentTime - interval, interval);
            accents.Step(hasCar, car, accentFps);
            if (wingsOpen)
            {
                if (wingFrame < 0)
                {
                    wingColor = random.Next(2);
                }
                wingFrame = wingFrame < WingFrames - 1 ? wingFrame + 1 : WingFrames - 2;
            }
            else if (wingFrame >= 0)
            {
                wingFrame = Math.Min(wingFrame, WingFrames - 2) - 1;
            }
        }

        void Draw()
        {
            camera = Function.Call<Vector3>(Hash.GET_FINAL_RENDERED_CAM_COORD);
            Vector3 rotation = Function.Call<Vector3>(Hash.GET_FINAL_RENDERED_CAM_ROT, 2);
            double pitch = rotation.X * Math.PI / 180.0, yaw = rotation.Z * Math.PI / 180.0;
            forward = new Vector3((float)(-Math.Sin(yaw) * Math.Cos(pitch)), (float)(Math.Cos(yaw) * Math.Cos(pitch)), (float)Math.Sin(pitch));
            right = new Vector3((float)Math.Cos(yaw), (float)Math.Sin(yaw), 0f);
            up = Vector3.Cross(right, forward);
            view = new FxView { Camera = camera, Forward = forward, Right = right, Up = up };
            if (car.Handle != 0)
            {
                view.SetCar(car);
            }

            AddVisible(smoke.Puffs);
            AddVisible(cloud);
            drawn.Sort((a, b) => b.Distance.CompareTo(a.Distance));
            if (drawn.Count > MaxDrawn)
            {
                // The farthest are left out.
                drawn.RemoveRange(0, drawn.Count - MaxDrawn);
            }

            // Triangles show in the order sent: every outline first gives the cloud one outline, and accents come last.
            float brightness = Brightness();
            if (outline)
            {
                foreach (Puff p in drawn)
                {
                    DrawPuff(p, inkName, Ink);
                }
            }
            foreach (Puff p in drawn)
            {
                DrawPuff(p, puffsName, Dim(palette.At(DriftSmoke.Smooth((p.Shade - ColorFrom) / (ColorTo - ColorFrom))), brightness));
            }
            DrawWings(brightness);
            // In the car's frame, the camera is behind it.
            bool behind = car.Handle != 0 && Vector3.Dot(camera - car.Position, car.Forward) < car.Min.Y;
            foreach (Accent a in accents.Accents)
            {
                float depth = Vector3.Dot(a.Position - camera, forward);
                if (depth > CameraNear)
                {
                    // Accents fall behind, some of them past the camera: they shrink before they fill the screen.
                    float scale = (a.OnTop && behind ? OnTopDistance : 1f), near = Clamp((depth - CameraNear) / (AccentFar - CameraNear), 0f, 1f);
                    Quad(accentsName, Dim(palette.Accents[a.Color], brightness), camera + (a.Position - camera) * scale, a.Size / 2f * scale * near,
                        DriftAccents.AngleOf(a, right, up), a.Frame, a.Kind, AccentCells, AccentAtlasSize);
                }
            }
        }

        /// <summary>Wings to both sides of the car, flat across it, as seen best from behind.</summary>
        void DrawWings(float brightness)
        {
            // Not in a driftfx.ytd packed before there were wings; a missing texture is 4 x 4.
            if (wingFrame < 0 || Function.Call<Vector3>(Hash.GET_TEXTURE_RESOLUTION, Dict, "wings").X <= 4f)
            {
                return;
            }
            Vector3 max = car.Max, carUp = car.Up;
            Color color = Dim(palette.Accents[wingColor], brightness);
            float insetU = 0.5f / WingAtlasWidth, insetV = 0.5f / WingAtlasHeight;
            int column = wingFrame % WingCells, row = wingFrame / WingCells;
            float u0 = (float)column / WingCells + insetU, u1 = (column + 1f) / WingCells - insetU;
            float v0 = (float)row / WingCells + insetV, v1 = (row + 1f) / WingCells - insetV;
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 root = car.At(side * (max.X + WingX), WingY, max.Z + WingZ);
                Vector3 across = car.Right * (side * WingWidth);
                Vector3 top = root + carUp * (WingRoot * WingHeight), bottom = top - carUp * WingHeight;
                // Only counterclockwise triangles show.
                if (Vector3.Dot(Vector3.Cross(across, carUp), camera - root) > 0f)
                {
                    Face(wingsName, color, top, top + across, bottom, bottom + across, u0, v0, u1, v1);
                }
                else
                {
                    Face(wingsName, color, top + across, top, bottom + across, bottom, u1, v0, u0, v1);
                }
            }
        }

        /// <summary>1 by day to nightBrightness at night.</summary>
        float Brightness() => nightBrightness + (1f - nightBrightness) * Daylight();

        /// <summary>1 by day to 0 at night.</summary>
        static float Daylight()
        {
            float hour = Function.Call<int>(Hash.GET_CLOCK_HOURS) + Function.Call<int>(Hash.GET_CLOCK_MINUTES) / 60f;
            return Math.Min(Clamp((hour - Dawn) / Twilight, 0f, 1f), Clamp((Dusk + Twilight - hour) / Twilight, 0f, 1f));
        }

        static Color Dim(Color c, float k) => Color.FromArgb((int)(c.R * k), (int)(c.G * k), (int)(c.B * k));

        void AddVisible(List<Puff> source)
        {
            foreach (Puff p in source)
            {
                p.Distance = Vector3.Dot(p.Position - camera, forward);
                if (p.Distance > 0f && (p.Position - camera).Length() > CameraNear)
                {
                    drawn.Add(p);
                }
            }
        }

        void DrawPuff(Puff p, IntPtr texture, Color color)
        {
            float half = smoke.HalfWidth(p, ref view) / Cover;
            smoke.Axes(p, ref view, out Vector3 x, out Vector3 y);
            int cell = p.Variant * DriftSmoke.Frames + DriftSmoke.Frame(p);
            Cell(texture, color, p.Position, x * half, y * half, cell % Cells, cell / Cells, Cells, AtlasSize, p.Mirror);
        }

        /// <summary>A cell of an atlas on a square facing the camera.</summary>
        void Quad(IntPtr texture, Color color, Vector3 center, float half, float degrees, int column, int row, int cells, float atlasSize)
        {
            double angle = degrees * Math.PI / 180.0;
            float sin = (float)Math.Sin(angle) * half, cos = (float)Math.Cos(angle) * half;
            Cell(texture, color, center, right * cos + up * sin, up * cos - right * sin, column, row, cells, atlasSize, false);
        }

        /// <summary>A cell of an atlas on a parallelogram, with its edges from the center to the right and up.</summary>
        void Cell(IntPtr texture, Color color, Vector3 center, Vector3 x, Vector3 y, int column, int row, int cells, float atlasSize, bool mirror)
        {
            float inset = 0.5f / atlasSize;
            float u0 = (float)column / cells + inset, u1 = (column + 1f) / cells - inset;
            float v0 = (float)row / cells + inset, v1 = (row + 1f) / cells - inset;
            if (mirror)
            {
                (u0, u1) = (u1, u0);
            }
            Face(texture, color, center - x + y, center + x + y, center - x - y, center + x - y, u0, v0, u1, v1);
        }

        /// <summary>A textured rectangle, as two triangles counterclockwise from its front.</summary>
        void Face(IntPtr texture, Color color, Vector3 topLeft, Vector3 topRight, Vector3 bottomLeft, Vector3 bottomRight, float u0, float v0, float u1, float v1)
        {
            Triangle(texture, color, topLeft, u0, v0, bottomRight, u1, v1, topRight, u1, v0);
            Triangle(texture, color, topLeft, u0, v0, bottomLeft, u0, v1, bottomRight, u1, v1);
        }

        void Triangle(IntPtr texture, Color color, Vector3 a, float ua, float va, Vector3 b, float ub, float vb, Vector3 c, float uc, float vc)
        {
            if (triangles >= MaxTriangles)
            {
                return;
            }
            Set(0, a);
            Set(3, b);
            Set(6, c);
            args[9] = (int)color.R;
            args[10] = (int)color.G;
            args[11] = (int)color.B;
            args[12] = 255;
            args[13] = dictName;
            args[14] = texture;
            SetUv(15, ua, va);
            SetUv(18, ub, vb);
            SetUv(21, uc, vc);
            Function.Call(Hash.DRAW_TEXTURED_POLY, args);
            triangles++;
        }

        void Set(int i, Vector3 v)
        {
            args[i] = v.X;
            args[i + 1] = v.Y;
            args[i + 2] = v.Z;
        }

        void SetUv(int i, float u, float v)
        {
            args[i] = u;
            args[i + 1] = v;
            args[i + 2] = 0f;
        }

        /// <summary>Frame rate, and this class's time per frame, averaged over half a second.</summary>
        void Measure(double start)
        {
            double now = clock.Elapsed.TotalSeconds;
            scriptTime += now - start;
            windowFrames++;
            if (now - windowStart >= 0.5)
            {
                fps = (float)(windowFrames / (now - windowStart));
                scriptMs = (float)(scriptTime / windowFrames * 1000.0);
                windowStart = now;
                windowFrames = 0;
                scriptTime = 0.0;
            }
        }

        void DrawInfo(bool smoking)
        {
            text.Caption = $"{fps:F0} FPS   script {scriptMs:F2} ms   {drawn.Count} of {smoke.Puffs.Count + cloud.Count} puffs   {accents.Accents.Count} accents, last {lastEvent}   {triangles} triangles"
                + (smoking ? "   ~y~drifting" : "") + (smoke.IsBursting ? "   ~r~burst" : "") + (wind.Gust > 0.1f ? "   ~b~gust" : "") + "   ~s~trails " + Trails.Status;
            text.Position = new PointF(500f, 10f);
            text.Draw();
        }

        static float Clamp(float x, float low, float high) => x < low ? low : x > high ? high : x;

        public void Dispose()
        {
            Trails.Stop();
            if (requested)
            {
                Function.Call(Hash.SET_STREAMED_TEXTURE_DICT_AS_NO_LONGER_NEEDED, Dict);
            }
            foreach (IntPtr name in new[] { dictName, puffsName, inkName, accentsName, wingsName })
            {
                Marshal.FreeHGlobal(name);
            }
            dictName = puffsName = inkName = accentsName = wingsName = IntPtr.Zero;
        }
    }
}
