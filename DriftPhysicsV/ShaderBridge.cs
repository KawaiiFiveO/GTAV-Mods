// Dash cam's ReShade effects: the bridge to DashCam.fx. Plan: references/dashcam-realism-plan.md.

using System;
using System.Drawing;
using GTA;
using GTA.Native;

namespace DriftPhysics
{
    enum DashLens
    {
        Rectilinear,
        Fisheye,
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

        /// <summary>ReShade with DashCam.fx is installed; without it, the bridge's blocks would show.</summary>
        public bool On;
        public DashLens Lens;
        /// <summary>Fisheye's field of view across the screen, deg; and the lamp centers' and glare's strengths, 0 to 1.</summary>
        public float FisheyeFov = 115f, LampClip = 1f, Glare = 1f;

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
        }

        /// <summary>
        /// Draws the bridge this frame, if anything needs it: dashCam is the dash cam showing, lookView the night look's
        /// views, tests Render test's, with its test fisheye's field of view, deg, 0 for off; stampArea the stamp's strip,
        /// kept flat under the fisheye.
        /// </summary>
        public void Update(bool dashCam, bool lookView, float darkness, BridgeFlags tests, float testFisheye, RectangleF stampArea)
        {
            BridgeFlags flags = tests | (dashCam ? BridgeFlags.DashCam : BridgeFlags.None);
            float fisheye = 0f;
            if (testFisheye > 0f)
            {
                fisheye = testFisheye;
            }
            else if (FisheyeOn && dashCam)
            {
                fisheye = FisheyeFov;
            }
            if (fisheye > 0f)
            {
                flags |= BridgeFlags.Fisheye;
            }
            if (On && lookView)
            {
                flags |= BridgeFlags.Effects;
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
                LampClip = LampClip,
                Glare = Glare,
                FrameTime = Game.LastFrameTime * 1000f,
                StampX = stampArea.X,
                StampY = stampArea.Y,
                StampWidth = stampArea.Width,
                StampHeight = stampArea.Height,
            };
            Draw(data.Encode());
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
