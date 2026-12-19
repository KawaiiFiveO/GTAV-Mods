// Dash cam's ReShade effects: the bridge to DashCam.fx. Plan: references/dashcam-realism-plan.md.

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
    /// Draws the bridge that DashCam.fx reads, each frame an effect or Debug > Render test's test needs it: the fisheye on
    /// the dash cam, and overexposed taillights and glare in the night look's views.
    /// </summary>
    sealed class ShaderBridge
    {
        /// <summary>SET_SCRIPT_GFX_DRAW_ORDER's last layer, after screen fades.</summary>
        const int DrawOrderLast = 8, DrawOrderDefault = 4;
        const Hash GetActualScreenResolution = (Hash)0x873C9F3104101DD3;
        const Hash GetFinalRenderedCamFov = (Hash)0x80EC114669DAEFF4;
        const Hash GetRainLevel = (Hash)0x96695E368AD855F3;
        /// <summary>Height of the shelter check above the car, m, and frames between checks.</summary>
        const float ShelterHeight = 40f;
        const int ShelterEvery = 4;

        /// <summary>ReShade with DashCam.fx is installed; without it, the bridge's blocks would show.</summary>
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

        readonly WiperClock wipers = new WiperClock();

        readonly GlassMotion motion = new GlassMotion();
        int shelterFrame;
        bool sheltered;
        int driverCar;
        bool driverRight;

        /// <summary>The dash cam renders for the fisheye.</summary>
        public bool FisheyeOn => On && Lens == DashLens.Fisheye;

        public void Load(IniFile ini)
        {
            On = ini.GetValue("DashCam", "ReShade", false);
            Lens = Enum.TryParse(ini.GetValue("DashCam", "Lens", "Rectilinear").Trim(), true, out DashLens lens) && Enum.IsDefined(typeof(DashLens), lens)
                ? lens : DashLens.Rectilinear;
            FisheyeFov = CarShots.Clamp(ini.GetValue("DashCam", "FisheyeFov", 115f), 90f, 180f);
            LampClip = CarShots.Clamp(ini.GetValue("DashCam", "LampClip", 1f), 0f, 1f);
            Glare = CarShots.Clamp(ini.GetValue("DashCam", "Glare", 1f), 0f, 1f);
            RainOn = ini.GetValue("DashCam", "Rain", true);
            RainAmount = CarShots.Clamp(ini.GetValue("DashCam", "RainAmount", 1f), 0f, 2f);
            DropFocus = CarShots.Clamp(ini.GetValue("DashCam", "DropFocus", 0.5f), 0f, 1f);
            Glass = Enum.TryParse(ini.GetValue("DashCam", "Glass", "Repellent").Trim(), true, out DashGlass glass) && Enum.IsDefined(typeof(DashGlass), glass)
                ? glass : DashGlass.Repellent;
            Wipers = Enum.TryParse(ini.GetValue("DashCam", "Wipers", "Auto").Trim(), true, out WiperSetting wiper) && Enum.IsDefined(typeof(WiperSetting), wiper)
                ? wiper : WiperSetting.Auto;
            wipers.Speed = CarShots.Clamp(ini.GetValue("DashCam", "WiperSpeed", 0.7f), 0.1f, 2f);
            WiperSide = Enum.TryParse(ini.GetValue("DashCam", "WiperSide", "Auto").Trim(), true, out WiperSide side) && Enum.IsDefined(typeof(WiperSide), side)
                ? side : WiperSide.Auto;
        }

        /// <summary>
        /// Draws the bridge this frame, if anything needs it: dashCam is the dash cam showing, for the rain; lensFisheye the
        /// fisheye of the shot showing, deg across the screen, 0 for none; lookView the night look's views, nightLook its
        /// strength, 0 to 1, 0 with it off, for the night sky's darkening; tests Render
        /// test's, with its test fisheye's field of view, deg, 0 for off; stampArea the stamp's,
        /// kept above rain and wipers, a strip flat under the fisheye too; car the car the camera shows, for the drops; testRain Render test's rain level, 0 to
        /// 1, or negative for off.
        /// </summary>
        public void Update(bool dashCam, float lensFisheye, bool lookView, float darkness, float nightLook, BridgeFlags tests, float testFisheye,
            RectangleF stampArea, Vehicle car, float testRain)
        {
            BridgeFlags flags = tests | (dashCam ? BridgeFlags.DashCam : BridgeFlags.None);
            float fisheye = testFisheye > 0f ? testFisheye : FisheyeOn ? lensFisheye : 0f;
            if (fisheye > 0f)
            {
                flags |= BridgeFlags.Fisheye;
            }
            if (On && lookView)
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
            if ((flags & ~BridgeFlags.DashCam) == BridgeFlags.None)
            {
                return;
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
            };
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
            Draw(data.Encode());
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

        /// <summary>Draws the bytes as blocks of exact colors, on whole pixels, over everything else.</summary>
        static void Draw(byte[] bytes)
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
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_ORDER, DrawOrderLast);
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
