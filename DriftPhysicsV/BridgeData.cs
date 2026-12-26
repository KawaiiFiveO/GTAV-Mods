// Dash cam shader's values from the game, without game calls.

using System;
using System.Collections.Generic;
using System.Drawing;

namespace DriftPhysics
{
    [Flags]
    enum BridgeFlags : byte
    {
        None = 0,
        DashCam = 1,
        TestBridge = 2,
        TestDrop = 4,
        Fisheye = 8,
        Effects = 16,
        Rain = 32,
        /// <summary>Plain glass: water stays where it lands, stuttering at speed, cleared by the wipers.</summary>
        PlainGlass = 64,
        /// <summary>Wipers mirrored left to right, for a car with them the other way.</summary>
        WipersMirrored = 128,
    }

    [Flags]
    enum LookFlags : byte
    {
        None = 0,
        FadedBlacks = 1,
        TestHudMask = 2,
        /// <summary>Car Camera hides the HUD, or it's drawn after the shader, which doesn't look for it.</summary>
        HudHidden = 4,
    }

    /// <summary>
    /// Values for the ReShade shader DriftPhysicsV.fx in shaders/, as bytes in the colors of square blocks along the screen's top
    /// edge from its left corner, 3 to a block, red first. The first block is Magic. Layout matches DriftPhysicsV.fx.
    /// </summary>
    sealed class BridgeData
    {
        /// <summary>Width and height of a block, px.</summary>
        public const int BlockPixels = 4;
        public const byte Version = 5;
        /// <summary>Colors that mark the bridge; rare in a frame.</summary>
        public static readonly byte[] Magic = { 0xE3, 0x3B, 0x94 };
        /// <summary>Two-byte fields after the header, in Encode's order.</summary>
        public const int Fields = 25 + 4 * (MaxPanels + 1);
        public const int MaxPanels = 4;

        public BridgeFlags Flags;
        /// <summary>Drops' softness, 0 for sharp to 1 for a dashcam focused far away; in the header's spare byte.</summary>
        public float DropFocus;
        /// <summary>Vertical field of view of the frame, deg; and the fisheye's horizontal one.</summary>
        public float RenderFov, FisheyeFov;
        /// <summary>Night's share, and the lamp centers' and glare's strengths, 0 to 1.</summary>
        public float Darkness, LampClip, Glare;
        /// <summary>
        /// Car's speed forward and sideways, km/h; its acceleration forward and sideways, g. With rain on the screen, all are
        /// by the view, and AccelSide is only the force that turns the car.
        /// </summary>
        public float Speed, SideSpeed, AccelForward, AccelSide;
        /// <summary>Rain on the glass and the wiper's phase, 0 to 1; the wiper's mode.</summary>
        public float Rain, WiperPhase;
        public int WiperMode;
        /// <summary>Frame's length in game time, ms.</summary>
        public float FrameTime;
        /// <summary>Stamp's area, in fractions of the screen: left, top, width, and height; width 1 for a strip, less for text.</summary>
        public float StampX, StampY, StampWidth, StampHeight;
        /// <summary>Camera's pitch from the car's, deg, up positive.</summary>
        public float CameraPitch;
        /// <summary>Night look's strength, 0 to 1; 0 with the night look off.</summary>
        public float NightLook;
        /// <summary>Looks' strengths, 0 to 1; and rain clouds' share of the night look's sky.</summary>
        public float ClearDay, RainyDay, Night, NightClouds;
        /// <summary>Rain on the screen, 0 for none to ScreenLook.MostRain.</summary>
        public float ScreenRain;
        public LookFlags LookFlags;
        /// <summary>HUD's solid panels, as shares of the screen, MaxPanels at most; and the gauge's area, or Empty.</summary>
        public RectangleF[] Panels = Array.Empty<RectangleF>();
        public RectangleF Gauge;

        /// <summary>
        /// Magic; version, flags, and DropFocus in 255ths; Fields values of two bytes, high first: FOVs in hundredths of a degree,
        /// shares in 65535ths, speeds in hundredths of a km/h and accelerations in thousandths of a g from 32768 for 0,
        /// FrameTime in hundredths of a ms, CameraPitch in hundredths of a degree from 32768 for 0, and ScreenRain in
        /// ten-thousandths; with TestBridge, each byte from 0 to 255.
        /// </summary>
        public byte[] Encode()
        {
            float focus = float.IsNaN(DropFocus) ? 0f : Math.Max(0f, Math.Min(1f, DropFocus));
            var bytes = new List<byte>(Magic) { Version, (byte)Flags, (byte)Math.Round(focus * 255f) };
            Add(bytes, RenderFov * 100f);
            Add(bytes, FisheyeFov * 100f);
            Add(bytes, Darkness * 65535f);
            Add(bytes, LampClip * 65535f);
            Add(bytes, Glare * 65535f);
            Add(bytes, Speed * 100f);
            Add(bytes, 32768f + SideSpeed * 100f);
            Add(bytes, 32768f + AccelForward * 1000f);
            Add(bytes, 32768f + AccelSide * 1000f);
            Add(bytes, Rain * 65535f);
            Add(bytes, WiperPhase * 65535f);
            Add(bytes, WiperMode);
            Add(bytes, FrameTime * 100f);
            Add(bytes, StampX * 65535f);
            Add(bytes, StampY * 65535f);
            Add(bytes, StampWidth * 65535f);
            Add(bytes, StampHeight * 65535f);
            Add(bytes, 32768f + CameraPitch * 100f);
            Add(bytes, NightLook * 65535f);
            Add(bytes, ClearDay * 65535f);
            Add(bytes, RainyDay * 65535f);
            Add(bytes, Night * 65535f);
            Add(bytes, NightClouds * 65535f);
            Add(bytes, ScreenRain * 10000f);
            Add(bytes, (int)LookFlags);
            for (int i = 0; i < MaxPanels; i++)
            {
                Add(bytes, i < Panels.Length ? Panels[i] : RectangleF.Empty);
            }
            Add(bytes, Gauge);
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

        static void Add(List<byte> bytes, RectangleF area)
        {
            Add(bytes, area.X * 65535f);
            Add(bytes, area.Y * 65535f);
            Add(bytes, area.Width * 65535f);
            Add(bytes, area.Height * 65535f);
        }

        static void Add(List<byte> bytes, float value)
        {
            int v = float.IsNaN(value) ? 0 : (int)Math.Round(Math.Max(0f, Math.Min(65535f, value)));
            bytes.Add((byte)(v >> 8));
            bytes.Add((byte)v);
        }
    }
}
