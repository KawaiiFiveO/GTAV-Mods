using System;
using System.Globalization;
using System.IO;
using System.Text;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>
    /// Debug trace of what turns Car Camera off: a CSV row in the logs folder when a term of its allowed check, the
    /// cutscene state, or the rendering camera changes, and on each start and stop.
    /// </summary>
    static class CameraStopTrace
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static StreamWriter log;
        static string path, last;

        public static bool On => log != null;

        public static void Start(string dir)
        {
            Stop();
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, "camera-stop-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", Inv) + ".csv");
            log = new StreamWriter(path, false, new UTF8Encoding(false), 1 << 16) { AutoFlush = true };
            log.WriteLine("game_ms,event,active,car,car_dead,in_car,player_dead,cutscene_active,cutscene_playing,cutscene_loaded,"
                + "switching,rendering_cam,rendering_exists,cam,fading_cam,cinematic_rendering,interior,model,x,y,z");
            last = null;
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

        /// <summary>Writes a row for an event, or with none, only when the state differs from the last row's.</summary>
        public static void Check(string ev, int cam, int fadingCam, Vehicle car)
        {
            if (log == null)
            {
                return;
            }
            Ped player = Game.Player.Character;
            bool exists = car != null && car.Exists();
            int rendering = Function.Call<int>(Hash.GET_RENDERING_CAM);
            string state = string.Join(",",
                B(cam != 0),
                B(exists),
                B(exists && car.IsDead),
                B(exists && player.IsInVehicle(car)),
                B(player.IsDead),
                B(Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE)),
                B(Function.Call<bool>(Hash.IS_CUTSCENE_PLAYING)),
                B(Function.Call<bool>(Hash.HAS_CUTSCENE_LOADED)),
                B(Function.Call<bool>(Hash.IS_PLAYER_SWITCH_IN_PROGRESS)),
                rendering.ToString(Inv),
                B(rendering != -1 && Function.Call<bool>(Hash.DOES_CAM_EXIST, rendering)),
                cam.ToString(Inv),
                fadingCam.ToString(Inv),
                B(Function.Call<bool>(Hash.IS_CINEMATIC_CAM_RENDERING)),
                Function.Call<int>(Hash.GET_INTERIOR_FROM_ENTITY, player).ToString(Inv));
            if (ev == null && state == last)
            {
                return;
            }
            last = state;
            Vector3 at = player.Position;
            log.WriteLine(string.Join(",", Game.GameTime.ToString(Inv), ev ?? "change", state, ((PedHash)player.Model.Hash).ToString(),
                at.X.ToString("0.#", Inv), at.Y.ToString("0.#", Inv), at.Z.ToString("0.#", Inv)));
        }

        static string B(bool v) => v ? "1" : "0";
    }
}
