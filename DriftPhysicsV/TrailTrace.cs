using System;
using System.Globalization;
using System.IO;
using System.Text;
using GTA;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>
    /// Debug trace of light trails and what moves the cars under them: each trail's state every frame, and events, to a text
    /// file in the logs folder.
    /// </summary>
    static class TrailTrace
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static StreamWriter log;
        static string path;

        public static bool On => log != null;

        public static void Start(string dir)
        {
            Stop();
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, "trails-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", Inv) + ".txt");
            log = new StreamWriter(path, false, new UTF8Encoding(false), 1 << 16);
            log.WriteLine("game_ms,frame,kind,...");
            log.WriteLine("# T: trails each frame: name,vehicle,show,speed,gear,brake,handbrake,lights,frozen,in_air,target,strength,total,asset,moved_m,slots (index:handle:exists)");
            log.WriteLine("# E: event");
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

        public static void Event(string text)
        {
            Write("E", text);
        }

        public static void Write(string kind, string text)
        {
            if (log == null)
            {
                return;
            }
            log.Write(Game.GameTime.ToString(Inv));
            log.Write(',');
            log.Write(Function.Call<int>(Hash.GET_FRAME_COUNT).ToString(Inv));
            log.Write(',');
            log.Write(kind);
            log.Write(',');
            log.WriteLine(text);
        }

        public static string F(float v) => v.ToString("0.###", Inv);
    }
}
