using System;
using System.IO.MemoryMappedFiles;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>
    /// The marker reshade-addon/ looks for: an unseen sprite in the first script layer, before the gauge and the HUD. ReShade's
    /// effects run where it's drawn. Needs driftgauge.ytd.
    /// </summary>
    sealed class ReShadeMarker : IDisposable
    {
        /// <summary>Shared memory with the add-on: an int, 1 while the marker is drawn.</summary>
        const string SharedName = "DriftPhysicsV.Marker";
        /// <summary>SET_SCRIPT_GFX_DRAW_ORDER layers.</summary>
        const int DrawOrderFirst = 0, DrawOrderDefault = 4;
        /// <summary>The add-on knows the texture by its size, 48x48.</summary>
        const string Texture = "wrench";
        /// <summary>Texture's see-through corner, in UV; and the sprite's size, as a share of the screen.</summary>
        const float Corner = 0.02f, Size = 0.004f;

        MemoryMappedFile shared;
        MemoryMappedViewAccessor view;
        bool shown;

        /// <summary>Call every frame.</summary>
        public void Update(bool on)
        {
            if (on && !HudDraw.IsLoaded())
            {
                HudDraw.Request();
                on = false;
            }
            Share(on);
            if (!on)
            {
                return;
            }
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_ORDER, DrawOrderFirst);
            // Alpha is above 0, as the game can leave out a sprite with none.
            Function.Call(Hash.DRAW_SPRITE_ARX_WITH_UV, GaugeTextures.Dict, Texture, 0.5f, 0.5f, Size, Size,
                0f, 0f, Corner, Corner, 0f, 255, 255, 255, 1, 0);
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_ORDER, DrawOrderDefault);
        }

        void Share(bool on)
        {
            if (on == shown)
            {
                return;
            }
            if (view == null)
            {
                shared = MemoryMappedFile.CreateOrOpen(SharedName, sizeof(int));
                view = shared.CreateViewAccessor(0, sizeof(int));
            }
            view.Write(0, on ? 1 : 0);
            shown = on;
        }

        public void Dispose()
        {
            Share(false);
            view?.Dispose();
            shared?.Dispose();
            view = null;
            shared = null;
        }
    }
}
