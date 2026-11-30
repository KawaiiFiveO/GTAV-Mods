// Realistic Nitro by Eddlm, ported to ScriptHookVDotNet v3 (game build 3725, Legacy).
// Ported from the original release source (SHVDN v2.9.6).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using GTA;
using GTA.Input;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using Screen = GTA.UI.Screen;

public class RealisticNitro : Script
{
    // Decorators shared with iktSpeedo. When present, iktSpeedo draws its own NOS gauge.
    const string DecorSpeedoNos = "ikt_speedo_nos";
    const string DecorSpeedoNosLevel = "ikt_speedo_nos_level";
    const int DecorTypeFloat = 1;
    const int DecorTypeInt = 3;

    const float MaxNitro = 1f;
    const float Variation = 0.015f;
    const int UpdateIntervalMs = 40;

    static readonly string[] Exhausts =
    {
        "exhaust", "exhaust_2", "exhaust_3", "exhaust_4", "exhaust_5", "exhaust_6", "exhaust_7"
    };

    static readonly ParticleEffectAsset CoreFx = new ParticleEffectAsset("core");

    readonly Color BoostUp = Color.FromArgb(200, 85, 255, 0);
    readonly Color BoostDown = Color.FromArgb(200, 255, 0, 0);
    readonly Color Boost = Color.FromArgb(200, 0, 21, 255);

    // Settings
    Keys NitroKey = Keys.ShiftKey;
    ControlAction PadNitroKey = ControlAction.ScriptSelect;
    ControlAction SecondPadNitroKey = ControlAction.ScriptSelect;
    bool NitroSystemEnabled = true;
    bool NitroSound;
    bool NitroScreenEffect;
    bool AutoRecharge = true;
    bool TrickRecharge;
    bool OnlyLandVehicles = true;
    float NitroUpMultiplier = 1f;
    float NitroDownMultiplier = 1f;
    float NitroBarYPos = 0.95f;
    float EngineMultiplier = 5f;

    // Tuning set in-game via cheat strings
    int TankSize = 1;
    int BoostForce = 100;
    bool DisplayInfo;

    // State
    float NitroScore = MaxNitro;
    float Damage;
    bool SoundPlaying;
    bool CurrentlyNitroing;
    bool EmptyNitroCooldown = true;
    int EmptyNitroCooldownRef;
    int NitroWasteRefTime;
    int NitroFillRefTime;

    public RealisticNitro()
    {
        Tick += OnTick;
        KeyUp += OnKeyUp;
        LoadSettings();
    }

    void LoadSettings()
    {
        ScriptSettings config = ScriptSettings.Load(Path.Combine(BaseDirectory, "RealisticNitro.ini"));
        NitroSystemEnabled = config.GetValue("SETTINGS", "EnabledByDefault", true);
        NitroSound = config.GetValue("SETTINGS", "NitroSound", false);
        NitroScreenEffect = config.GetValue("SETTINGS", "NitroScreenEffect", true);
        AutoRecharge = config.GetValue("SETTINGS", "AutoRecharge", false);
        TrickRecharge = config.GetValue("SETTINGS", "TrickRecharge", false);
        OnlyLandVehicles = !config.GetValue("SETTINGS", "AllowBoatsAndPlanes", true);
        NitroBarYPos = config.GetValue("SETTINGS", "NitroBarPos", 0.95f);
        EngineMultiplier = config.GetValue("SETTINGS", "EngineMultiplier", 5f);
        NitroUpMultiplier = config.GetValue("MULTIPLIERS", "NitroGainMultiplier", 1f);
        NitroDownMultiplier = config.GetValue("MULTIPLIERS", "NitroWasteMultiplier", 1f);
        NitroKey = config.GetValue("KEYS", "NitroKey", Keys.ShiftKey);
        PadNitroKey = config.GetValue("KEYS", "PadNitroKey", ControlAction.ScriptRDown);
        SecondPadNitroKey = config.GetValue("KEYS", "SecondPadNitroKey", ControlAction.ScriptPadRight);
    }

    static bool CanWeUse(Entity entity) => entity != null && entity.Exists();

    void OnTick(object sender, EventArgs e)
    {
        CurrentlyNitroing = false;
        if (!NitroSystemEnabled)
        {
            return;
        }

        Vehicle vehicle = Game.Player.Character.CurrentVehicle;
        if (!CanWeUse(vehicle) || (OnlyLandVehicles && (vehicle.Model.IsBoat || vehicle.Model.IsPlane)))
        {
            return;
        }

        float previousScore = NitroScore;
        HandleNitroing(vehicle);

        if (NitroFillRefTime < Game.GameTime)
        {
            NitroFillRefTime = Game.GameTime + UpdateIntervalMs;
            HandleNitroScore(vehicle);
        }

        PostLevel(vehicle, NitroScore);

        // iktSpeedo shows its own gauge on vehicles carrying its decorator, and DriftPhysicsV's gauge shows the level.
        if (!Function.Call<bool>(Hash.DECOR_EXIST_ON, vehicle, DecorSpeedoNos) && !IsGaugeShown())
        {
            Color color = NitroScore > previousScore ? BoostUp : NitroScore < previousScore ? BoostDown : Boost;
            DrawRect(0.5f, NitroBarYPos, MaxNitro * 0.501f, 0.012f, Color.FromArgb(200, 0, 0, 0));
            DrawRect(0.5f, NitroBarYPos, NitroScore * 0.5f, 0.01f, color);
        }
    }

    void HandleNitroing(Vehicle vehicle)
    {
        HandleCheats(vehicle);

        bool nitroPressed = Game.IsKeyPressed(NitroKey)
            || (Game.LastInputMethod == InputMethod.GamePad
                && Controls.IsDisabledControlPressed(ControlType.PlayerControl, PadNitroKey)
                && Controls.IsDisabledControlPressed(ControlType.PlayerControl, SecondPadNitroKey));

        if (EmptyNitroCooldown && Game.GameTime > EmptyNitroCooldownRef)
        {
            EmptyNitroCooldown = false;
        }
        if (EmptyNitroCooldown || !Game.Player.Character.IsSittingInVehicle() || NitroScore <= 0f)
        {
            return;
        }

        if (nitroPressed)
        {
            if (NitroWasteRefTime < Game.GameTime)
            {
                NitroScore -= Variation * NitroDownMultiplier / TankSize * BoostForce / 100f;
                NitroWasteRefTime = Game.GameTime + UpdateIntervalMs;
            }
            CurrentlyNitroing = true;

            if (NitroScore <= 0f)
            {
                EmptyNitroCooldown = true;
                EmptyNitroCooldownRef = Game.GameTime + 2000;
                NitroScore = 0f;
            }
            else
            {
                ApplyBoost(vehicle);
            }

            SpawnExhaustFlames(vehicle);
        }

        if ((!nitroPressed && SoundPlaying) || EmptyNitroCooldown)
        {
            // Toggling off/on/off cuts the boost sound cleanly.
            Function.Call(Hash.SET_VEHICLE_BOOST_ACTIVE, vehicle, false);
            Function.Call(Hash.SET_VEHICLE_BOOST_ACTIVE, vehicle, true);
            Function.Call(Hash.SET_VEHICLE_BOOST_ACTIVE, vehicle, false);
            SoundPlaying = false;
        }
    }

    void ApplyBoost(Vehicle vehicle)
    {
        if (NitroSound)
        {
            Function.Call(Hash.SET_VEHICLE_BOOST_ACTIVE, vehicle, true);
            SoundPlaying = true;
        }
        if (NitroScreenEffect)
        {
            Screen.StartEffect(ScreenEffect.RaceTurbo);
        }

        // SET_VEHICLE_CHEAT_POWER_INCREASE; must be applied every frame. The game uses one value per car per frame,
        // so while DriftPhysics runs, it combines this multiplier with its own and makes the only call.
        float multiplier = EngineMultiplier * BoostForce / 100f;
        PostTorqueMultiplier(vehicle, multiplier);
        if (!IsDriftPhysicsPresent())
        {
            vehicle.EngineTorqueMultiplier = multiplier;
        }

        // Stock engine or EMS level 1: nitro wears the engine, scaled by boost force.
        if (vehicle.Mods[VehicleModType.Engine].Index < 1)
        {
            Damage = 0.1f * BoostForce / 100f;
            vehicle.EngineHealth -= Damage;
        }
    }

    void SpawnExhaustFlames(Vehicle vehicle)
    {
        if (!CoreFx.IsLoaded)
        {
            CoreFx.Request();
            return;
        }

        float pitch = Function.Call<float>(Hash.GET_ENTITY_PITCH, vehicle);
        float scale = Math.Max(0.3f, Math.Min(2f, 0.5f * BoostForce / 100f));

        foreach (string exhaust in Exhausts)
        {
            EntityBone bone = vehicle.Bones[exhaust];
            if (!bone.IsValid)
            {
                continue;
            }
            Vector3 offset = vehicle.GetPositionOffset(bone.Position);
            World.CreateParticleEffectNonLooped(CoreFx, "veh_backfire", vehicle, offset, new Vector3(0f, pitch, 0f), scale);
        }
    }

    void HandleNitroScore(Vehicle vehicle)
    {
        // Tell iktSpeedo this vehicle has nitro, and feed it the current level.
        if (IsDecorRegistered(DecorSpeedoNos, DecorTypeInt))
        {
            if (!Function.Call<bool>(Hash.DECOR_EXIST_ON, vehicle, DecorSpeedoNos))
            {
                Function.Call(Hash.DECOR_SET_INT, vehicle, DecorSpeedoNos, 1);
            }
            if (IsDecorRegistered(DecorSpeedoNosLevel, DecorTypeFloat))
            {
                Function.Call(Hash.DECOR_SET_FLOAT, vehicle, DecorSpeedoNosLevel, NitroScore);
            }
        }

        if (!CurrentlyNitroing && NitroScore < MaxNitro)
        {
            // With both enabled, tricks fill the bar at double speed.
            if (AutoRecharge)
            {
                NitroScore += Variation * NitroUpMultiplier / TankSize;
            }
            if (TrickRecharge && IsDoingTrick(vehicle))
            {
                NitroScore += Variation * NitroUpMultiplier / TankSize;
            }
        }
        if (NitroScore > MaxNitro)
        {
            NitroScore = MaxNitro;
        }
    }

    // Trick gain from the original release, where the author had disabled it with an `if (1==2 && ...)` guard.
    static bool IsDoingTrick(Vehicle vehicle)
    {
        if (vehicle.IsStopped)
        {
            return false;
        }

        // Jump: airborne and moving fast.
        if (vehicle.IsInAir && vehicle.Velocity.Length() > 10f)
        {
            return true;
        }

        // Speed relative to the vehicle: X = sideways, Y = forward.
        Vector3 localSpeed = Function.Call<Vector3>(Hash.GET_ENTITY_SPEED_VECTOR, vehicle, true);

        // Oncoming traffic: on a road, driving against traffic right now, above ~72 km/h.
        // The original omitted the player argument, so the native read garbage. The >= 0 check also
        // excludes a negative "never happened" result, in case the native returns one.
        Vector3 pos = vehicle.Position;
        int sinceAgainstTraffic = Function.Call<int>(Hash.GET_TIME_SINCE_PLAYER_DROVE_AGAINST_TRAFFIC, Game.Player);
        if (localSpeed.Y > 20f
            && sinceAgainstTraffic >= 0 && sinceAgainstTraffic < UpdateIntervalMs
            && Function.Call<bool>(Hash.IS_POINT_ON_ROAD, pos.X, pos.Y, pos.Z, vehicle))
        {
            return true;
        }

        // Drift: all wheels down, sliding sideways while still moving forward.
        return vehicle.IsOnAllWheels && Math.Abs(localSpeed.X) > 8f && localSpeed.Y > 4f;
    }

    void HandleCheats(Vehicle vehicle)
    {
        if (DisplayInfo)
        {
            Screen.ShowHelpTextThisFrame(
                "Tank capacity: ~b~" + TankSize + "L~w~~n~" +
                "Boost: ~b~" + BoostForce + "%~w~~n~" +
                "E. Damage/Tick: ~o~" + Damage + "~w~~n~" +
                "Remaining: ~b~" + Math.Round(NitroScore * 100f) + "%", false);
        }
        Damage = 0f;

        if (Game.WasCheatStringJustEntered("nitro info"))
        {
            DisplayInfo = !DisplayInfo;
        }

        if (Game.WasCheatStringJustEntered("nitro boost"))
        {
            Notification.PostTicker("~b~[Realistic Nitro]~w~~n~Enter the boost force (%)", false);
            if (int.TryParse(Game.GetUserInput(WindowTitle.EnterMessage20, BoostForce.ToString(), 5), out int boost) && boost >= 0)
            {
                BoostForce = boost;
            }
        }

        if (Game.WasCheatStringJustEntered("nitro tank"))
        {
            Notification.PostTicker("~b~[Realistic Nitro]~w~~n~Enter the tank size (1-1000)", false);
            if (int.TryParse(Game.GetUserInput(WindowTitle.EnterMessage20, TankSize.ToString(), 4), out int tank) && tank >= 1 && tank <= 1000)
            {
                TankSize = tank;
                NitroScore = 0f;
                Notification.PostTicker(vehicle.LocalizedName + "'s tank size is now " + TankSize + " liters.", false);
            }
        }

        if (Game.WasCheatStringJustEntered("nitro fill"))
        {
            int cost = 25 * TankSize;
            Player player = Game.Player;
            if (player.Money == 0 || player.Money > cost)
            {
                player.Money -= cost;
                NitroScore = MaxNitro;
                Notification.PostTicker("~b~Nitro tank (" + TankSize + "L) for " + vehicle.LocalizedName + " refilled for ~g~$" + cost + "~w~.", false);
            }
            else
            {
                Notification.PostTicker("You don't have ~g~$" + cost + "~w~ to refill your nitro tank.", false);
            }
        }
    }

    void OnKeyUp(object sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Return && Game.IsKeyPressed(Keys.ShiftKey))
        {
            LoadSettings();
            Notification.PostTicker("~y~Realistic Nitro~w~ settings reloaded.", false);
        }

        if ((e.KeyCode == Keys.ShiftKey && Game.IsKeyPressed(Keys.N)) || (e.KeyCode == Keys.N && Game.IsKeyPressed(Keys.ShiftKey)))
        {
            NitroSystemEnabled = !NitroSystemEnabled;
            Notification.PostTicker(NitroSystemEnabled ? "Realistic Nitro ~g~enabled" : "Realistic Nitro ~r~disabled", false);
        }
    }

    // Nitro link with DriftPhysics, through the script AppDomain. Keys and types must match DriftPhysicsV/NitroLink.cs.
    const string DriftPhysicsFrame = "DriftPhysics.Frame";
    const string LinkFrame = "RealisticNitro.Frame";
    const string LinkVehicle = "RealisticNitro.Vehicle";
    const string LinkMultiplier = "RealisticNitro.TorqueMultiplier";
    const string DriftPhysicsGaugeFrame = "DriftPhysics.GaugeFrame";
    const string LevelFrame = "RealisticNitro.LevelFrame";
    const string LevelVehicle = "RealisticNitro.LevelVehicle";
    const string Level = "RealisticNitro.Level";

    static void PostTorqueMultiplier(Vehicle vehicle, float multiplier)
    {
        AppDomain domain = AppDomain.CurrentDomain;
        domain.SetData(LinkFrame, Game.FrameCount);
        domain.SetData(LinkVehicle, vehicle.Handle);
        domain.SetData(LinkMultiplier, multiplier);
    }

    static void PostLevel(Vehicle vehicle, float level)
    {
        AppDomain domain = AppDomain.CurrentDomain;
        domain.SetData(LevelFrame, Game.FrameCount);
        domain.SetData(LevelVehicle, vehicle.Handle);
        domain.SetData(Level, level);
    }

    // Scripts tick in an unknown order, so a post from the previous frame still counts.
    static bool IsDriftPhysicsPresent()
    {
        return AppDomain.CurrentDomain.GetData(DriftPhysicsFrame) is int frame && Game.FrameCount - frame <= 1;
    }

    static bool IsGaugeShown()
    {
        return AppDomain.CurrentDomain.GetData(DriftPhysicsGaugeFrame) is int frame && Game.FrameCount - frame <= 1;
    }

    static void DrawRect(float x, float y, float width, float height, Color color)
    {
        Function.Call(Hash.DRAW_RECT, x, y, width, height, color.R, color.G, color.B, color.A, false);
    }

    static bool IsDecorRegistered(string decor, int type)
    {
        return Function.Call<bool>(Hash.DECOR_IS_REGISTERED_AS_TYPE, decor, type);
    }
}
