using System;
using System.Globalization;
using System.IO;
using System.Text;
using GTA;

namespace DriftPhysics
{
    /// <summary>Debug trace of Car Camera's outside shots: the car, the pole's flex, collision, and ground, each frame, to a CSV file in the logs folder.</summary>
    static class CameraTrace
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static StreamWriter log;
        static string path;

        public static bool On => log != null;

        public static void Start(string dir)
        {
            Stop();
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, "camera-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", Inv) + ".csv");
            log = new StreamWriter(path, false, new UTF8Encoding(false), 1 << 16);
            log.WriteLine("game_ms,dt,shot,car_pitch,car_roll,car_vz,bend_up,bend_side,load_up,load_side,load_limited,bend_limited,"
                + "shot_distance,allowed,distance,least,shot_z,placed_z,final_z,ground_raise,cam_pitch,cam_roll");
        }

        /// <summary>Closes the trace; returns its path, or null when none was open.</summary>
        public static string Stop()
        {
            if (log == null)
            {
                return null;
            }
            log.Dispose();
            log = null;
            return path;
        }

        public static void Write(params object[] values)
        {
            if (log == null)
            {
                return;
            }
            var row = new StringBuilder(256);
            row.Append(Game.GameTime.ToString(Inv));
            foreach (object v in values)
            {
                row.Append(',');
                row.Append(v is float f ? f.ToString("0.####", Inv) : v is bool b ? (b ? "1" : "0") : Convert.ToString(v, Inv));
            }
            log.WriteLine(row.ToString());
        }
    }
}
