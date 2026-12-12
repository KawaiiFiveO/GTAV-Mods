// Dash cam realism's render test, milestone 1, in the Debug submenu. Plan: references/dashcam-realism-plan.md.

using GTA.Native;

namespace DriftPhysics
{
    /// <summary>
    /// Tests for the dash cam's effects: the bridge to the ReShade shader, with the shader's own tests. Not saved.
    /// </summary>
    sealed class RenderTest
    {
        /// <summary>SET_SCRIPT_GFX_DRAW_ORDER's last layer, after screen fades.</summary>
        const int DrawOrderLast = 8, DrawOrderDefault = 4;
        const Hash GetActualScreenResolution = (Hash)0x873C9F3104101DD3;
        const Hash GetFinalRenderedCamFov = (Hash)0x80EC114669DAEFF4;

        public bool Bridge, Drop;
        /// <summary>Fisheye's horizontal field of view, deg; 0 is off.</summary>
        public float Fisheye;

        /// <summary>Draws the bridge each frame a test needs it.</summary>
        public void Update(bool dashCam)
        {
            BridgeFlags flags = (dashCam ? BridgeFlags.DashCam : BridgeFlags.None)
                | (Bridge ? BridgeFlags.TestBridge : BridgeFlags.None)
                | (Drop ? BridgeFlags.TestDrop : BridgeFlags.None)
                | (Fisheye > 0f ? BridgeFlags.TestFisheye : BridgeFlags.None);
            if ((flags & ~BridgeFlags.DashCam) != BridgeFlags.None)
            {
                var data = new BridgeData { Flags = flags, RenderFov = Function.Call<float>(GetFinalRenderedCamFov), FisheyeFov = Fisheye };
                Draw(data.Encode());
            }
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
