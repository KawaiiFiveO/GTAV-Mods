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

    /// <summary>What a burst of accents is for, which sets its place.</summary>
    enum AccentEvent { DriftStart, NearMiss, Nitro }

    /// <summary>
    /// Cartoon effects, after NFS Unbound's: while drifting, puffs of smoke with ink outlines from the tires, which burst to
    /// the sides on a near miss; short bursts of accents when a drift or nitro starts and on near misses; and wings on
    /// jumps. Drawn as textured triangles in the world from driftfx.ytd. build_driftfx_textures.py draws the textures and
    /// simulates the same smoke for its previews.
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
        const int MaxAccents = 20, WingTriangles = 4, MaxDrawn = (MaxTriangles - 2 * MaxAccents - WingTriangles) / 4;
        /// <summary>Most puffs, with those behind the camera.</summary>
        const int MaxPuffs = 220;

        // Puff atlas, as in build_driftfx_textures.py: Cover is a puff's radius over its cell's half width.
        const int Cells = 8, Variants = 4, Frames = 16;
        const float AtlasSize = 2048f, Cover = 0.78f;
        // Accent atlas: a row for each kind.
        const int AccentCells = 4, AccentFrames = 4, Cross = 0, Scribble = 1, Sparks = 2, Streak = 3;
        const float AccentAtlasSize = 512f;
        // Wing atlas: the right wing's frames, two opening and two spread, which take turns while in the air.
        const int WingFrames = 4, WingCells = 2;
        const float WingAtlasWidth = 2048f, WingAtlasHeight = 1024f;
        /// <summary>Wing cell's size, meters, and how far down it the top of the wing is; and that point's place: beside the car's side, ahead of its center, and above its roof.</summary>
        const float WingWidth = 3.3f, WingHeight = 1.65f, WingRoot = 0.45f, WingX = 0f, WingY = -0.4f, WingZ = 0.1f;

        // Smoke, seconds and meters.
        const float SmokeLife = 1.2f, SizeNew = 0.25f, SizeOld = 2f, Growth = 1.7f, Spacing = 0.5f, HoldTime = 0.25f;
        /// <summary>
        /// Above this speed, m/s, puffs grow and change color faster in proportion, so both happen over the same distance
        /// behind the tires, before the puffs pass the camera.
        /// </summary>
        const float PaceSpeed = 12f;
        /// <summary>Part of the life over which the color changes from new to old, at PaceSpeed or less.</summary>
        const float ColorFrom = 0.1f, ColorTo = 0.36f;
        /// <summary>Part of the car's velocity a puff starts with, how fast it loses that, 1/s, and its rise, m/s.</summary>
        const float CarVelocity = 0.25f, Drag = 3f, Rise = 0.7f;
        /// <summary>Random speed to each side, m/s, half of it upward; random part of the size; and largest random angle.</summary>
        const float Spread = 1.4f, SizeVariety = 0.3f, MaxAngle = 30f;
        // Size from SizeLow to SizeHigh over the slide angle, degrees, and again over the speed, m/s.
        const float SizeLow = 0.85f, SizeHigh = 1.15f, SlipLow = 15f, SlipHigh = 45f, SpeedLow = 8f, SpeedHigh = 25f;
        // Front tires, against the rear: a thin string of small puffs, at most FrontTrail m long.
        const float FrontSize = 0.5f, FrontSpacing = 0.7f, FrontSpread = 0.35f, FrontTrail = 4.5f;
        // Burst: how long new puffs take part, the time a puff takes to swell, its speed away from the car's path and up,
        // m/s, the random range of the first, the part of the car's velocity it gains, and the part of the life by which it
        // has the burst's full size, so the smoke stays thin at the tires.
        const float BurstTime = 0.7f, BurstSwell = 0.15f, BurstOut = 12f, BurstUp = 1.2f, BurstLow = 0.55f, BurstHigh = 1.15f;
        const float BurstCarry = 0.3f, BurstAge = 0.3f;
        const int TestBurstMs = 2000;
        /// <summary>From the wheel's center down to a new puff's center.</summary>
        const float WheelDrop = 0.2f;
        /// <summary>A wheel that moved farther in one frame was teleported.</summary>
        const float MaxStep = 10f;
        /// <summary>Puffs shrink from CameraFar to nothing at CameraNear.</summary>
        const float CameraNear = 1f, CameraFar = 4.5f;
        /// <summary>
        /// Range around each wheel's center in which the game's tire smoke is removed; less at the front, to keep the
        /// engine's smoke.
        /// </summary>
        const float RemoveRadius = 1f, RemoveRadiusFront = 0.5f;
        // Brightness falls from Dusk to Dusk + Twilight, and rises from Dawn to Dawn + Twilight, hours.
        const float Dawn = 5.5f, Dusk = 19f, Twilight = 1.5f;
        /// <summary>How long to wait for driftfx.ytd to load before taking it as not installed.</summary>
        const int MissingAfterMs = 5000;

        /// <summary>New accents in each drawing of a burst, by AccentEvent.</summary>
        static readonly int[][] AccentCounts = { new[] { 4, 3, 2 }, new[] { 4, 3, 3 }, new[] { 10, 5 } };
        /// <summary>Largest random angle, and its part that changes with each drawing, degrees.</summary>
        const float AccentAngle = 40f, AccentJitter = 14f;
        /// <summary>
        /// Accents that the ground must not hide are drawn at this part of their distance from the camera, and as much smaller:
        /// they look the same, but are above the ground.
        /// </summary>
        const float OnTopDistance = 0.4f;
        /// <summary>Crosses among the accents of a near miss; the others are sparks.</summary>
        const double CrossChance = 0.75;
        /// <summary>Drift time before its accents, so short slides have none, and least time between those of two drifts.</summary>
        const float DriftAccentDelay = 0.2f;
        const int DriftAccentMs = 2000;
        /// <summary>Least speed for the accents of a near miss when not drifting, m/s.</summary>
        const float NearMissOwnSpeed = 12f;

        // Test cloud: puffs, distance ahead of the player, and half its size.
        const int CloudPuffs = 75;
        const float CloudDistance = 8f, CloudWidth = 2.5f, CloudHeight = 1f;

        static readonly Color Ink = Color.FromArgb(0x08, 0x07, 0x08);
        /// <summary>Wheels that smoke, the RearWheels rear ones first; left wheels have even indexes.</summary>
        static readonly string[] Bones = { "wheel_lr", "wheel_rr", "wheel_lf", "wheel_rf" };
        static readonly int[] Wheels = { VehicleState.LR, VehicleState.RR, VehicleState.LF, VehicleState.RF };
        const int RearWheels = 2;

        static readonly float[] Scales = { 1f, 1.25f, 1.5f, 0.5f, 0.75f }, BurstSizes = { 1.4f, 1.6f, 1.8f, 1f, 1.2f }, Nights = { 0.75f, 1f, 0.35f, 0.5f };
        static readonly int[] FrameRates = { 8, 10, 12, 6 };

        sealed class Puff
        {
            public Vector3 Position, Velocity;
            /// <summary>Age and life, seconds.</summary>
            public float Time, Life = SmokeLife;
            /// <summary>How much faster than its age it grows and changes color, 1 or more.</summary>
            public float Pace = 1f;
            public float Scale, Angle, Distance;
            /// <summary>Swelling from a burst, 0 to 1, once Bursting.</summary>
            public float Burst;
            public int Variant;
            /// <summary>Side of the car it came from: -1 left, 1 right.</summary>
            public int Side;
            public bool Mirror, Bursting;

            /// <summary>Progress of growth and color, 0 to 1.</summary>
            public float Grown => Math.Min(1f, Time * Pace / SmokeLife);
        }

        struct WheelTrail
        {
            public bool Valid;
            public Vector3 Last;
            /// <summary>Distance since the last puff.</summary>
            public float Carried;
        }

        /// <summary>A drawing that moves with the car. It changes only accentFps times a second, as if animated by hand.</summary>
        sealed class Accent
        {
            /// <summary>Place in the car's frame, and its change from drawing to drawing.</summary>
            public Vector3 Offset, Move;
            /// <summary>Where it points, in the car's frame, or zero to use Angle.</summary>
            public Vector3 Direction;
            /// <summary>Width, and its scale from drawing to drawing.</summary>
            public float Size, Grow = 1f;
            public float Angle, Jitter;
            public int Kind, Frame, Color;
            /// <summary>Not hidden by the ground, while the camera is behind the car.</summary>
            public bool OnTop;
        }

        sealed class AccentBurst
        {
            public AccentEvent Event;
            /// <summary>Side of the car of a near miss: -1 left, 1 right.</summary>
            public int Side;
            /// <summary>Drawings so far.</summary>
            public int Step;
        }

        /// <summary>Puffs from the tires, oldest first.</summary>
        readonly List<Puff> puffs = new List<Puff>();
        readonly List<Puff> cloud = new List<Puff>();
        readonly List<Puff> drawn = new List<Puff>();
        readonly List<Accent> accents = new List<Accent>();
        readonly List<AccentBurst> accentBursts = new List<AccentBurst>();
        readonly WheelTrail[] trails = new WheelTrail[Bones.Length];
        readonly Random random = new Random();
        readonly TextElement text = new TextElement("", PointF.Empty, 0.32f, Color.White, GTA.UI.Font.ChaletLondon) { Shadow = true, Outline = true };

        // Native arguments, reused: a frame can have hundreds of triangles. The names stay allocated until Dispose.
        readonly InputArgument[] args = new InputArgument[24];
        IntPtr dictName = Marshal.StringToHGlobalAnsi(Dict), accentsName = Marshal.StringToHGlobalAnsi("accents"), wingsName = Marshal.StringToHGlobalAnsi("wings");
        IntPtr puffsName = Marshal.StringToHGlobalAnsi("puffs"), inkName = Marshal.StringToHGlobalAnsi("puffs_ink");

        Vehicle holdVehicle;
        float holdLeft, burstLeft, accentTime;
        int nextTestBurst;

        /// <summary>Car that accents and wings are on, or null.</summary>
        Vehicle accentCar;
        bool wasFiring;
        /// <summary>Time the car has smoked without a break, seconds; its accents have shown.</summary>
        float smokingTime;
        bool driftAccented;
        /// <summary>Game time from which accents of each event may show again, ms.</summary>
        int driftReadyTime, nearMissReadyTime, nitroReadyTime;
        /// <summary>Last accents' event, for the test.</summary>
        string lastEvent = "none";
        /// <summary>Wings' frame, or -1 for none.</summary>
        int wingFrame = -1;

        bool requested, missing, missingNotified;
        int requestTime;

        Vector3 camera, forward, right, up;
        int triangles;

        readonly Stopwatch clock = Stopwatch.StartNew();
        double windowStart, scriptTime;
        int windowFrames;
        float fps, scriptMs;

        /// <summary>In-game switch; [DriftFx] Enabled at game start.</summary>
        public bool On { get; private set; }
        DriftPalette[] palettes = DriftPalette.Presets;
        DriftPalette palette = DriftPalette.Presets[0];
        bool outline = true, frontTires = true, burst = true, showAccents = true, showWings = true, hideStockSmoke = true;
        float nitroCooldown = 3f, nearMissCooldown = 3f, nearMissGap = 0.5f, nearMissSpeed = 15f;
        float size = 1f, density = 1f, burstSize = 1.4f, burstSpread = 1f, nightBrightness = 0.75f;
        int accentFps = 8;
        /// <summary>Test: bursts every TestBurstMs of a drift.</summary>
        bool testBursts;
        /// <summary>Test: wings with no jump; and the next accents to play.</summary>
        bool testWings;
        AccentEvent testEvent;

        public string PaletteName => palette.Name;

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
            size = Clamp(ini.GetValue("DriftFx", "Size", 1f), 0.1f, 3f);
            density = Clamp(ini.GetValue("DriftFx", "Density", 1f), 0.1f, 2f);
            nightBrightness = Clamp(ini.GetValue("DriftFx", "NightBrightness", 0.75f), 0f, 1f);
            frontTires = ini.GetValue("DriftFx", "FrontTires", true);
            burst = ini.GetValue("DriftFx", "Burst", true);
            burstSize = Clamp(ini.GetValue("DriftFx", "BurstSize", 1.4f), 0.5f, 4f);
            burstSpread = Clamp(ini.GetValue("DriftFx", "BurstSpread", 1f), 0f, 3f);
            showAccents = ini.GetValue("DriftFx", "Accents", true);
            nitroCooldown = Math.Max(0f, ini.GetValue("DriftFx", "NitroAccentCooldown", 3f));
            nearMissCooldown = Math.Max(0f, ini.GetValue("DriftFx", "NearMissAccentCooldown", 3f));
            nearMissGap = ini.GetValue("DriftFx", "NearMissAccentGap", 0.5f);
            nearMissSpeed = ini.GetValue("DriftFx", "NearMissAccentSpeed", 15f);
            showWings = ini.GetValue("DriftFx", "Wings", true);
            accentFps = Math.Max(1, Math.Min(60, ini.GetValue("DriftFx", "AccentFps", 8)));
            hideStockSmoke = ini.GetValue("DriftFx", "HideStockSmoke", true);
        }

        /// <summary>Menu with settings to try while driving, and test helpers.</summary>
        public DriftMenu BuildTestMenu()
        {
            var m = new DriftMenu("Drift effects test");
            m.AddToggle("Burst every 2 s", "While drifting, with no traffic needed.", () => testBursts, on => testBursts = on);
            m.AddAction(() => "Burst size: " + Percent(burstSize), "Size of the puffs in a burst.", () => burstSize = Next(BurstSizes, burstSize), false);
            m.AddAction(() => "Burst spread: " + Percent(burstSpread), "How far a burst goes to the sides.", () => burstSpread = Next(Scales, burstSpread), false);
            m.AddToggle("Front tires", "Thin smoke from the front tires.", () => frontTires, on => frontTires = on);
            m.AddAction(() => "Size: " + Percent(size), "Size of the puffs.", () => size = Next(Scales, size), false);
            m.AddAction(() => "Density: " + Percent(density), "Number of puffs.", () => density = Next(Scales, density), false);
            m.AddToggle("Accents", "Short bursts of crosses, scribbles, and sparks when a drift or nitro starts, and on near misses.", () => showAccents, on => showAccents = on);
            m.AddAction(() => "Play accents: " + testEvent, "Plays these accents on the car, then goes to the next.", PlayTestAccents, false);
            m.AddToggle("Wings", "Wings on jumps.", () => showWings, on => showWings = on);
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

        public void NextPalette() => palette = Next(palettes, palette);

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
            StartAccents(testEvent, random.Next(2) == 0 ? -1 : 1, "test");
            testEvent = (AccentEvent)(((int)testEvent + 1) % 3);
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
                Puff p = NewPuff(center + new Vector3(Signed() * CloudWidth, Signed() * CloudWidth, Signed() * CloudHeight), Vector3.Zero, 1f);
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

        Puff NewPuff(Vector3 position, Vector3 velocity, float scale) => new Puff
        {
            Position = position,
            Velocity = velocity,
            Scale = scale * (1f + SizeVariety * Signed()),
            Angle = MaxAngle * Signed(),
            Variant = random.Next(Variants),
            Mirror = random.Next(2) == 0,
        };

        /// <summary>Moves and draws the effects for this frame; showInfo shows measurements at the top of the screen.</summary>
        public void Update(VehicleState state, bool hasCar, DriftDetector drift, NearMissDetector nearMiss, AirDetector air, bool firing, bool showInfo)
        {
            double start = clock.Elapsed.TotalSeconds;
            float dt = Game.LastFrameTime;
            bool loaded = (On || testWings || cloud.Count > 0 || puffs.Count > 0 || accents.Count + accentBursts.Count > 0 || wingFrame >= 0) && LoadTextures();
            Move(dt);

            // Brief wheel lifts don't end the drift.
            bool sameCar = hasCar && holdVehicle != null && holdVehicle.Handle == state.Vehicle.Handle;
            if (hasCar && drift.Active)
            {
                holdVehicle = state.Vehicle;
                holdLeft = HoldTime;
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
            UpdateBurst(state, smoking, nearMiss, dt);
            Emit(state, smoking);
            SetAccentCar(hasCar ? state.Vehicle : null);
            smokingTime = smoking ? smokingTime + dt : 0f;
            driftAccented &= smoking;
            if (On && loaded && showAccents)
            {
                TriggerAccents(state, smoking, nearMiss, firing);
            }
            wasFiring = firing;
            UpdateAccents(loaded && (testWings || (On && showWings && air.Active)), dt);

            triangles = 0;
            drawn.Clear();
            if (loaded && (puffs.Count + cloud.Count + accents.Count > 0 || wingFrame >= 0))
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

        void Move(float dt)
        {
            float slow = (float)Math.Exp(-Drag * dt);
            foreach (Puff p in puffs)
            {
                p.Time += dt;
                p.Position += (p.Velocity + new Vector3(0f, 0f, Rise)) * dt;
                p.Velocity *= slow;
                if (p.Bursting)
                {
                    p.Burst = Math.Min(1f, p.Burst + dt * p.Pace / BurstSwell);
                }
            }
            puffs.RemoveAll(p => p.Time >= p.Life);
        }

        /// <summary>Starts a burst: every puff from the tires swells and flies to the sides, and so do new ones for BurstTime.</summary>
        void UpdateBurst(VehicleState state, bool smoking, NearMissDetector nearMiss, float dt)
        {
            burstLeft = smoking ? Math.Max(0f, burstLeft - dt) : 0f;
            bool test = testBursts && Game.GameTime >= nextTestBurst;
            if (!smoking || !(test || (burst && nearMiss.Count > 0)))
            {
                return;
            }
            nextTestBurst = Game.GameTime + TestBurstMs;
            burstLeft = BurstTime;
            foreach (Puff p in puffs)
            {
                StartBurst(p, state.Vehicle.Velocity);
            }
        }

        void StartBurst(Puff p, Vector3 carVelocity)
        {
            if (p.Bursting)
            {
                return;
            }
            p.Bursting = true;
            float speed = (float)Math.Sqrt(carVelocity.X * carVelocity.X + carVelocity.Y * carVelocity.Y);
            // Away from the car's path, so the view ahead stays clear, and along with the car, so the burst stays in view.
            Vector3 outward = speed > 0f ? new Vector3(carVelocity.Y, -carVelocity.X, 0f) * (p.Side / speed) : Vector3.Zero;
            p.Velocity += outward * (BurstOut * burstSpread * Between(BurstLow, BurstHigh)) + carVelocity * BurstCarry + new Vector3(0f, 0f, BurstUp);
        }

        /// <summary>Puffs along the way that each wheel moved on the ground.</summary>
        void Emit(VehicleState state, bool on)
        {
            // Farther apart at high speed, so puffs reach the end of their life before there are MaxPuffs.
            float rearSpacing = on ? Math.Max(Spacing / density, state.Speed * SmokeLife * (RearWheels + 0.3f) / MaxPuffs) : Spacing;
            for (int i = 0; i < trails.Length; i++)
            {
                ref WheelTrail trail = ref trails[i];
                bool front = i >= RearWheels;
                int side = i % 2 == 0 ? -1 : 1;
                // The car slides over the smoke of the front wheel it moves toward, and the smoke would show through the body.
                bool covered = front && side * state.SlipAngle > 0f;
                if (!on || (front && !frontTires) || covered || !state.Wheels[Wheels[i]].Contact)
                {
                    trail.Valid = false;
                    continue;
                }
                Vector3 position = state.Vehicle.Bones[Bones[i]].Position - new Vector3(0f, 0f, WheelDrop);
                Vector3 step = position - trail.Last;
                float length = step.Length();
                if (!trail.Valid || length > MaxStep)
                {
                    trail = new WheelTrail { Valid = true, Last = position };
                    continue;
                }
                float spacing = rearSpacing * (front ? FrontSpacing : 1f);
                float spread = Spread * (front ? FrontSpread : 1f);
                float life = front ? Math.Min(SmokeLife, FrontTrail / Math.Max(1f, state.Speed)) : SmokeLife;
                float scale = Ramp(Math.Abs(state.SlipAngle), SlipLow, SlipHigh) * Ramp(state.Speed, SpeedLow, SpeedHigh) * (front ? FrontSize : 1f);
                Vector3 carVelocity = state.Vehicle.Velocity;
                float next = Math.Max(0f, spacing - trail.Carried);
                for (; next < length; next += spacing)
                {
                    var scatter = new Vector3(Signed() * spread, Signed() * spread, Between(0f, spread / 2f));
                    Puff p = NewPuff(trail.Last + step * (next / length), carVelocity * CarVelocity + scatter, scale);
                    p.Life = life;
                    p.Pace = Math.Max(1f, state.Speed / PaceSpeed);
                    p.Side = side;
                    if (burstLeft > 0f)
                    {
                        StartBurst(p, carVelocity);
                    }
                    puffs.Add(p);
                }
                trail.Carried = length - (next - spacing);
                trail.Last = position;
            }
            if (puffs.Count > MaxPuffs)
            {
                puffs.RemoveRange(0, puffs.Count - MaxPuffs);
            }
        }

        static float Ramp(float x, float low, float high) => SizeLow + (SizeHigh - SizeLow) * Clamp((x - low) / (high - low), 0f, 1f);

        void RemoveStockSmoke(Vehicle v)
        {
            for (int i = 0; i < Bones.Length; i++)
            {
                bool front = i >= RearWheels;
                EntityBone b = v.Bones[Bones[i]];
                if (b.IsValid && (!front || frontTires))
                {
                    Vector3 p = b.Position;
                    Function.Call(Hash.REMOVE_PARTICLE_FX_IN_RANGE, p.X, p.Y, p.Z, front ? RemoveRadiusFront : RemoveRadius);
                }
            }
        }

        /// <summary>Accents and wings don't move over to another car.</summary>
        void SetAccentCar(Vehicle car)
        {
            if (car == null || accentCar == null || car.Handle != accentCar.Handle)
            {
                accents.Clear();
                accentBursts.Clear();
                wingFrame = -1;
            }
            accentCar = car;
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
                if (Game.GameTime >= driftReadyTime)
                {
                    StartAccents(AccentEvent.DriftStart, 0, $"{Math.Abs(state.SlipAngle):F0} deg");
                }
                driftReadyTime = Game.GameTime + DriftAccentMs;
            }
            if (nearMiss.Count > 0 && Game.GameTime >= nearMissReadyTime)
            {
                NearMissPass p = nearMiss.LastNearMiss;
                if (smoking || (p.Gap <= nearMissGap && p.RelativeSpeed >= nearMissSpeed && state.Speed >= NearMissOwnSpeed))
                {
                    nearMissReadyTime = Game.GameTime + (int)(nearMissCooldown * 1000f);
                    StartAccents(AccentEvent.NearMiss, p.Side, $"{p.Gap:F2} m, {p.RelativeSpeed:F0} m/s");
                }
            }
            if (firing && !wasFiring && Game.GameTime >= nitroReadyTime)
            {
                nitroReadyTime = Game.GameTime + (int)(nitroCooldown * 1000f);
                StartAccents(AccentEvent.Nitro, 0, "start");
            }
        }

        void StartAccents(AccentEvent e, int side, string cause)
        {
            if (accentCar == null)
            {
                return;
            }
            lastEvent = e + ", " + cause;
            if (accents.Count + accentBursts.Count == 0 && wingFrame < 0)
            {
                // Nothing is shown that this would cut short: draw at once.
                accentTime = 1f / accentFps;
            }
            accentBursts.Add(new AccentBurst { Event = e, Side = side });
        }

        /// <summary>Changes accents and wings accentFps times a second; wings open and beat while wingsOpen, then fold.</summary>
        void UpdateAccents(bool wingsOpen, float dt)
        {
            float interval = 1f / accentFps;
            accentTime += dt;
            if (accentTime < interval)
            {
                return;
            }
            accentTime = Math.Min(accentTime - interval, interval);
            foreach (Accent a in accents)
            {
                a.Frame++;
                a.Offset += a.Move;
                a.Size *= a.Grow;
                a.Jitter = AccentJitter * Signed();
            }
            accents.RemoveAll(a => a.Frame >= AccentFrames);
            if (accentCar == null)
            {
                return;
            }
            foreach (AccentBurst b in accentBursts)
            {
                int count = AccentCounts[(int)b.Event][b.Step];
                for (int i = 0; i < count && accents.Count < MaxAccents; i++)
                {
                    accents.Add(NewAccent(b, (float)i / count));
                }
                b.Step++;
            }
            accentBursts.RemoveAll(b => b.Step >= AccentCounts[(int)b.Event].Length);
            if (wingsOpen)
            {
                wingFrame = wingFrame < WingFrames - 1 ? wingFrame + 1 : WingFrames - 2;
            }
            else if (wingFrame >= 0)
            {
                wingFrame = Math.Min(wingFrame, WingFrames - 2) - 1;
            }
        }

        /// <summary>
        /// A new accent, with part, 0 to 1, its place among those of its drawing. Drift start: scribbles beside a rear wheel.
        /// Near miss: large crosses, and sparks, along the side of the other car. Nitro: streaks all around the rear bumper
        /// that point outward, and fly back and grow.
        /// </summary>
        Accent NewAccent(AccentBurst b, float part)
        {
            accentCar.Model.GetDimensions(out Vector3 min, out Vector3 max);
            float middle = (min.Z + max.Z) / 2f, side = b.Side != 0 ? b.Side : random.Next(2) == 0 ? -1f : 1f;
            var a = new Accent { Angle = AccentAngle * Signed(), Color = random.Next(2) };
            switch (b.Event)
            {
                case AccentEvent.NearMiss:
                    a.Kind = random.NextDouble() < CrossChance ? Cross : Sparks;
                    a.Size = Between(0.5f, 0.9f);
                    a.Offset = new Vector3(side * (max.X + Between(0.2f, 1.8f)), Between(min.Y * 0.9f, max.Y * 0.8f), middle + Between(-0.2f, 0.9f));
                    a.Move = new Vector3(side * Between(0.1f, 0.35f), Between(-0.2f, 0f), Between(0f, 0.12f));
                    break;
                case AccentEvent.Nitro:
                    double angle = 2.0 * Math.PI * (part + 0.06f * Signed());
                    float x = (float)Math.Cos(angle), z = (float)Math.Sin(angle);
                    a.Kind = Streak;
                    a.OnTop = true;
                    a.Size = Between(0.6f, 1f);
                    a.Grow = 1.2f;
                    a.Direction = new Vector3(x, 0f, z);
                    a.Offset = new Vector3(x * max.X, min.Y - 0.1f, middle + z * 0.45f);
                    a.Move = new Vector3(x * 0.22f, -Between(0.3f, 0.6f), z * 0.16f);
                    break;
                default:
                    a.Kind = Scribble;
                    a.Size = Between(0.35f, 0.65f);
                    a.Offset = new Vector3(side * (max.X + Between(0.05f, 0.5f)), min.Y * 0.6f - Between(0f, 1f), middle + Between(-0.3f, 0.3f));
                    a.Move = new Vector3(side * Between(0.05f, 0.18f), Between(-0.12f, 0f), Between(0f, 0.08f));
                    break;
            }
            return a;
        }

        void Draw()
        {
            camera = Function.Call<Vector3>(Hash.GET_FINAL_RENDERED_CAM_COORD);
            Vector3 rotation = Function.Call<Vector3>(Hash.GET_FINAL_RENDERED_CAM_ROT, 2);
            double pitch = rotation.X * Math.PI / 180.0, yaw = rotation.Z * Math.PI / 180.0;
            forward = new Vector3((float)(-Math.Sin(yaw) * Math.Cos(pitch)), (float)(Math.Cos(yaw) * Math.Cos(pitch)), (float)Math.Sin(pitch));
            right = new Vector3((float)Math.Cos(yaw), (float)Math.Sin(yaw), 0f);
            up = Vector3.Cross(right, forward);

            AddVisible(puffs);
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
                DrawPuff(p, puffsName, Dim(palette.At(Smooth((p.Grown - ColorFrom) / (ColorTo - ColorFrom))), brightness));
            }
            if (accentCar != null && (accents.Count > 0 || wingFrame >= 0))
            {
                DrawWings(brightness);
                accentCar.Model.GetDimensions(out Vector3 min, out Vector3 _);
                bool behind = accentCar.GetPositionOffset(camera).Y < min.Y;
                foreach (Accent a in accents)
                {
                    Vector3 position = accentCar.GetOffsetPosition(a.Offset);
                    if (Vector3.Dot(position - camera, forward) > CameraNear)
                    {
                        float scale = a.OnTop && behind ? OnTopDistance : 1f;
                        position = camera + (position - camera) * scale;
                        Quad(accentsName, Dim(palette.Accents[a.Color], brightness), position, a.Size / 2f * scale, AngleOf(a),
                            a.Frame, a.Kind, AccentCells, AccentAtlasSize, false);
                    }
                }
            }
        }

        /// <summary>Angle on the screen, degrees counterclockwise.</summary>
        float AngleOf(Accent a)
        {
            if (a.Direction == Vector3.Zero)
            {
                return a.Angle + a.Jitter;
            }
            Vector3 d = accentCar.RightVector * a.Direction.X + accentCar.ForwardVector * a.Direction.Y + accentCar.UpVector * a.Direction.Z;
            return (float)(Math.Atan2(Vector3.Dot(d, up), Vector3.Dot(d, right)) * 180.0 / Math.PI) + a.Jitter / 2f;
        }

        /// <summary>Wings to both sides of the car, flat across it, as seen best from behind.</summary>
        void DrawWings(float brightness)
        {
            // Not in a driftfx.ytd packed before there were wings; a missing texture is 4 x 4.
            if (wingFrame < 0 || Function.Call<Vector3>(Hash.GET_TEXTURE_RESOLUTION, Dict, "wings").X <= 4f)
            {
                return;
            }
            accentCar.Model.GetDimensions(out Vector3 _, out Vector3 max);
            Vector3 carUp = accentCar.UpVector;
            Color color = Dim(palette.Accents[0], brightness);
            float insetU = 0.5f / WingAtlasWidth, insetV = 0.5f / WingAtlasHeight;
            int column = wingFrame % WingCells, row = wingFrame / WingCells;
            float u0 = (float)column / WingCells + insetU, u1 = (column + 1f) / WingCells - insetU;
            float v0 = (float)row / WingCells + insetV, v1 = (row + 1f) / WingCells - insetV;
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 root = accentCar.GetOffsetPosition(new Vector3(side * (max.X + WingX), WingY, max.Z + WingZ));
                Vector3 across = accentCar.RightVector * (side * WingWidth);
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
        float Brightness()
        {
            float hour = Function.Call<int>(Hash.GET_CLOCK_HOURS) + Function.Call<int>(Hash.GET_CLOCK_MINUTES) / 60f;
            float day = Math.Min(Clamp((hour - Dawn) / Twilight, 0f, 1f), Clamp((Dusk + Twilight - hour) / Twilight, 0f, 1f));
            return nightBrightness + (1f - nightBrightness) * day;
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
            float width = SizeNew + (SizeOld - SizeNew) * (1f - (float)Math.Pow(1f - p.Grown, Growth));
            float near = Clamp(((p.Position - camera).Length() - CameraNear) / (CameraFar - CameraNear), 0f, 1f);
            float swell = 1f + (burstSize - 1f) * Smooth(p.Burst) * Smooth(p.Grown / BurstAge);
            int cell = p.Variant * Frames + Math.Min(Frames - 1, (int)(p.Time / p.Life * Frames));
            Quad(texture, color, p.Position, width / 2f / Cover * p.Scale * swell * near * size, p.Angle,
                cell % Cells, cell / Cells, Cells, AtlasSize, p.Mirror);
        }

        /// <summary>A cell of an atlas on a square facing the camera.</summary>
        void Quad(IntPtr texture, Color color, Vector3 center, float half, float degrees, int column, int row, int cells, float atlasSize, bool mirror)
        {
            double angle = degrees * Math.PI / 180.0;
            float sin = (float)Math.Sin(angle) * half, cos = (float)Math.Cos(angle) * half;
            Vector3 x = right * cos + up * sin, y = up * cos - right * sin;
            float inset = 0.5f / atlasSize;
            float u0 = (float)column / cells + inset, u1 = (column + 1f) / cells - inset;
            float v0 = (float)row / cells + inset, v1 = (row + 1f) / cells - inset;
            if (mirror)
            {
                (u0, u1) = (u1, u0);
            }
            Vector3 topLeft = center - x + y, topRight = center + x + y, bottomLeft = center - x - y, bottomRight = center + x - y;
            Face(texture, color, topLeft, topRight, bottomLeft, bottomRight, u0, v0, u1, v1);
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
            text.Caption = $"{fps:F0} FPS   script {scriptMs:F2} ms   {drawn.Count} of {puffs.Count + cloud.Count} puffs   {accents.Count} accents, last {lastEvent}   {triangles} triangles"
                + (smoking ? "   ~y~drifting" : "") + (burstLeft > 0f ? "   ~r~burst" : "");
            text.Position = new PointF(500f, 10f);
            text.Draw();
        }

        static float Clamp(float x, float low, float high) => x < low ? low : x > high ? high : x;

        static float Smooth(float x)
        {
            x = Clamp(x, 0f, 1f);
            return x * x * (3f - 2f * x);
        }

        public void Dispose()
        {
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
