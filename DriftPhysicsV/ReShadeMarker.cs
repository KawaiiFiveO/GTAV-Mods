using System;
using System.Diagnostics;
using System.Globalization;
using System.IO.MemoryMappedFiles;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>What DriftPhysicsV asks of its ReShade add-on; the values are shared with reshade-addon/DriftPhysicsV.cpp.</summary>
    enum MarkerMode
    {
        Off,
        /// <summary>ReShade's effects run at the marker.</summary>
        Run,
        /// <summary>Markers are only counted; effects run at the end of the frame.</summary>
        Watch,
    }

    /// <summary>Debug: Auto draws the marker with ReShade effects on; On always.</summary>
    enum MarkerTest { Auto, Off, On }

    /// <summary>
    /// Decides whether ReShade's effects run before the HUD, by the add-on's count of markers drawn. Without game calls.
    /// </summary>
    sealed class MarkerWatch
    {
        /// <summary>Markers seen for this many frames turn it on; none for this many turn it off.</summary>
        public const int FramesOn = 30, FramesOff = 60;
        /// <summary>Most frames between two markers seen in a row, as the game can draw a frame twice or leave one out.</summary>
        public const int Gap = 3;
        /// <summary>Frames the bridge is drawn before the marker while effects still run at the end, for frames under way.</summary>
        public const int Lead = 3;

        int last, seen, missed, lead;

        /// <summary>The bridge is drawn before the marker, and the HUD after it.</summary>
        public bool BeforeHud { get; private set; }
        public MarkerMode Mode { get; private set; }

        /// <summary>Call every frame, with whether the marker is wanted and the add-on there, and its count.</summary>
        public void Update(bool wanted, int count)
        {
            if (!wanted)
            {
                last = count;
                seen = missed = lead = 0;
                BeforeHud = false;
                Mode = MarkerMode.Off;
                return;
            }
            missed = count != last ? 0 : missed + 1;
            seen = missed <= Gap ? seen + 1 : 0;
            last = count;
            if (Mode == MarkerMode.Off)
            {
                // Counts from before say nothing.
                seen = 0;
            }
            BeforeHud = BeforeHud ? missed < FramesOff : seen >= FramesOn;
            lead = BeforeHud ? lead + 1 : 0;
            Mode = lead > Lead ? MarkerMode.Run : MarkerMode.Watch;
        }
    }

    /// <summary>
    /// The marker for DriftPhysicsV's ReShade add-on, reshade-addon/: an unseen sprite in the first script layer, before the
    /// gauge and the HUD, where the add-on runs ReShade's effects. Needs driftgauge.ytd.
    /// </summary>
    sealed class ReShadeMarker : IDisposable
    {
        /// <summary>
        /// Shared memory with the add-on, by the game's process ID; ints: Version while the add-on works in this game; the script's MarkerMode; the
        /// add-on's count of frames with a marker; and the script's count of traces asked for.
        /// </summary>
        const string SharedName = "DriftPhysicsV.Marker.";
        const int SharedBytes = 64, Version = 1, AtVersion = 0, AtMode = 4, AtCount = 8, AtTraces = 12;
        /// <summary>SET_SCRIPT_GFX_DRAW_ORDER layers.</summary>
        public const int DrawOrder = 0;
        const int DrawOrderDefault = 4;
        /// <summary>On Direct3D 11, the add-on knows the marker by this texture's size, 48x48; on 12, by the sprite's color and its place in the middle of the screen.</summary>
        const string Texture = "wrench";
        /// <summary>Texture's see-through corner, in UV; and the sprite's size, as a share of the screen.</summary>
        const float Corner = 0.02f, Size = 0.004f;

        readonly MarkerWatch watch = new MarkerWatch();
        MemoryMappedFile shared;
        MemoryMappedViewAccessor view;
        int count;
        bool found;

        public bool BeforeHud => watch.BeforeHud;

        /// <summary>Call every frame before anything that goes by BeforeHud; wanted is for effects to run at the marker.</summary>
        public void Update(bool wanted)
        {
            if (view == null)
            {
                if (!wanted)
                {
                    return;
                }
                shared = MemoryMappedFile.CreateOrOpen(SharedName + ProcessId(), SharedBytes);
                view = shared.CreateViewAccessor(0, SharedBytes);
            }
            found = view.ReadInt32(AtVersion) == Version;
            count = view.ReadInt32(AtCount);
            wanted &= found;
            if (wanted && !HudDraw.IsLoaded())
            {
                HudDraw.Request();
                wanted = false;
            }
            watch.Update(wanted, count);
            view.Write(AtMode, (int)watch.Mode);
        }

        static string ProcessId()
        {
            using (var process = Process.GetCurrentProcess())
            {
                return process.Id.ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Call after the bridge is drawn.</summary>
        public void Draw()
        {
            if (watch.Mode == MarkerMode.Off)
            {
                return;
            }
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_ORDER, DrawOrder);
            // Alpha is above 0, as the game can leave out a sprite with none.
            Function.Call(Hash.DRAW_SPRITE_ARX_WITH_UV, GaugeTextures.Dict, Texture, 0.5f, 0.5f, Size, Size,
                0f, 0f, Corner, Corner, 0f, 255, 255, 255, 1, 0);
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_ORDER, DrawOrderDefault);
        }

        /// <summary>Debug, Direct3D 12: the add-on writes a few frames' draws to DriftPhysicsV-trace.txt beside the game. False without it.</summary>
        public bool Trace()
        {
            if (!found)
            {
                return false;
            }
            view.Write(AtTraces, view.ReadInt32(AtTraces) + 1);
            return true;
        }

        /// <summary>Debug: whether the add-on is there, where effects run, and its count of markers.</summary>
        public string Report() => string.Format(CultureInfo.InvariantCulture, "add-on {0}, effects {1}, {2} markers",
            view == null ? "not looked for" : found ? "found" : "not found",
            watch.Mode == MarkerMode.Run ? "before the HUD" : "at the end of the frame", count);

        public void Dispose()
        {
            view?.Write(AtMode, (int)MarkerMode.Off);
            view?.Dispose();
            shared?.Dispose();
            view = null;
            shared = null;
        }
    }
}
