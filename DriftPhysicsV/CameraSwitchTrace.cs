using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>
    /// Debug trace of the switch between Car Camera and the game's camera: a CSV row in the logs folder each frame, with
    /// the cameras, the rendered view relative to the car, timecycle modifiers, screen effects, and the dash cam's looks.
    /// </summary>
    static class CameraSwitchTrace
    {
        const Hash GetFrameCount = (Hash)0xFC8202EFC642E6F2;
        const Hash IsCamInterpolating = (Hash)0x036F97C908C2B52C;
        const Hash IsGameplayCamRendering = (Hash)0x39B5D1B10383F0C8;
        const Hash GetFollowVehicleCamViewMode = (Hash)0xA4FF579AC0E3AAAE;
        const Hash GetCamActiveViewModeContext = (Hash)0x19CAFA3C87F7C2FF;
        const Hash GetCamViewModeForContext = (Hash)0xEE778F8C7E1142E2;
        const Hash IsFirstPersonVehicleInteriorCamRendering = (Hash)0x4F32C0D5A90A9B40;
        const Hash GetFinalRenderedCamCoord = (Hash)0xA200EB1EE790F448;
        const Hash GetFinalRenderedCamFov = (Hash)0x80EC114669DAEFF4;
        const Hash GetFinalRenderedCamNearClip = (Hash)0xD0082607100D7193;
        const Hash GetTimecycleModifierIndex = (Hash)0xFDF3D97C674AFB66;
        const Hash GetExtraTimecycleModifierIndex = (Hash)0xBB0527EC6341496D;
        const Hash GetTimecycleTransitionModifierIndex = (Hash)0x459FD2C8D0AB78BC;
        const Hash AnimPostFxIsRunning = (Hash)0x36AD3E690DA5ACEB;
        const Hash IsScreenFadingIn = (Hash)0x5C544BC6C57AC575;
        const Hash IsScreenFadingOut = (Hash)0x797AC7CB535BA28F;

        /// <summary>Screen effects of camera and character switches, and nitro's.</summary>
        static readonly string[] Effects =
        {
            "CamPushInNeutral", "CamPushInMichael", "CamPushInFranklin", "CamPushInTrevor",
            "SwitchSceneNeutral", "SwitchSceneMichael", "SwitchSceneFranklin", "SwitchSceneTrevor",
            "SwitchShortNeutralIn", "SwitchShortMichaelIn", "SwitchShortFranklinIn", "SwitchShortTrevorIn",
            "SwitchShortMichaelMid", "SwitchShortFranklinMid", "SwitchShortTrevorMid",
            "SwitchOpenNeutralFIB5", "SwitchOpenMichaelIn", "SwitchOpenFranklinIn", "SwitchOpenTrevorIn",
            "SwitchHUDIn", "SwitchHUDOut", "SwitchHUDMichaelOut", "SwitchHUDFranklinOut", "SwitchHUDTrevorOut",
            "MinigameTransitionIn", "MinigameTransitionOut",
            "MinigameEndNeutral", "MinigameEndMichael", "MinigameEndFranklin", "MinigameEndTrevor",
            "FocusIn", "FocusOut", "SuccessNeutral", "RaceTurbo", "MP_SmugglerCheckpoint",
        };

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static StreamWriter log;
        static string path;
        static string[] effects = Effects;
        static bool wasActive;

        public static bool On => log != null;

        /// <summary>Starts a trace; extra are more screen effects to watch, such as nitro's.</summary>
        public static void Start(string dir, IEnumerable<string> extra)
        {
            Stop();
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, "camera-switch-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", Inv) + ".csv");
            log = new StreamWriter(path, false, new UTF8Encoding(false), 1 << 16);
            log.WriteLine("game_ms,frame,dt_ms,event,cam,fading_cam,rendering_cam,fading_interpolating,gameplay_rendering,"
                + "follow_view_mode,context,context_view_mode,fp_interior_rendering,cam_x,cam_y,cam_z,fov,near_clip,"
                + "tc_modifier,tc_extra,tc_transition,fading_screen,push_in_stopped,dash_cam,look_view,look_strength,fisheye,"
                + "reshade,effects_running");
            effects = Effects.Concat(extra.Where(e => e != null)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            wasActive = false;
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

        /// <summary>Writes this frame's row; call once a frame, after the dash cam's looks are updated.</summary>
        public static void Record(CarCamera camera, Vehicle car, bool dashCam, bool lookView, float lookStrength, float fisheye,
            bool reshade)
        {
            if (log == null)
            {
                return;
            }
            string ev = camera.Active == wasActive ? "" : camera.Active ? "start" : "stop";
            wasActive = camera.Active;
            int fading = camera.FadingCamHandle;
            Vector3 at = Function.Call<Vector3>(GetFinalRenderedCamCoord);
            Vector3 local = car != null && car.Exists() ? car.GetPositionOffset(at) : at;
            int context = Function.Call<int>(GetCamActiveViewModeContext);
            string fade = Function.Call<bool>(IsScreenFadingIn) ? "in" : Function.Call<bool>(IsScreenFadingOut) ? "out" : "";
            string running = string.Join("|", effects.Where(e => Function.Call<bool>(AnimPostFxIsRunning, e)));
            log.WriteLine(string.Join(",",
                Game.GameTime.ToString(Inv),
                Function.Call<int>(GetFrameCount).ToString(Inv),
                (Game.LastFrameTime * 1000f).ToString("0.#", Inv),
                ev,
                camera.CamHandle.ToString(Inv),
                fading.ToString(Inv),
                Function.Call<int>(Hash.GET_RENDERING_CAM).ToString(Inv),
                B(fading != 0 && Function.Call<bool>(IsCamInterpolating, fading)),
                B(Function.Call<bool>(IsGameplayCamRendering)),
                Function.Call<int>(GetFollowVehicleCamViewMode).ToString(Inv),
                context.ToString(Inv),
                Function.Call<int>(GetCamViewModeForContext, context).ToString(Inv),
                B(Function.Call<bool>(IsFirstPersonVehicleInteriorCamRendering)),
                local.X.ToString("0.###", Inv), local.Y.ToString("0.###", Inv), local.Z.ToString("0.###", Inv),
                Function.Call<float>(GetFinalRenderedCamFov).ToString("0.##", Inv),
                Function.Call<float>(GetFinalRenderedCamNearClip).ToString("0.###", Inv),
                Function.Call<int>(GetTimecycleModifierIndex).ToString(Inv),
                Function.Call<int>(GetExtraTimecycleModifierIndex).ToString(Inv),
                Function.Call<int>(GetTimecycleTransitionModifierIndex).ToString(Inv),
                fade,
                B(camera.PushInStopped),
                B(dashCam),
                B(lookView),
                lookStrength.ToString("0.###", Inv),
                fisheye.ToString("0.#", Inv),
                B(reshade),
                running));
        }

        static string B(bool v) => v ? "1" : "0";
    }
}
