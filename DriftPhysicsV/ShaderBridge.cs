// ReShade effects: the bridge to DriftPhysicsV.fx.

using System;
using System.Drawing;
using System.Globalization;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    enum DashLens
    {
        Rectilinear,
        Fisheye,
    }

    /// <summary>Dash cam's glass: Repellent, where water beads and blows off at speed; Plain, where it stays.</summary>
    enum DashGlass
    {
        Repellent,
        Plain,
    }

    /// <summary>
    /// Draws the bridge that DriftPhysicsV.fx reads, each frame an effect or Debug > Render test's test needs it: the fisheye on
    /// the dash cam, overexposed taillights and glare in the night look's views, and the looks and rain on the screen in any view.
    /// </summary>
    sealed class ShaderBridge : IDisposable
    {
        /// <summary>SET_SCRIPT_GFX_DRAW_ORDER's last layer, after screen fades.</summary>
        const int DrawOrderLast = 8, DrawOrderDefault = 4;
        const Hash GetActualScreenResolution = (Hash)0x873C9F3104101DD3;
        const Hash GetFinalRenderedCamFov = (Hash)0x80EC114669DAEFF4;
        const Hash GetRainLevel = (Hash)0x96695E368AD855F3;
        /// <summary>Height of the shelter check above the car, m, and frames between checks.</summary>
        const float ShelterHeight = 40f;
        const int ShelterEvery = 4;

        /// <summary>ReShade with DriftPhysicsV.fx is installed; without it, the bridge's blocks would show.</summary>
        public bool On;
        public DashLens Lens;
        /// <summary>Fisheye's field of view across the screen, deg; and the lamp centers' and glare's strengths, 0 to 1.</summary>
        public float FisheyeFov = 115f, LampClip = 1f, Glare = 1f;

        /// <summary>Rain on the dash cam's glass; the rain level's multiple, and the drops' softness, 0 to 1.</summary>
        public bool RainOn = true;
        public float RainAmount = 1f, DropFocus = 0.5f;
        public DashGlass Glass = DashGlass.Repellent;
        public WiperSetting Wipers = WiperSetting.Auto;
        public WiperSide WiperSide = WiperSide.Auto;

        public readonly ScreenLook Look = new ScreenLook();
        /// <summary>Car Camera hides the HUD in the view showing.</summary>
        public bool HudHidden;
        /// <summary>Where the gauge is, as shares of the screen, or Empty.</summary>
        public RectangleF Gauge;

        /// <summary>Debug: when the add-on's marker is drawn.</summary>
        public MarkerTest MarkerTest;
        readonly ReShadeMarker marker = new ReShadeMarker();

        readonly WiperClock wipers = new WiperClock();

        readonly GlassMotion motion = new GlassMotion();
        int shelterFrame;
        bool sheltered;
        int driverCar;
        bool driverRight;

        /// <summary>
        /// ReShade's effects run before the overlay, the stamp, and the HUD, by DriftPhysicsV's ReShade add-on: they keep their
        /// colors, and stay flat with the fisheye.
        /// </summary>
        public bool BeforeHud => marker.BeforeHud;

        /// <summary>The dash cam renders for the fisheye.</summary>
        public bool FisheyeOn => On && Lens == DashLens.Fisheye;

        public void Load(IniFile ini)
        {
            On = ini.GetValue("DashCam", "ReShade", false);
            Lens = Enum.TryParse(ini.GetValue("DashCam", "Lens", "Rectilinear").Trim(), true, out DashLens lens) && Enum.IsDefined(typeof(DashLens), lens)
                ? lens : DashLens.Rectilinear;
            FisheyeFov = MathUtil.Clamp(ini.GetValue("DashCam", "FisheyeFov", 115f), 90f, 180f);
            LampClip = MathUtil.Clamp(ini.GetValue("DashCam", "LampClip", 1f), 0f, 1f);
            Glare = MathUtil.Clamp(ini.GetValue("DashCam", "Glare", 1f), 0f, 1f);
            RainOn = ini.GetValue("DashCam", "Rain", true);
            RainAmount = MathUtil.Clamp(ini.GetValue("DashCam", "RainAmount", 1f), 0f, 2f);
            DropFocus = MathUtil.Clamp(ini.GetValue("DashCam", "DropFocus", 0.5f), 0f, 1f);
            Glass = Enum.TryParse(ini.GetValue("DashCam", "Glass", "Repellent").Trim(), true, out DashGlass glass) && Enum.IsDefined(typeof(DashGlass), glass)
                ? glass : DashGlass.Repellent;
            Wipers = Enum.TryParse(ini.GetValue("DashCam", "Wipers", "Auto").Trim(), true, out WiperSetting wiper) && Enum.IsDefined(typeof(WiperSetting), wiper)
                ? wiper : WiperSetting.Auto;
            wipers.Speed = MathUtil.Clamp(ini.GetValue("DashCam", "WiperSpeed", 0.7f), 0.1f, 2f);
            WiperSide = Enum.TryParse(ini.GetValue("DashCam", "WiperSide", "Auto").Trim(), true, out WiperSide side) && Enum.IsDefined(typeof(WiperSide), side)
                ? side : WiperSide.Auto;
            Look.Load(ini);
        }

        /// <summary>Call each frame before anything that goes by BeforeHud.</summary>
        public void UpdateMarker() => marker.Update(MarkerTest == MarkerTest.On || (MarkerTest == MarkerTest.Auto && On));

        /// <summary>Debug: the add-on's state.</summary>
        public string MarkerReport() => "ReShade " + marker.Report();

        /// <summary>Debug: writes a few frames' draws to a file; false without the add-on.</summary>
        public bool TraceMarker() => marker.Trace();

        public void Dispose() => marker.Dispose();

        /// <summary>
        /// Draws the bridge this frame, if anything needs it, and the add-on's marker: view is the view showing; lensFisheye the
        /// fisheye of the shot showing, deg across the screen, 0 for none; nightView whether it's one of the night look's;
        /// darkness the night's share at the hour, 0 to 1; nightLook the night look's strength, 0 to 1, 0 with it off, for the
        /// night sky's darkening; tests Render test's; stampArea the stamp's, kept above rain and wipers, a strip flat under the
        /// fisheye too; and car the car the camera shows, for the drops.
        /// </summary>
        public void Update(LookView view, float lensFisheye, bool nightView, float darkness, float nightLook, RenderTest tests, RectangleF stampArea, Vehicle car)
        {
            UpdateBridge(view, lensFisheye, nightView, darkness, nightLook, tests, stampArea, car);
            marker.Draw();
        }

        void UpdateBridge(LookView view, float lensFisheye, bool nightView, float darkness, float nightLook, RenderTest tests, RectangleF stampArea, Vehicle car)
        {
            bool dashCam = view == LookView.DashCam;
            float testRain = tests.Rain;
            BridgeFlags flags = tests.Tests | (dashCam ? BridgeFlags.DashCam : BridgeFlags.None);
            float fisheye = tests.Fisheye > 0f ? tests.Fisheye : FisheyeOn ? lensFisheye : 0f;
            if (fisheye > 0f)
            {
                flags |= BridgeFlags.Fisheye;
            }
            if (On && nightView)
            {
                flags |= BridgeFlags.Effects;
            }
            bool rain = (On && RainOn && dashCam) || testRain >= 0f;
            if (rain && car != null && car.Exists())
            {
                flags |= BridgeFlags.Rain;
                motion.Update(car.Velocity, car.ForwardVector, car.RightVector, Game.LastFrameTime);
            }
            else
            {
                motion.Reset();
            }
            UpdateLook(view, darkness);
            UpdateScreenRain(view, tests.ScreenRain, (flags & BridgeFlags.Rain) == 0 ? car : null);
            // The pause menu's map keeps its colors.
            bool look = Look.Shows && !Function.Call<bool>(Hash.IS_PAUSE_MENU_ACTIVE);
            if ((flags & ~BridgeFlags.DashCam) == BridgeFlags.None && !look && !tests.HudMask)
            {
                return;
            }
            if (BeforeHud)
            {
                // Drawn over the effects.
                stampArea = RectangleF.Empty;
            }
            var data = new BridgeData
            {
                Flags = flags,
                RenderFov = Function.Call<float>(GetFinalRenderedCamFov),
                FisheyeFov = fisheye,
                Darkness = darkness,
                NightLook = nightLook,
                LampClip = LampClip,
                Glare = Glare,
                FrameTime = Game.LastFrameTime * 1000f,
                StampX = stampArea.X,
                StampY = stampArea.Y,
                StampWidth = stampArea.Width,
                StampHeight = stampArea.Height,
                DropFocus = DropFocus,
                Panels = BeforeHud ? Array.Empty<RectangleF>() : HudAreas.Panels(AppDomain.CurrentDomain.GetData(HudAreas.PanelsKey), AppDomain.CurrentDomain.GetData(HudAreas.FrameKey), Game.FrameCount),
                Gauge = BeforeHud ? RectangleF.Empty : Gauge,
            };
            if (look)
            {
                data.ClearDay = Look.ClearDay;
                data.RainyDay = Look.RainyDay;
                data.Night = Look.Night;
                data.NightClouds = Look.NightClouds;
                data.ScreenRain = Look.ScreenRain;
                data.Speed = Look.RainSpeed;
                data.SideSpeed = Look.RainSide;
                data.AccelSide = Look.RainCorner;
                data.LookFlags = Look.FadedBlacks ? LookFlags.FadedBlacks : LookFlags.None;
            }
            if (tests.HudMask)
            {
                data.LookFlags |= LookFlags.TestHudMask;
            }
            if (HudHidden || BeforeHud)
            {
                data.LookFlags |= LookFlags.HudHidden;
            }
            if ((flags & BridgeFlags.Rain) != 0)
            {
                data.Speed = motion.Speed;
                data.SideSpeed = motion.SideSpeed;
                data.AccelForward = motion.AccelForward;
                data.AccelSide = motion.AccelSide;
                data.Rain = testRain >= 0f ? testRain : RainLevel(car) * RainAmount;
                data.CameraPitch = Function.Call<Vector3>(Hash.GET_FINAL_RENDERED_CAM_ROT, 2).X - car.Rotation.X;
                wipers.Update(Wipers, data.Rain, motion.Speed, Game.LastFrameTime);
                data.WiperPhase = wipers.Position;
                data.WiperMode = (int)wipers.Running;
                if (Glass == DashGlass.Plain)
                {
                    data.Flags |= BridgeFlags.PlainGlass;
                }
                if (WiperClock.Mirrored(WiperSide, DriverOnRight(car)))
                {
                    data.Flags |= BridgeFlags.WipersMirrored;
                }
            }
            else
            {
                wipers.Reset();
            }
            Draw(data.Encode(), BeforeHud ? ReShadeMarker.DrawOrder : DrawOrderLast);
        }

        void UpdateLook(LookView view, float darkness)
        {
            if (!On)
            {
                Look.Reset();
                return;
            }
            Look.Update(view, darkness, Look.For(view) != LookChoice.Off || Look.Shows ? Rainy() : 0f, Game.LastFrameTime);
        }

        /// <summary>
        /// Rain on the screen around car, the one the camera shows, or null for none; at test's level in every view, 0 to 1,
        /// or the game's when it's negative.
        /// </summary>
        void UpdateScreenRain(LookView view, float test, Vehicle car)
        {
            bool shows = car != null && car.Exists() && (test >= 0f || (On && Look.RainIn(view) && !(view == LookView.Normal && FirstPerson())));
            Look.UpdateRain(shows, !shows ? 0f : test >= 0f ? test : RainLevel(car), shows ? car.Velocity : Vector3.Zero,
                shows ? Function.Call<Vector3>(Hash.GET_FINAL_RENDERED_CAM_ROT, 2) : Vector3.Zero, Game.LastFrameTime);
        }

        /// <summary>The game's camera is at the driver's eyes.</summary>
        static bool FirstPerson()
        {
            const int FirstPersonView = 4;
            return Function.Call<int>(Hash.GET_CAM_VIEW_MODE_FOR_CONTEXT, Function.Call<int>(Hash.GET_CAM_ACTIVE_VIEW_MODE_CONTEXT)) == FirstPersonView
                && !Function.Call<bool>(Hash.IS_CINEMATIC_CAM_RENDERING);
        }

        /// <summary>The rainy day look's share in the game's weather, 0 to 1.</summary>
        static float Rainy()
        {
            var first = new OutputArgument();
            var second = new OutputArgument();
            var share = new OutputArgument();
            Function.Call(Hash.GET_CURR_WEATHER_STATE, first, second, share);
            return ScreenLook.Rainy(first.GetResult<int>(), second.GetResult<int>(), share.GetResult<float>());
        }

        /// <summary>Debug: the wipers' setting, mode running, speed factor, one stroke's time, s, and place in the sweep.</summary>
        public string WiperReport() => string.Format(CultureInfo.InvariantCulture, "wipers {0}, running {1}, speed x{2:0.00}, stroke {3:0.00} s, at {4:0.00}",
            Wipers, wipers.Running, wipers.Speed, wipers.StrokeSeconds, wipers.Position);

        /// <summary>Whether the car's driver sits on the right, from its driver's seat; once for each car.</summary>
        bool DriverOnRight(Vehicle car)
        {
            if (car.Handle != driverCar)
            {
                driverCar = car.Handle;
                EntityBone seat = car.Bones["seat_dside_f"];
                driverRight = seat.IsValid && car.GetPositionOffset(seat.Position).X > 0f;
            }
            return driverRight;
        }

        /// <summary>The game's rain level, 0 to 1; 0 under a roof, bridge, or tunnel, checked every few frames.</summary>
        float RainLevel(Vehicle car)
        {
            if (++shelterFrame >= ShelterEvery)
            {
                shelterFrame = 0;
                Vector3 top = car.Position + Vector3.WorldUp * 2f;
                sheltered = World.Raycast(top, top + Vector3.WorldUp * ShelterHeight, IntersectFlags.Map, car).DidHit;
            }
            return sheltered ? 0f : Function.Call<float>(GetRainLevel);
        }

        /// <summary>Draws the bytes as blocks of exact colors, on whole pixels, in a layer.</summary>
        static void Draw(byte[] bytes, int layer)
        {
            var w = new OutputArgument();
            var h = new OutputArgument();
            Function.Call(GetActualScreenResolution, w, h);
            float width = w.GetResult<int>(), height = h.GetResult<int>();
            if (width <= 0f || height <= 0f)
            {
                return;
            }
            const float b = BridgeData.BlockPixels;
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_ORDER, layer);
            for (int i = 0; i < BridgeData.Blocks(bytes.Length); i++)
            {
                int k = i * 3;
                Function.Call(Hash.DRAW_RECT, (i * b + b / 2f) / width, b / 2f / height, b / width, b / height,
                    bytes[k], k + 1 < bytes.Length ? bytes[k + 1] : 0, k + 2 < bytes.Length ? bytes[k + 2] : 0, 255, false);
            }
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_ORDER, DrawOrderDefault);
        }
    }
}
