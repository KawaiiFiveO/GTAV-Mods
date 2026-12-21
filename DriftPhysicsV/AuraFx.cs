// Car aura's drawing. Plan: references/car-aura-plan.md.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;

namespace DriftPhysics
{
    enum AuraColor { Purple, Blue, White, Red, Green, Gold, Pink }

    /// <summary>
    /// Draws a car's aura from CarAura's pieces, as textured triangles from driftfx.ytd: sheets of glow in the chosen color
    /// with a lighter glow near the car, haze, and white specks or dark feathers, far to near; and colored lights on the
    /// paint. Shares
    /// DriftFx's triangle limit.
    /// </summary>
    sealed class AuraFx
    {
        const string Dict = "driftfx";
        /// <summary>Tongue atlas's cells across and down, and its size in pixels, as in build_aura_textures.py.</summary>
        const int Columns = 8, CellRows = 16;
        const float AtlasWidth = 1024f, AtlasHeight = 4096f, GlowWidth = 1024f, GlowHeight = 256f;
        /// <summary>Level's fade in and out, s.</summary>
        const float RiseTime = 0.3f, FallTime = 1f;
        /// <summary>Level's quick fade out, s, between a double burst's two.</summary>
        const float QuickFallTime = 0.2f;
        /// <summary>Opacity at full strength, and haze's share of it.</summary>
        const float Opacity = 0.65f, HazeAlpha = 0.3f;
        /// <summary>Feathers' opacity at full strength, and how much of the aura's color they keep, so they show dark.</summary>
        const float FeatherAlpha = 0.85f, FeatherShade = 0.28f;
        /// <summary>Rows each sheet is drawn at, as shares of the car's height, up to the sheet's top: two sections curve out to the car's height, one rises straight above it.</summary>
        static readonly float[] Rows = { 0f, 0.5f, 1f };
        /// <summary>Pieces fade out between these distances from the camera, m.</summary>
        const float NearFade = 1.5f, NearGone = 0.5f;
        /// <summary>Room around each piece's sphere when culling, m.</summary>
        const float ViewMargin = 0.3f;
        /// <summary>Halo's rings: their atlas's size, and their opacity at full strength.</summary>
        const float HaloWidth = 1024f, HaloHeight = 512f, RingAlpha = 0.8f;
        /// <summary>Paint lights' distance outside the car's sides, m.</summary>
        const float LightOut = 0.6f;
        /// <summary>How long to wait for driftfx.ytd to load before taking the aura's textures as missing.</summary>
        const int MissingAfterMs = 5000;

        /// <summary>Each AuraColor, and its glow: lighter and brighter, near the car and in the haze.</summary>
        static readonly Color[] Colors =
        {
            Color.FromArgb(0xB0, 0x60, 0xFF), Color.FromArgb(0x40, 0x90, 0xFF), Color.FromArgb(0xE8, 0xEC, 0xFF),
            Color.FromArgb(0xFF, 0x40, 0x40), Color.FromArgb(0x50, 0xFF, 0x70), Color.FromArgb(0xFF, 0xC0, 0x40),
            Color.FromArgb(0xFF, 0x50, 0xC0),
        };
        static readonly Color[] Glows =
        {
            Color.FromArgb(0xE0, 0xA8, 0xFF), Color.FromArgb(0x70, 0xE8, 0xFF), Color.FromArgb(0xFF, 0xFF, 0xFF),
            Color.FromArgb(0xFF, 0xA0, 0x70), Color.FromArgb(0xB0, 0xFF, 0xA0), Color.FromArgb(0xFF, 0xF0, 0xA0),
            Color.FromArgb(0xFF, 0xB0, 0xE8),
        };

        /// <summary>Switch; [Aura] Enabled.</summary>
        public bool On;
        /// <summary>Test: the aura at full level on the car the camera shows.</summary>
        public bool Test;
        /// <summary>Extra text shown at the top of the screen with the measurements, its lines split at ~n~; null for none.</summary>
        public string Info;
        /// <summary>The measurements and Info at the top of the screen, with the test or Info.</summary>
        public bool Readout;
        /// <summary>A replay car's aura: the texture dictionary stays requested by the player's, which owns it.</summary>
        readonly bool sharedTextures;
        public AuraColor ColorChoice;
        /// <summary>0 to 1, on the opacity and the lights.</summary>
        public float Strength = 0.75f;
        public bool Core = true;
        public AuraStyle Style
        {
            get => aura.Style;
            set => aura.Style = value;
        }
        public AuraParticles Particles
        {
            get => aura.Particles;
            set => aura.Particles = value;
        }
        /// <summary>Fewer pieces and no core pass, for fewer triangles; a replay car's own, not followed.</summary>
        public bool Light
        {
            get => aura.Light;
            set => aura.Light = value;
        }
        /// <summary>Paint lights, 0 to 4.</summary>
        public int Lights = 3;
        float lightRange, lightIntensity;

        readonly CarAura aura = new CarAura(new Random());

        public AuraFx(bool sharedTextures = false)
        {
            this.sharedTextures = sharedTextures;
            costOf = CostOf;
            coreCostOf = CoreCostOf;
        }

        /// <summary>A replay car's aura: the player's choices from the menu.</summary>
        public void Follow(AuraFx player)
        {
            Style = player.Style;
            ColorChoice = player.ColorChoice;
            Strength = player.Strength;
            Core = player.Core;
            Particles = player.Particles;
            Lights = player.Lights;
            lightRange = player.lightRange;
            lightIntensity = player.lightIntensity;
        }
        readonly List<AuraWisp> drawn = new List<AuraWisp>();
        int carHandle;
        float level;
        /// <summary>This frame's car height, m, and sheets' lean, for the sheets' bounds and triangles.</summary>
        float carHeight, sheetLean;
        /// <summary>Pieces culled out of view, and left out to fit the triangles, this frame; and the core pass left out.</summary>
        int culled, leftOut;
        bool coreCut;
        /// <summary>Pieces culled this frame; and, to fit the triangles, the core pass and pieces left out, null for none.</summary>
        public int Culled => culled;
        public string FitCut => coreCut || leftOut > 0 || haloCut ? (haloCut ? "fewer rings " : "") + (coreCut ? "no core" : "") + (coreCut && leftOut > 0 ? ", " : "") + (leftOut > 0 ? $"{leftOut} left out" : "") : null;
        readonly Func<AuraWisp, int> costOf, coreCostOf;
        /// <summary>Aura's level, faded, 0 to 1.</summary>
        public float Level => level;

        readonly InputArgument[] args = new InputArgument[24];
        /// <summary>Each AuraStyle's sheet textures, and their cores.</summary>
        static readonly string[] SheetTextures = { "aura_plasma", "aura_aurora", "aura_cloud", "aura_cloud" };
        /// <summary>Each AuraStyle's sheets' opacity, so each looks right at the same strength.</summary>
        static readonly float[] SheetOpacity = { 1f / 3f, 1f, 1f, 0.35f };
        readonly IntPtr[] sheetNames = Array.ConvertAll(SheetTextures, Marshal.StringToHGlobalAnsi);
        readonly IntPtr[] coreNames = Array.ConvertAll(SheetTextures, t => Marshal.StringToHGlobalAnsi(t + "_core"));
        IntPtr dictName = Marshal.StringToHGlobalAnsi(Dict), glowName = Marshal.StringToHGlobalAnsi("aura_glow");
        IntPtr haloName = Marshal.StringToHGlobalAnsi("aura_halo");
        bool requested, checkedTextures, missing;
        AuraStyle checkedStyle;

        /// <summary>One side of a ring in view: its corners, its place in the atlas, and its look.</summary>
        struct RingSide
        {
            public Vector3 TopLeft, TopRight, BottomLeft, BottomRight;
            public float U0, U1, Alpha;
            public int Row;
            public Color Color;
            /// <summary>On the camera's side of the car, drawn over the sheets.</summary>
            public bool Near;
        }

        readonly List<RingSide> ringSides = new List<RingSide>();
        readonly List<int> ringCosts = new List<int>();
        bool haloCut;
        int requestTime, triangles;

        Vector3 camera, cameraRight, cameraUp;

        readonly Stopwatch clock = Stopwatch.StartNew();
        double windowStart, scriptTime;
        int windowFrames;
        float fps, scriptMs;
        readonly ReadoutText text = new ReadoutText(new PointF(500f, 30f));

        public void Load(IniFile ini)
        {
            On = ini.GetValue("Aura", "Enabled", false);
            Style = Parse(ini.GetValue("Aura", "Style", "Plasma"), AuraStyle.Plasma);
            ColorChoice = Parse(ini.GetValue("Aura", "Color", "Purple"), AuraColor.Purple);
            Strength = CarShots.Clamp(ini.GetValue("Aura", "Strength", 0.75f), 0.25f, 1f);
            Particles = Parse(ini.GetValue("Aura", "Particles", "Specks"), AuraParticles.Specks);
            Lights = Math.Max(0, Math.Min(4, ini.GetValue("Aura", "PaintLights", 3)));
            lightRange = CarShots.Clamp(ini.GetValue("Aura", "LightRange", 4f), 0.1f, 50f);
            lightIntensity = CarShots.Clamp(ini.GetValue("Aura", "LightIntensity", 0.25f), 0f, 100f);
        }

        static T Parse<T>(string text, T fallback) where T : struct
        {
            return Enum.TryParse(text.Trim(), true, out T value) && Enum.IsDefined(typeof(T), value) ? value : fallback;
        }

        /// <summary>
        /// Moves and draws the aura for this frame at target level, 0 to 1, faded to, quickly when falling with quickFall; car
        /// can be null. Call after DriftFX draws, the player's before replay cars', for the shared triangles.
        /// </summary>
        public void Update(Vehicle car, float target, float dt, bool quickFall = false)
        {
            double start = clock.Elapsed.TotalSeconds;
            bool hasCar = car != null && car.Exists();
            if (!hasCar || car.Handle != carHandle)
            {
                aura.Wisps.Clear();
                level = 0f;
                carHandle = hasCar ? car.Handle : 0;
            }
            target = hasCar ? Math.Max(0f, Math.Min(1f, target)) : 0f;
            level = target > level ? Math.Min(target, level + dt / RiseTime) : Math.Max(target, level - dt / (quickFall ? QuickFallTime : FallTime));
            if (!hasCar || (level <= 0f && !aura.Busy) || !LoadTextures())
            {
                triangles = culled = leftOut = 0;
                coreCut = false;
                Measure(start);
                DrawInfo();
                return;
            }

            car.Model.GetDimensions(out Vector3 min, out Vector3 max);
            aura.Update(dt, level, new FxCar { Position = car.Position, Right = car.RightVector, Forward = car.ForwardVector, Up = car.UpVector, Min = min, Max = max });
            DrawLights(car, min, max);
            Draw(car, min, max);
            Measure(start);
            DrawInfo();
        }

        /// <summary>With the test or Info: the measurements, and Info's lines, at the top of the screen.</summary>
        void DrawInfo()
        {
            if (Readout && (Test || Info != null))
            {
                text.Draw($"aura {level:F2}   {fps:F0} FPS   script {scriptMs:F2} ms   {aura.Wisps.Count} pieces   {triangles} triangles   {culled} culled"
                    + (FitCut != null ? ", ~r~" + FitCut + "~s~" : "")
                    + "~n~" + DriftFx.FrameTriangles + (Info != null ? "~n~" + Info : ""));
            }
        }

        /// <summary>True once driftfx.ytd is loaded with the aura's textures; notifies once when they're missing.</summary>
        bool LoadTextures()
        {
            if (!requested)
            {
                // Its own request, so the game doesn't unload the textures while they're drawn.
                requested = true;
                requestTime = Game.GameTime;
                Function.Call(Hash.REQUEST_STREAMED_TEXTURE_DICT, Dict, false);
            }
            if (!Function.Call<bool>(Hash.HAS_STREAMED_TEXTURE_DICT_LOADED, Dict))
            {
                Function.Call(Hash.REQUEST_STREAMED_TEXTURE_DICT, Dict, false);
                if (!missing && Game.GameTime - requestTime > MissingAfterMs)
                {
                    missing = true;
                    if (!sharedTextures)
                    {
                        GameApi.Notify("~b~DriftPhysicsV~w~: aura textures not found. Install driftfx.ytd.");
                    }
                }
                return false;
            }
            if (!checkedTextures || checkedStyle != Style)
            {
                // A missing texture reads as 4 by 4.
                checkedTextures = true;
                checkedStyle = Style;
                missing = Function.Call<Vector3>(Hash.GET_TEXTURE_RESOLUTION, Dict, Style == AuraStyle.Halo ? "aura_halo" : SheetTextures[(int)Style]).X <= 4f;
                if (missing && !sharedTextures)
                {
                    GameApi.Notify("~b~DriftPhysicsV~w~: driftfx.ytd has no aura textures. Install the current one.");
                }
            }
            return !missing;
        }

        /// <summary>Looks for the aura's textures again, and can notify again.</summary>
        public void Retry()
        {
            checkedTextures = missing = false;
            requestTime = Game.GameTime;
        }

        void DrawLights(Vehicle car, Vector3 min, Vector3 max)
        {
            if (Lights <= 0)
            {
                return;
            }
            float midY = (min.Y + max.Y) / 2f, midZ = (min.Z + max.Z) / 2f;
            Vector3 left = new Vector3(min.X - LightOut, midY, midZ), right = new Vector3(max.X + LightOut, midY, midZ);
            Vector3 roof = new Vector3(0f, midY, max.Z + LightOut), rear = new Vector3(0f, min.Y - LightOut, midZ);
            Vector3[] places = Lights == 1 ? new[] { roof }
                : Lights == 2 ? new[] { left, right }
                : Lights == 3 ? new[] { left, right, rear }
                : new[] { left, right, new Vector3(0f, max.Y + LightOut, midZ), rear };
            Color c = Colors[(int)ColorChoice];
            foreach (Vector3 place in places)
            {
                Vector3 at = car.GetOffsetPosition(place);
                Function.Call(Hash.DRAW_LIGHT_WITH_RANGE, at.X, at.Y, at.Z, (int)c.R, (int)c.G, (int)c.B, lightRange, lightIntensity * level * Strength);
            }
        }

        void Draw(Vehicle car, Vector3 min, Vector3 max)
        {
            triangles = culled = leftOut = 0;
            coreCut = haloCut = false;
            camera = Function.Call<Vector3>(Hash.GET_FINAL_RENDERED_CAM_COORD);
            Vector3 rotation = Function.Call<Vector3>(Hash.GET_FINAL_RENDERED_CAM_ROT, 2);
            double pitch = rotation.X * Math.PI / 180.0, yaw = rotation.Z * Math.PI / 180.0;
            var forward = new Vector3((float)(-Math.Sin(yaw) * Math.Cos(pitch)), (float)(Math.Cos(yaw) * Math.Cos(pitch)), (float)Math.Sin(pitch));
            cameraRight = new Vector3((float)Math.Cos(yaw), (float)Math.Sin(yaw), 0f);
            cameraUp = Vector3.Cross(cameraRight, forward);

            var frame = new FxCar { Position = car.Position, Right = car.RightVector, Forward = car.ForwardVector, Up = car.UpVector };
            // None from inside the car, as in first person.
            Vector3 local = camera - frame.Position;
            float lx = Vector3.Dot(local, frame.Right), ly = Vector3.Dot(local, frame.Forward), lz = Vector3.Dot(local, frame.Up);
            if (lx > min.X && lx < max.X && ly > min.Y && ly < max.Y && lz > min.Z && lz < max.Z)
            {
                return;
            }

            float lean = CarAura.Lean(Vector3.Dot(car.Velocity, frame.Forward));
            float alpha = level * Strength * Opacity;
            Color color = Colors[(int)ColorChoice], glow = Glows[(int)ColorChoice];
            carHeight = max.Z - min.Z;
            sheetLean = lean;
            // A rolled camera's view fits in a square of its diagonal.
            float tanY = (float)Math.Tan(Function.Call<float>(Hash.GET_FINAL_RENDERED_CAM_FOV) * Math.PI / 360.0), tanX = tanY * Screen.AspectRatio;
            if (Math.Abs(rotation.Y) > 0.5f)
            {
                tanX = tanY = (float)Math.Sqrt(tanX * tanX + tanY * tanY);
            }
            drawn.Clear();
            foreach (AuraWisp w in aura.Wisps)
            {
                Vector3 at = w.Part == AuraPart.Feather ? CarAura.FeatherAt(w) : frame.At(w.Base.X, w.Base.Y, w.Base.Z);
                w.Distance = (at - camera).Length();
                if (alpha * CarAura.Fade(w) * Near(w.Distance) <= 0f)
                {
                    continue;
                }
                Bounds(frame, w, at, out Vector3 center, out float radius);
                if (CarAura.InView(center, radius + ViewMargin, camera, forward, cameraRight, cameraUp, tanX, tanY))
                {
                    drawn.Add(w);
                }
                else
                {
                    culled++;
                }
            }
            int fitting = drawn.Count, wanted = 0;
            bool hasCore = Core && !Light && Style != AuraStyle.Halo;
            foreach (AuraWisp w in drawn)
            {
                wanted += CostOf(w) + (hasCore ? CoreCostOf(w) : 0);
            }
            int rings = FindRingSides(frame, min, max, lean, forward, tanX, tanY, level * Strength, color, glow, out int ringsWanted);
            DriftFx.AuraWants(wanted + ringsWanted);
            bool core = CarAura.Fit(drawn, costOf, coreCostOf, DriftFx.TrianglesLeft - rings, hasCore);
            leftOut = fitting - drawn.Count;
            coreCut = hasCore && !core;
            DrawRingSides(false);
            // Haze first, behind everything; then the rest far to near.
            drawn.Sort((a, b) => a.Part == AuraPart.Haze != (b.Part == AuraPart.Haze) ? (a.Part == AuraPart.Haze ? -1 : 1) : b.Distance.CompareTo(a.Distance));
            foreach (AuraWisp w in drawn)
            {
                float a = alpha * CarAura.Fade(w) * Near(w.Distance);
                switch (w.Part)
                {
                    case AuraPart.Haze:
                        Upright(frame, w.Base, w.Width, w.Height, 0f, glowName, 0f, 0f, 0.25f, 1f, w.Mirror, glow, a * HazeAlpha, GlowWidth, GlowHeight);
                        break;
                    case AuraPart.Speck:
                        Vector3 speck = CarAura.SpeckAt(w);
                        Speck(frame.At(speck.X, speck.Y, speck.Z), w.Width, a);
                        break;
                    case AuraPart.Feather:
                        var dark = Color.FromArgb((int)(color.R * FeatherShade), (int)(color.G * FeatherShade), (int)(color.B * FeatherShade));
                        Feather(CarAura.FeatherAt(w), w.Width, CarAura.FeatherTilt(w), w.Variant, w.Mirror, dark, a / Opacity * FeatherAlpha);
                        break;
                    default:
                        int cell = CarAura.Cell(w), column = cell % Columns, row = cell / Columns;
                        float u0 = (float)column / Columns, v0 = (float)row / CellRows, u1 = u0 + 1f / Columns, v1 = v0 + 1f / CellRows;
                        float height = SheetHeight(w);
                        a *= SheetOpacity[(int)Style];
                        Sheet(frame, w, height, max.Z - min.Z, lean, sheetNames[(int)Style], u0, v0, u1, v1, color, a);
                        if (core)
                        {
                            Sheet(frame, w, height, max.Z - min.Z, lean, coreNames[(int)Style], u0, v0, u1, v1, glow, a);
                        }
                        break;
                }
            }
            DrawRingSides(true);
        }

        /// <summary>
        /// Fills ringSides with Halo's rings in view, leaving out the oldest that don't fit; returns their triangles, and those of
        /// all in view.
        /// </summary>
        int FindRingSides(FxCar frame, Vector3 min, Vector3 max, float lean, Vector3 forward, float tanX, float tanY, float alpha, Color color, Color glow, out int wanted)
        {
            ringSides.Clear();
            ringCosts.Clear();
            wanted = 0;
            if (Style != AuraStyle.Halo)
            {
                return 0;
            }
            int left = DriftFx.TrianglesLeft;
            foreach (HaloRing r in aura.Halo.Rings)
            {
                int before = ringSides.Count;
                AddRing(frame, r, min, max, lean, forward, tanX, tanY, alpha * RingAlpha * HaloRings.Fade(r), Mix(glow, color, r.Age / HaloRings.Life));
                ringCosts.Add(2 * (ringSides.Count - before));
            }
            int skip = HaloRings.LeaveOut(ringCosts, left), skipped = 0;
            for (int i = 0; i < ringCosts.Count; i++)
            {
                wanted += ringCosts[i];
                skipped += i < skip ? ringCosts[i] : 0;
            }
            ringSides.RemoveRange(0, skipped / 2);
            int rings = wanted - skipped;
            haloCut = rings < wanted;
            return rings;
        }

        /// <summary>Adds the sides in view of a ring, leaning back by lean of its height.</summary>
        void AddRing(FxCar frame, HaloRing ring, Vector3 min, Vector3 max, float lean, Vector3 forward, float tanX, float tanY, float alpha, Color color)
        {
            int sides = Light ? HaloRings.LightSegments : HaloRings.Segments;
            Vector3 middle = frame.At((min.X + max.X) / 2f, (min.Y + max.Y) / 2f, (min.Z + max.Z) / 2f), lastLow = Vector3.Zero, lastHigh = Vector3.Zero;
            for (int i = 0; i <= sides; i++)
            {
                float around = (float)i / sides;
                Vector3 low = HaloRings.Point(ring, around, false, min, max), high = HaloRings.Point(ring, around, true, min, max);
                low = frame.At(low.X, low.Y - lean * (low.Z - min.Z), low.Z);
                high = frame.At(high.X, high.Y - lean * (high.Z - min.Z), high.Z);
                if (i > 0)
                {
                    Vector3 center = (low + high + lastLow + lastHigh) * 0.25f;
                    Vector3 facing = Vector3.Normalize(Vector3.Cross(high - lastLow, lastHigh - low));
                    float a = alpha * Near((center - camera).Length()) * HaloRings.EdgeOn(Vector3.Dot(facing, Vector3.Normalize(camera - center)));
                    if (a > 0.004f && CarAura.InView(center, (high - lastLow).Length() / 2f + ViewMargin, camera, forward, cameraRight, cameraUp, tanX, tanY))
                    {
                        var side = new RingSide
                        {
                            TopLeft = lastHigh, TopRight = high, BottomLeft = lastLow, BottomRight = low, U0 = (float)(i - 1) / sides, U1 = around,
                            Alpha = a, Row = ring.Variant, Color = color, Near = Vector3.Dot(center - middle, camera - middle) > 0f,
                        };
                        // Rings are seen from both sides; only counterclockwise triangles show.
                        if (Vector3.Dot(Vector3.Cross(high - lastHigh, lastLow - lastHigh), camera - center) > 0f)
                        {
                            (side.TopLeft, side.TopRight, side.BottomLeft, side.BottomRight) = (side.TopRight, side.TopLeft, side.BottomRight, side.BottomLeft);
                            (side.U0, side.U1) = (side.U1, side.U0);
                        }
                        ringSides.Add(side);
                    }
                }
                lastLow = low;
                lastHigh = high;
            }
        }

        void DrawRingSides(bool near)
        {
            foreach (RingSide s in ringSides)
            {
                if (s.Near == near)
                {
                    float inset = s.U0 < s.U1 ? 0.5f / HaloWidth : -0.5f / HaloWidth;
                    Face(haloName, s.Color, s.Alpha, s.TopLeft, s.TopRight, s.BottomLeft, s.BottomRight, s.U0 + inset, (float)s.Row / HaloRings.Variants + 0.5f / HaloHeight,
                        s.U1 - inset, (s.Row + 1f) / HaloRings.Variants - 0.5f / HaloHeight);
                }
            }
        }

        static Color Mix(Color a, Color b, float share) =>
            Color.FromArgb((int)(a.R + (b.R - a.R) * share), (int)(a.G + (b.G - a.G) * share), (int)(a.B + (b.B - a.B) * share));

        /// <summary>
        /// A sphere around a piece this frame, at at, for culling: a sheet's up its height, curving out, swaying, and
        /// leaning back.
        /// </summary>
        void Bounds(FxCar frame, AuraWisp w, Vector3 at, out Vector3 center, out float radius)
        {
            switch (w.Part)
            {
                case AuraPart.Sheet:
                    float height = SheetHeight(w);
                    center = at + frame.Up * (height / 2f) - frame.Forward * (sheetLean * height / 2f);
                    radius = height / 2f * (1f + sheetLean) + w.Width / 2f + CarAura.Bulge + w.SwaySize;
                    break;
                case AuraPart.Haze:
                    center = at + frame.Up * (w.Height / 2f);
                    radius = (w.Height + w.Width) / 2f;
                    break;
                case AuraPart.Speck:
                    Vector3 speck = CarAura.SpeckAt(w);
                    center = frame.At(speck.X, speck.Y, speck.Z);
                    radius = w.Width;
                    break;
                default:
                    center = at;
                    radius = w.Width;
                    break;
            }
        }

        /// <summary>A sheet's height this frame, by the level.</summary>
        float SheetHeight(AuraWisp w) => CarAura.HeightNow(w) * (0.6f + 0.4f * level);

        /// <summary>A piece's triangles, without the core pass; and the core pass's, sheets only.</summary>
        int CostOf(AuraWisp w) => w.Part == AuraPart.Sheet ? 2 * SheetSections(SheetHeight(w), carHeight) : 2;
        int CoreCostOf(AuraWisp w) => w.Part == AuraPart.Sheet ? CostOf(w) : 0;

        /// <summary>A sheet's sections, as Sheet draws them: one up to each row below its top, and one to its top.</summary>
        static int SheetSections(float height, float carHeight)
        {
            int sections = 1;
            for (int i = 1; i < Rows.Length; i++)
            {
                sections += Rows[i] * carHeight < height ? 1 : 0;
            }
            return sections;
        }

        static float Near(float distance) => Math.Max(0f, Math.Min(1f, (distance - NearGone) / (NearFade - NearGone)));

        /// <summary>
        /// A cell standing on a base in the car's frame, turned about the car's up axis to face the camera, its top leaning
        /// back by lean of its height; for haze.
        /// </summary>
        void Upright(FxCar frame, Vector3 baseLocal, float width, float height, float lean, IntPtr texture, float u0, float v0, float u1, float v1,
            bool mirror, Color color, float alpha, float texWidth, float texHeight)
        {
            Vector3 bottom = frame.At(baseLocal.X, baseLocal.Y, baseLocal.Z);
            Vector3 across = Vector3.Cross(frame.Up, camera - bottom);
            if (across.LengthSquared() < 1e-6f)
            {
                return;
            }
            across.Normalize();
            across *= width / 2f;
            Vector3 top = bottom + frame.Up * height - frame.Forward * (lean * height);
            // Half a texel in from the cell's edges.
            u0 += 0.5f / texWidth;
            u1 -= 0.5f / texWidth;
            v0 += 0.5f / texHeight;
            v1 -= 0.5f / texHeight;
            if (mirror)
            {
                (u0, u1) = (u1, u0);
            }
            Face(texture, color, alpha, top - across, top + across, bottom - across, bottom + across, u0, v0, u1, v1);
        }

        /// <summary>
        /// A sheet standing on its base in the car's frame, drawn in sections between Rows: each row turned about the car's
        /// up axis to face the camera, curving out from the car up to its height and straight above, swaying from side to
        /// side, and leaning back by lean of its height.
        /// </summary>
        void Sheet(FxCar frame, AuraWisp w, float height, float carHeight, float lean, IntPtr texture, float u0, float v0, float u1, float v1,
            Color color, float alpha)
        {
            Vector3 bottom = frame.At(w.Base.X, w.Base.Y, w.Base.Z), way = frame.Turn(w.Out);
            // Sideways along the ring; across the car for a roof sheet.
            Vector3 side = w.Out == Vector3.Zero ? frame.Right : Vector3.Cross(frame.Up, way);
            u0 += 0.5f / AtlasWidth;
            u1 -= 0.5f / AtlasWidth;
            v0 += 0.5f / AtlasHeight;
            v1 -= 0.5f / AtlasHeight;
            if (w.Mirror)
            {
                (u0, u1) = (u1, u0);
            }
            Vector3 lowCenter = bottom, lowAcross = Vector3.Zero;
            float lowShare = 0f;
            for (int i = 0; i <= Rows.Length; i++)
            {
                // The rows below the sheet's top, then the top.
                float rise = i < Rows.Length ? Rows[i] * carHeight : height;
                if (i > 0 && i < Rows.Length && rise >= height)
                {
                    continue;
                }
                float share = rise / height;
                Vector3 center = bottom + frame.Up * rise + way * CarAura.OutAt(rise, carHeight) + side * CarAura.SwayAt(w, share)
                    - frame.Forward * (lean * rise);
                Vector3 across = Vector3.Cross(frame.Up, camera - center);
                if (across.LengthSquared() < 1e-6f)
                {
                    return;
                }
                across.Normalize();
                across *= w.Width / 2f;
                if (i > 0)
                {
                    // Texture rows run top to bottom.
                    float vTop = v1 - (v1 - v0) * share, vBottom = v1 - (v1 - v0) * lowShare;
                    Face(texture, color, alpha, center - across, center + across, lowCenter - lowAcross, lowCenter + lowAcross, u0, vTop, u1, vBottom);
                }
                lowCenter = center;
                lowAcross = across;
                lowShare = share;
            }
        }

        /// <summary>A feather facing the camera, turned by tilt, deg, from the glow atlas's feather cells.</summary>
        void Feather(Vector3 center, float size, float tilt, int variant, bool mirror, Color color, float alpha)
        {
            double angle = tilt * Math.PI / 180.0;
            float sin = (float)Math.Sin(angle) * size / 2f, cos = (float)Math.Cos(angle) * size / 2f;
            Vector3 x = cameraRight * cos + cameraUp * sin, y = cameraUp * cos - cameraRight * sin;
            float u0 = 0.5f + 0.25f * variant + 0.5f / GlowWidth, u1 = 0.75f + 0.25f * variant - 0.5f / GlowWidth;
            if (mirror)
            {
                (u0, u1) = (u1, u0);
            }
            Face(glowName, color, alpha, center - x + y, center + x + y, center - x - y, center + x - y, u0, 0.5f / GlowHeight, u1, 1f - 0.5f / GlowHeight);
        }

        /// <summary>A white speck facing the camera.</summary>
        void Speck(Vector3 center, float size, float alpha)
        {
            Vector3 x = cameraRight * (size / 2f), y = cameraUp * (size / 2f);
            float u0 = 0.25f + 0.5f / GlowWidth, u1 = 0.5f - 0.5f / GlowWidth, v0 = 0.5f / GlowHeight, v1 = 1f - 0.5f / GlowHeight;
            Face(glowName, Color.White, alpha, center - x + y, center + x + y, center - x - y, center + x - y, u0, v0, u1, v1);
        }

        /// <summary>A textured rectangle, as two triangles counterclockwise from its front.</summary>
        void Face(IntPtr texture, Color color, float alpha, Vector3 topLeft, Vector3 topRight, Vector3 bottomLeft, Vector3 bottomRight, float u0, float v0, float u1, float v1)
        {
            int a = (int)(Math.Min(1f, alpha) * 255f + 0.5f);
            Triangle(texture, color, a, topLeft, u0, v0, bottomRight, u1, v1, topRight, u1, v0);
            Triangle(texture, color, a, topLeft, u0, v0, bottomLeft, u0, v1, bottomRight, u1, v1);
        }

        void Triangle(IntPtr texture, Color color, int alpha, Vector3 a, float ua, float va, Vector3 b, float ub, float vb, Vector3 c, float uc, float vc)
        {
            if (!DriftFx.TakeTriangle())
            {
                return;
            }
            Set(0, a);
            Set(3, b);
            Set(6, c);
            args[9] = (int)color.R;
            args[10] = (int)color.G;
            args[11] = (int)color.B;
            args[12] = alpha;
            args[13] = dictName;
            args[14] = texture;
            Set(15, new Vector3(ua, va, 0f));
            Set(18, new Vector3(ub, vb, 0f));
            Set(21, new Vector3(uc, vc, 0f));
            Function.Call(Hash.DRAW_TEXTURED_POLY, args);
            triangles++;
        }

        void Set(int i, Vector3 v)
        {
            args[i] = v.X;
            args[i + 1] = v.Y;
            args[i + 2] = v.Z;
        }

        /// <summary>Frame rate, and the aura's time per frame, averaged over half a second.</summary>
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

        public void Dispose()
        {
            if (requested && !sharedTextures)
            {
                Function.Call(Hash.SET_STREAMED_TEXTURE_DICT_AS_NO_LONGER_NEEDED, Dict);
            }
            foreach (IntPtr name in new[] { dictName, glowName, haloName })
            {
                Marshal.FreeHGlobal(name);
            }
            for (int i = 0; i < sheetNames.Length; i++)
            {
                Marshal.FreeHGlobal(sheetNames[i]);
                Marshal.FreeHGlobal(coreNames[i]);
                sheetNames[i] = coreNames[i] = IntPtr.Zero;
            }
            dictName = glowName = haloName = IntPtr.Zero;
        }
    }
}
