using System;
using System.Reflection;
using System.Text;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>
    /// Calls that ScriptHookVDotNet 3.7 nightly (Legacy) and ScriptHookVDotNet Enhanced name differently or have in only
    /// one of them, made through natives so that one DLL runs on both.
    /// </summary>
    static class GameApi
    {
        const int PlayerControl = 0;
        /// <summary>Longest text component the game takes, in UTF-8 bytes.</summary>
        const int MaxTextBytes = 99;

        static readonly Func<VehicleWheel, MaterialHash> SurfaceMaterial = FindSurfaceMaterial();

        /// <summary>True while the control is held, even when another script disables it.</summary>
        public static bool IsControlHeld(Control control)
        {
            return Function.Call<bool>(Hash.IS_DISABLED_CONTROL_PRESSED, PlayerControl, (int)control);
        }

        /// <summary>The control's value, even when another script disables it: 0 to 1, or -1 to 1 for an axis.</summary>
        public static float GetControlValue(Control control)
        {
            return Function.Call<float>(Hash.GET_DISABLED_CONTROL_NORMAL, PlayerControl, (int)control);
        }

        /// <summary>Shows a notification above the minimap.</summary>
        public static void Notify(string message)
        {
            // CELL_EMAIL_BCON is a game text made of several string components, for messages longer than one.
            Function.Call(Hash.BEGIN_TEXT_COMMAND_THEFEED_POST, "CELL_EMAIL_BCON");
            int start = 0, bytes = 0;
            for (int i = 0; i < message.Length;)
            {
                int chars = char.IsSurrogatePair(message, i) ? 2 : 1;
                int size = Encoding.UTF8.GetByteCount(message.Substring(i, chars));
                if (bytes + size > MaxTextBytes)
                {
                    AddText(message.Substring(start, i - start));
                    start = i;
                    bytes = 0;
                }
                bytes += size;
                i += chars;
            }
            AddText(message.Substring(start));
            Function.Call<int>(Hash.END_TEXT_COMMAND_THEFEED_POST_TICKER, false, true);
        }

        static void AddText(string text)
        {
            Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, text);
        }

        /// <summary>Creates a vehicle; null when the model doesn't load or the game has no room for it.</summary>
        public static Vehicle CreateVehicle(Model model, Vector3 position, float heading)
        {
            if (World.VehicleCount >= World.VehicleCapacity || !model.IsVehicle || !model.Request(1000))
            {
                return null;
            }
            int handle = Function.Call<int>(Hash.CREATE_VEHICLE, model.Hash, position.X, position.Y, position.Z, heading, false, false);
            return Entity.FromHandle(handle) as Vehicle;
        }

        /// <summary>Name of the material under the wheel; empty when the script hook can't read it, as on Enhanced.</summary>
        public static string GetSurfaceName(VehicleWheel wheel)
        {
            return SurfaceMaterial == null ? "" : SurfaceMaterial(wheel).ToString();
        }

        static Func<VehicleWheel, MaterialHash> FindSurfaceMaterial()
        {
            MethodInfo getter = typeof(VehicleWheel).GetProperty("SurfaceMaterial")?.GetGetMethod();
            return getter == null || getter.ReturnType != typeof(MaterialHash)
                ? null
                : (Func<VehicleWheel, MaterialHash>)Delegate.CreateDelegate(typeof(Func<VehicleWheel, MaterialHash>), getter);
        }
    }
}
