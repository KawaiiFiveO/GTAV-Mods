// Dash cam shader's values from the game, without game calls. Plan: references/dashcam-realism-plan.md.

using System;
using System.Collections.Generic;

namespace DriftPhysics
{
    [Flags]
    enum BridgeFlags : byte
    {
        None = 0,
        DashCam = 1,
        TestBridge = 2,
        TestDrop = 4,
        TestFisheye = 8,
    }

    /// <summary>
    /// Values for the ReShade shaders in shaders/, as bytes in the colors of square blocks along the screen's top edge from
    /// its left corner, 3 to a block, red first. The first block is Magic. Layout matches DashCamTest.fx.
    /// </summary>
    sealed class BridgeData
    {
        /// <summary>Width and height of a block, px.</summary>
        public const int BlockPixels = 4;
        public const byte Version = 1;
        /// <summary>Colors that mark the bridge; rare in a frame.</summary>
        public static readonly byte[] Magic = { 0xD1, 0x7E, 0x29 };

        public BridgeFlags Flags;
        /// <summary>Vertical field of view of the frame, deg; and the fisheye's horizontal one.</summary>
        public float RenderFov, FisheyeFov;

        /// <summary>
        /// Magic; version, flags, and a spare byte; RenderFov and FisheyeFov in hundredths of a degree, high byte first; with
        /// TestBridge, each byte from 0 to 255.
        /// </summary>
        public byte[] Encode()
        {
            var bytes = new List<byte>(Magic) { Version, (byte)Flags, 0 };
            AddFixed(bytes, RenderFov);
            AddFixed(bytes, FisheyeFov);
            if ((Flags & BridgeFlags.TestBridge) != 0)
            {
                for (int i = 0; i < 256; i++)
                {
                    bytes.Add((byte)i);
                }
            }
            return bytes.ToArray();
        }

        /// <summary>Blocks that carry the bytes; the last is padded with 0.</summary>
        public static int Blocks(int bytes) => (bytes + 2) / 3;

        static void AddFixed(List<byte> bytes, float value)
        {
            int v = float.IsNaN(value) ? 0 : (int)Math.Round(Math.Max(0f, Math.Min(655.35f, value)) * 100f);
            bytes.Add((byte)(v >> 8));
            bytes.Add((byte)v);
        }
    }
}
