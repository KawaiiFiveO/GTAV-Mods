// Dash cam's telemetry stamp, without game calls. Plan: references/dashcam-realism-plan.md.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;

namespace DriftPhysics
{
    enum StampMode
    {
        Off,
        BurnedIn,
        Exported,
        Both,
    }

    enum StampStyle
    {
        Text,
        Strip,
    }

    enum StampPlace
    {
        Off,
        Left,
        Middle,
        Right,
    }

    enum StampDateOrder
    {
        MDY,
        DMY,
        YMD,
    }

    /// <summary>The stamp's text: each field's place, left, middle, or right, and how it's written.</summary>
    sealed class StampFormat
    {
        const float KmhPerMs = 3.6f, MphPerMs = 2.236936f;
        /// <summary>Map position of Los Santos's origin, as a place in Los Angeles, deg; and meters per degree of latitude.</summary>
        const double OriginLat = 34.0522, OriginLon = -118.2437, MetersPerDegree = 111320.0;
        static readonly string[] Points = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

        public StampPlace Speed = StampPlace.Left, Compass = StampPlace.Off, Coordinates = StampPlace.Off;
        public StampPlace Label = StampPlace.Middle, DateTime = StampPlace.Right;
        public string LabelText = "DPV V180R";
        public bool Mph, Hour12 = true;
        public StampDateOrder DateOrder = StampDateOrder.MDY;

        /// <summary>Speed in m/s, zero-padded to 3 digits with the unit attached: 025MPH.</summary>
        public static string SpeedText(float speed, bool mph)
        {
            int value = (int)Math.Round(Math.Min(999f, Math.Max(0f, speed * (mph ? MphPerMs : KmhPerMs))));
            return value.ToString("000", CultureInfo.InvariantCulture) + (mph ? "MPH" : "KM/H");
        }

        /// <summary>Compass bearing, deg clockwise from north, from the game's heading, counterclockwise.</summary>
        public static float Bearing(float heading)
        {
            float b = (360f - heading) % 360f;
            return b < 0f ? b + 360f : b;
        }

        /// <summary>Point and bearing from the game's heading: NE 045°.</summary>
        public static string CompassText(float heading)
        {
            float bearing = Bearing(heading);
            int degrees = (int)Math.Round(bearing) % 360;
            string point = Points[(int)Math.Round(bearing / 45f) % 8];
            return point + " " + degrees.ToString("000", CultureInfo.InvariantCulture) + "\u00b0";
        }

        /// <summary>World position, m, as latitude and longitude, deg: Los Santos laid over Los Angeles, north up.</summary>
        public static void LatLon(float x, float y, out double lat, out double lon)
        {
            lat = OriginLat + y / MetersPerDegree;
            lon = OriginLon + x / (MetersPerDegree * Math.Cos(OriginLat * Math.PI / 180.0));
        }

        /// <summary>Latitude and longitude with their hemispheres: N34.05220 W118.24370.</summary>
        public static string CoordinatesText(float x, float y)
        {
            LatLon(x, y, out double lat, out double lon);
            return (lat < 0 ? "S" : "N") + Math.Abs(lat).ToString("0.00000", CultureInfo.InvariantCulture) + " "
                + (lon < 0 ? "W" : "E") + Math.Abs(lon).ToString("0.00000", CultureInfo.InvariantCulture);
        }

        public string DateTimeText(DateTime t)
        {
            string date = DateOrder == StampDateOrder.DMY ? t.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
                : DateOrder == StampDateOrder.YMD ? t.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture)
                : t.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);
            string time = Hour12 ? t.ToString("hh:mm:ss tt", CultureInfo.InvariantCulture) : t.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            return date + " " + time;
        }

        /// <summary>Left, middle, and right text; fields sharing a place in the order speed, compass, coordinates, label, date and time.</summary>
        public string[] Lines(float speed, float heading, float x, float y, DateTime time)
        {
            var parts = new[] { new StringBuilder(), new StringBuilder(), new StringBuilder() };
            Add(parts, Speed, () => SpeedText(speed, Mph));
            Add(parts, Compass, () => CompassText(heading));
            Add(parts, Coordinates, () => CoordinatesText(x, y));
            Add(parts, Label, () => LabelText);
            Add(parts, DateTime, () => DateTimeText(time));
            return new[] { parts[0].ToString(), parts[1].ToString(), parts[2].ToString() };
        }

        static void Add(StringBuilder[] parts, StampPlace place, Func<string> text)
        {
            if (place == StampPlace.Off)
            {
                return;
            }
            StringBuilder part = parts[(int)place - 1];
            if (part.Length > 0)
            {
                part.Append("  ");
            }
            part.Append(text());
        }
    }

    /// <summary>Where the stamp sits on the screen, for the shader.</summary>
    static class StampLayout
    {
        /// <summary>Room around the text, above its capitals and below its baseline, in cap heights.</summary>
        const float Above = 0.3f, Below = 0.4f;
        /// <summary>Widest text area, share of the screen; DashCam.fx takes the full width as a strip.</summary>
        public const float WidestText = 0.999f;

        /// <summary>
        /// Area around the text, in shares of the screen, from each line's left edge, the characters' advance, the
        /// baseline, and the cap height; empty with no text.
        /// </summary>
        public static RectangleF TextArea(string[] lines, float[] lefts, float advance, float baseline, float cap)
        {
            float left = 1f, right = 0f;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length > 0)
                {
                    left = Math.Min(left, lefts[i]);
                    right = Math.Max(right, lefts[i] + lines[i].Length * advance);
                }
            }
            left = Math.Max(0f, left);
            right = Math.Min(1f, right);
            return right > left
                ? new RectangleF(left, baseline - (1f + Above) * cap, Math.Min(right - left, WidestText), (1f + Above + Below) * cap)
                : RectangleF.Empty;
        }
    }

    /// <summary>
    /// Values as a dashcam's GPS shows them: taken at Rate, each a Lag behind the car, with the speed averaged over the
    /// period before it. Time is game time, so slow motion slows the stamp too.
    /// </summary>
    sealed class StampClock
    {
        /// <summary>Samples per second, and the delay behind the car, s.</summary>
        public float Rate = 1f, Lag = 1f;

        readonly Queue<KeyValuePair<float, float>> speeds = new Queue<KeyValuePair<float, float>>();
        float time, nextTick;
        bool started;

        /// <summary>Speed shown, m/s.</summary>
        public float Speed { get; private set; }
        /// <summary>Time since Restart, s.</summary>
        public float Elapsed => time;
        /// <summary>The stamp's values change this frame.</summary>
        public bool Ticked { get; private set; }

        public void Restart()
        {
            speeds.Clear();
            time = 0f;
            nextTick = 0f;
            started = false;
        }

        /// <summary>Call each frame with the car's speed, m/s, and the frame's game time, s.</summary>
        public void Update(float speed, float dt)
        {
            if (started)
            {
                time += Math.Max(0f, dt);
            }
            started = true;
            speeds.Enqueue(new KeyValuePair<float, float>(time, speed));
            float period = 1f / Math.Max(0.1f, Rate);
            while (speeds.Count > 1 && speeds.Peek().Key < time - Lag - period - 0.5f)
            {
                speeds.Dequeue();
            }
            Ticked = time >= nextTick;
            if (!Ticked)
            {
                return;
            }
            nextTick = Math.Max(nextTick + period, time);
            float sum = 0f;
            int count = 0;
            float oldest = speed;
            bool first = true;
            foreach (KeyValuePair<float, float> s in speeds)
            {
                if (first)
                {
                    oldest = s.Value;
                    first = false;
                }
                if (s.Key > time - Lag - period && s.Key <= time - Lag)
                {
                    sum += s.Value;
                    count++;
                }
            }
            // Before Lag has passed, the oldest sample stands in.
            Speed = count > 0 ? sum / count : oldest;
        }
    }

    /// <summary>The stamp's date and time: from a start, running at game time's pace from when the stamp turns on.</summary>
    static class StampTime
    {
        /// <summary>Start's date, with the game clock's time of day, plus the time since then, s.</summary>
        public static DateTime At(DateTime date, int hour, int minute, int second, float elapsed)
            => date.Date.AddHours(hour).AddMinutes(minute).AddSeconds(second + Math.Floor(Math.Max(0f, elapsed)));
    }

    /// <summary>
    /// The car's drive for the export, for overlays made in editing: gear, 0 for reverse; revs, the game's share of the
    /// rev limit, 0.2 at idle; throttle and brake, 0 to 1; and g-forces, along the car, positive speeding up, and across
    /// it, positive turning right.
    /// </summary>
    readonly struct StampDrive
    {
        public readonly int Gear;
        public readonly float Revs, Throttle, Brake, GLong, GLat;

        public StampDrive(int gear, float revs, float throttle, float brake, float gLong, float gLat)
        {
            Gear = gear;
            Revs = revs;
            Throttle = throttle;
            Brake = brake;
            GLong = gLong;
            GLat = gLat;
        }
    }

    /// <summary>
    /// G-forces along and across the car, from its velocity's change, smoothed as a g-meter's; gravity left out. A change
    /// past Jump, as a teleport or a replay's skip, starts it again.
    /// </summary>
    sealed class GMeter
    {
        /// <summary>Smoothing's time constant, s; and the largest believable change, g.</summary>
        public const float SmoothTime = 0.15f, Jump = 6f;
        const float G = 9.81f;

        public float Long { get; private set; }
        public float Lat { get; private set; }

        bool hasLast;
        float lastX, lastY, lastZ;

        public void Reset()
        {
            hasLast = false;
            Long = 0f;
            Lat = 0f;
        }

        /// <summary>One frame: the car's velocity, m/s, its forward and right directions, unit length, and the frame's length, s.</summary>
        public void Update(float vx, float vy, float vz, float fx, float fy, float fz, float rx, float ry, float rz, float dt)
        {
            if (dt <= 0f)
            {
                return;
            }
            if (!hasLast)
            {
                hasLast = true;
                lastX = vx;
                lastY = vy;
                lastZ = vz;
                return;
            }
            float ax = (vx - lastX) / dt, ay = (vy - lastY) / dt, az = (vz - lastZ) / dt;
            lastX = vx;
            lastY = vy;
            lastZ = vz;
            float along = (ax * fx + ay * fy + az * fz) / G, across = (ax * rx + ay * ry + az * rz) / G;
            if (Math.Abs(along) > Jump || Math.Abs(across) > Jump || float.IsNaN(along) || float.IsNaN(across))
            {
                Long = 0f;
                Lat = 0f;
                return;
            }
            float k = 1f - (float)Math.Exp(-dt / SmoothTime);
            Long += (along - Long) * k;
            Lat += (across - Lat) * k;
        }
    }

    /// <summary>Lines of the stamp's exported CSV and SRT files.</summary>
    static class StampExport
    {
        public const string CsvHeader = "wall_clock,t_s,stamp_date,stamp_time,speed_kmh,speed_mph,heading_deg,compass,lat,lon,stamp_speed_kmh,"
            + "gear,revs,throttle,brake,g_long,g_lat";

        /// <summary>One frame: values unlagged, with the stamp's lagged speed beside them, and the car's drive.</summary>
        public static string CsvRow(DateTime wallClock, double t, DateTime stamp, float speed, float heading, float x, float y, float stampSpeed,
            StampDrive drive)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            StampFormat.LatLon(x, y, out double lat, out double lon);
            float bearing = StampFormat.Bearing(heading);
            string compass = StampFormat.CompassText(heading);
            return string.Join(",",
                wallClock.ToString("yyyy-MM-ddTHH:mm:ss.fff", c),
                t.ToString("0.000", c),
                stamp.ToString("yyyy-MM-dd", c),
                stamp.ToString("HH:mm:ss", c),
                (speed * 3.6f).ToString("0.00", c),
                (speed * 2.236936f).ToString("0.00", c),
                bearing.ToString("0.0", c),
                compass.Substring(0, compass.IndexOf(' ')),
                lat.ToString("0.000000", c),
                lon.ToString("0.000000", c),
                (stampSpeed * 3.6f).ToString("0.00", c),
                drive.Gear.ToString(c),
                drive.Revs.ToString("0.000", c),
                drive.Throttle.ToString("0.00", c),
                drive.Brake.ToString("0.00", c),
                drive.GLong.ToString("0.00", c),
                drive.GLat.ToString("0.00", c));
        }

        /// <summary>A subtitle cue, with CRLF line ends: its number from 1, start and end times, s, and text.</summary>
        public static string SrtCue(int number, double start, double end, string text)
            => number.ToString(CultureInfo.InvariantCulture) + "\r\n" + SrtTime(start) + " --> " + SrtTime(end) + "\r\n" + text + "\r\n\r\n";

        public static string SrtTime(double seconds)
        {
            long ms = (long)Math.Round(Math.Max(0.0, seconds) * 1000.0);
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00},{3:000}", ms / 3600000, ms / 60000 % 60, ms / 1000 % 60, ms % 1000);
        }

        /// <summary>The stamp's three parts on one line, the empty ones left out.</summary>
        public static string Text(string[] lines)
        {
            var parts = new List<string>();
            foreach (string line in lines)
            {
                if (line.Length > 0)
                {
                    parts.Add(line);
                }
            }
            return string.Join("   ", parts);
        }
    }
}
