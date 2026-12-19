// Dash cam's telemetry stamp: burned into the picture, exported, or both. Plan: references/dashcam-realism-plan.md.

using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using T = DriftPhysics.GaugeTextures;

namespace DriftPhysics
{
    /// <summary>
    /// The stamp along the bottom of the views in [DashCam] Cameras, from the car the camera shows: drawn from stamp.dds
    /// in driftgauge.ytd, as text or on a strip, and written to a CSV and an SRT file for each time it turns on.
    /// </summary>
    sealed class StampFx : IDisposable
    {
        /// <summary>SET_SCRIPT_GFX_DRAW_ORDER after the HUD.</summary>
        const int DrawOrder = 7, DrawOrderDefault = 4;
        const int MissingAfterMs = 5000;
        /// <summary>Text's baseline above the bottom, and the strip's height, in cap heights.</summary>
        const float TextBaseline = 1.2f, StripHeight = 2.8f;
        static readonly Color TextColor = Color.FromArgb(240, 240, 240);

        public StampMode Mode;
        public StampStyle Style;
        public readonly StampFormat Format = new StampFormat();
        readonly StampClock clock = new StampClock();
        readonly GMeter gMeter = new GMeter();
        int gCar;
        /// <summary>Cap height, share of the screen's height; side margin, share of its width.</summary>
        float size = 0.015f, margin = 0.025f;
        float stripOpacity = 1f, shadow = 0.5f;
        DateTime? startDate;
        readonly string dir;

        bool shown, wasPlaying;
        DateTime start;
        float heldHeading, heldX, heldY;
        string[] lines = { "", "", "" };

        bool requested, checkedLayout, outdated, missingNotified;
        int requestTime;

        StreamWriter csv, srt;
        readonly Stopwatch watch = new Stopwatch();
        int cue;
        double cueStart;
        string cueText;
        bool exportFailed;

        /// <summary>Strip's or text's area, in shares of the screen: for the shader, which keeps the stamp above rain and wipers.</summary>
        public RectangleF Area { get; private set; }

        public bool BurnedIn => Mode == StampMode.BurnedIn || Mode == StampMode.Both;
        bool Exported => Mode == StampMode.Exported || Mode == StampMode.Both;

        public StampFx(string dir)
        {
            this.dir = dir;
        }

        public void Load(IniFile ini)
        {
            Mode = Parse(ini.GetValue("Stamp", "Stamp", "Off"), StampMode.Off);
            Style = Parse(ini.GetValue("Stamp", "Style", "Text"), StampStyle.Text);
            Format.Speed = Parse(ini.GetValue("Stamp", "Speed", "Left"), StampPlace.Left);
            Format.Compass = Parse(ini.GetValue("Stamp", "Compass", "Off"), StampPlace.Off);
            Format.Coordinates = Parse(ini.GetValue("Stamp", "Coordinates", "Off"), StampPlace.Off);
            Format.Label = Parse(ini.GetValue("Stamp", "Label", "Middle"), StampPlace.Middle);
            Format.DateTime = Parse(ini.GetValue("Stamp", "DateTime", "Right"), StampPlace.Right);
            Format.LabelText = ini.GetValue("Stamp", "LabelText", "DPV V180R").Trim();
            Format.DateOrder = Parse(ini.GetValue("Stamp", "DateOrder", "MDY"), StampDateOrder.MDY);
            Format.Hour12 = ini.GetValue("Stamp", "Hour12", true);
            string date = ini.GetValue("Stamp", "Date", "").Trim();
            startDate = DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d)
                ? d : (DateTime?)null;
            clock.Rate = CarShots.Clamp(ini.GetValue("Stamp", "Rate", 1f), 0.2f, 30f);
            clock.Lag = CarShots.Clamp(ini.GetValue("Stamp", "Lag", 1f), 0f, 5f);
            size = CarShots.Clamp(ini.GetValue("Stamp", "Size", 1.5f), 0.5f, 5f) / 100f;
            margin = CarShots.Clamp(ini.GetValue("Stamp", "Margin", 2.5f), 0f, 20f) / 100f;
            stripOpacity = CarShots.Clamp(ini.GetValue("Stamp", "StripOpacity", 1f), 0f, 1f);
            shadow = CarShots.Clamp(ini.GetValue("Stamp", "Shadow", 0.5f), 0f, 1f);
        }

        static TEnum Parse<TEnum>(string text, TEnum fallback) where TEnum : struct
            => Enum.TryParse(text.Trim(), true, out TEnum value) && Enum.IsDefined(typeof(TEnum), value) ? value : fallback;

        /// <summary>
        /// Call each frame: car is the one the camera shows, inView the view is one of [DashCam] Cameras', fisheye the
        /// fisheye curves it, playing a replay plays; a new playback starts the stamp again.
        /// </summary>
        public void Update(Vehicle car, bool inView, bool fisheye, bool mph, bool playing)
        {
            Area = RectangleF.Empty;
            bool restart = playing && !wasPlaying;
            wasPlaying = playing;
            bool on = Mode != StampMode.Off && inView && car != null && car.Exists();
            if (!on)
            {
                if (shown)
                {
                    Close();
                }
                shown = false;
                return;
            }
            if (!shown || restart)
            {
                Begin();
            }
            shown = true;
            Format.Mph = mph;
            Vector3 position = car.Position;
            Vector3 velocity = car.Velocity;
            float speed = velocity.Length();
            clock.Update(speed, Game.LastFrameTime);
            if (car.Handle != gCar)
            {
                gCar = car.Handle;
                gMeter.Reset();
            }
            Vector3 forward = car.ForwardVector, right = car.RightVector;
            gMeter.Update(velocity.X, velocity.Y, velocity.Z, forward.X, forward.Y, forward.Z, right.X, right.Y, right.Z, Game.LastFrameTime);
            if (clock.Ticked)
            {
                heldHeading = car.Heading;
                heldX = position.X;
                heldY = position.Y;
            }
            DateTime now = start.AddSeconds(Math.Floor(clock.Elapsed));
            lines = Format.Lines(clock.Speed, heldHeading, heldX, heldY, now);
            if (Exported != (csv != null))
            {
                // Export turned on or off while the stamp shows.
                if (Exported && !exportFailed)
                {
                    Open();
                }
                else if (!Exported)
                {
                    Close();
                }
            }
            if (csv != null)
            {
                Export(now, speed, car.Heading, position,
                    new StampDrive(car.CurrentGear, car.CurrentRPM, car.ThrottlePower, car.BrakePower, gMeter.Long, gMeter.Lat));
            }
            if (BurnedIn)
            {
                Draw(fisheye ? StampStyle.Strip : Style);
            }
        }

        /// <summary>Starts the clock at the game clock's time of day, on the INI's date or today's; and new files.</summary>
        void Begin()
        {
            Close();
            clock.Restart();
            gMeter.Reset();
            start = StampTime.At(startDate ?? DateTime.Today, Function.Call<int>(Hash.GET_CLOCK_HOURS),
                Function.Call<int>(Hash.GET_CLOCK_MINUTES), Function.Call<int>(Hash.GET_CLOCK_SECONDS), 0f);
            if (Exported && !exportFailed)
            {
                Open();
            }
        }

        void Draw(StampStyle style)
        {
            if (!TexturesReady())
            {
                return;
            }
            float aspect = Screen.AspectRatio;
            float capY = size, capX = size / aspect;
            float baseline = 1f - TextBaseline * capY;
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_ORDER, DrawOrder);
            if (style == StampStyle.Strip)
            {
                float h = StripHeight * capY;
                Area = new RectangleF(0f, 1f - h, 1f, h);
                baseline = 1f - h / 2f + capY / 2f;
                if (stripOpacity > 0f)
                {
                    Function.Call(Hash.DRAW_RECT, 0.5f, 1f - h / 2f, 1f, h, 0, 0, 0, (int)(stripOpacity * 255f), false);
                }
            }
            float advance = T.StampAdvance * capX;
            float[] lefts =
            {
                margin,
                0.5f - lines[1].Length * advance / 2f,
                1f - margin - lines[2].Length * advance,
            };
            if (style == StampStyle.Text)
            {
                Area = StampLayout.TextArea(lines, lefts, advance, baseline, capY);
            }
            if (style == StampStyle.Text && shadow > 0f)
            {
                for (int i = 0; i < 3; i++)
                {
                    Text("stamp_shadow", lines[i], lefts[i], baseline, capX, capY, Color.FromArgb((int)(shadow * 255f), 0, 0, 0));
                }
            }
            for (int i = 0; i < 3; i++)
            {
                Text("stamp", lines[i], lefts[i], baseline, capX, capY, TextColor);
            }
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_ORDER, DrawOrderDefault);
        }

        /// <summary>Text from its left edge and baseline, in shares of the screen, a cell for each character.</summary>
        static void Text(string texture, string text, float left, float baseline, float capX, float capY, Color color)
        {
            float w = T.StampCellWidth * capX, h = T.StampCellHeight * capY;
            float advance = T.StampAdvance * capX;
            float y = baseline - (T.StampBaseline - T.StampCellHeight / 2f) * capY;
            for (int i = 0; i < text.Length; i++)
            {
                int k = T.StampChars.IndexOf(text[i]);
                if (k <= 0)
                {
                    continue;
                }
                float u = k % T.StampColumns * T.StampCellU, v = k / T.StampColumns * T.StampCellV;
                Function.Call(Hash.DRAW_SPRITE_ARX_WITH_UV, T.Dict, texture, left + (i + 0.5f) * advance, y, w, h,
                    u, v, u + T.StampCellU, v + T.StampCellV, 0f, (int)color.R, (int)color.G, (int)color.B, (int)color.A, 0);
            }
        }

        /// <summary>
        /// driftgauge.ytd loaded with the stamp's textures; requested here too, so the game doesn't unload it while it's
        /// drawn. Tells the player once when it's missing or from an earlier version.
        /// </summary>
        bool TexturesReady()
        {
            if (!requested)
            {
                requested = true;
                requestTime = Game.GameTime;
                Function.Call(Hash.REQUEST_STREAMED_TEXTURE_DICT, T.Dict, false);
            }
            if (Function.Call<bool>(Hash.HAS_STREAMED_TEXTURE_DICT_LOADED, T.Dict))
            {
                if (!checkedLayout)
                {
                    checkedLayout = true;
                    Vector3 res = Function.Call<Vector3>(Hash.GET_TEXTURE_RESOLUTION, T.Dict, "stamp");
                    outdated = (int)res.X != T.StampWidth || (int)res.Y != T.StampHeight;
                    if (outdated)
                    {
                        GameApi.Notify("~b~DriftPhysicsV~w~: driftgauge.ytd has no stamp textures. Install the current one.");
                    }
                }
                return !outdated;
            }
            if (!missingNotified && Game.GameTime - requestTime > MissingAfterMs)
            {
                missingNotified = true;
                GameApi.Notify("~b~DriftPhysicsV~w~: stamp textures not found. Install driftgauge.ytd.");
            }
            return false;
        }

        void Open()
        {
            try
            {
                Directory.CreateDirectory(dir);
                string name = "stamp-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                var utf8 = new UTF8Encoding(false);
                csv = new StreamWriter(Path.Combine(dir, name + ".csv"), false, utf8) { NewLine = "\n" };
                srt = new StreamWriter(Path.Combine(dir, name + ".srt"), false, utf8);
                csv.WriteLine(StampExport.CsvHeader);
                watch.Restart();
                cue = 0;
                cueText = null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Fail(e);
            }
        }

        void Export(DateTime now, float speed, float heading, Vector3 position, StampDrive drive)
        {
            if (csv == null)
            {
                return;
            }
            try
            {
                double t = watch.Elapsed.TotalSeconds;
                csv.WriteLine(StampExport.CsvRow(DateTime.Now, t, now, speed, heading, position.X, position.Y, clock.Speed, drive));
                string text = StampExport.Text(lines);
                if (text != cueText)
                {
                    WriteCue(t);
                    cueText = text;
                    cueStart = t;
                }
            }
            catch (Exception e) when (e is IOException || e is ObjectDisposedException)
            {
                Fail(e);
            }
        }

        /// <summary>Writes the cue showing until t, s.</summary>
        void WriteCue(double t)
        {
            if (cueText != null && srt != null)
            {
                srt.Write(StampExport.SrtCue(++cue, cueStart, t, cueText));
            }
        }

        void Close()
        {
            try
            {
                WriteCue(watch.Elapsed.TotalSeconds);
            }
            catch (Exception e) when (e is IOException || e is ObjectDisposedException)
            {
                exportFailed = true;
            }
            csv?.Dispose();
            srt?.Dispose();
            csv = null;
            srt = null;
            cueText = null;
            watch.Reset();
        }

        void Fail(Exception e)
        {
            exportFailed = true;
            csv?.Dispose();
            srt?.Dispose();
            csv = null;
            srt = null;
            GameApi.Notify("~b~DriftPhysicsV~w~: stamp files can't be written: " + e.Message);
        }

        public void Dispose()
        {
            Close();
            if (requested)
            {
                Function.Call(Hash.SET_STREAMED_TEXTURE_DICT_AS_NO_LONGER_NEEDED, T.Dict);
                requested = false;
            }
        }
    }
}
