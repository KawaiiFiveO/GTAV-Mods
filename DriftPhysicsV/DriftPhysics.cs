// DriftPhysics: NFSU2-style driving physics for GTA V Legacy and Enhanced, ScriptHookVDotNet v3.
// Design and order of work: driving-physics-plan.md at the workspace root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using GTA;
using GTA.Native;
using GTA.UI;
using Control = GTA.Control;

namespace DriftPhysics
{
    enum DriveMode { Grip, Drift, Adaptive, Vanilla }

    public class DriftPhysicsScript : Script
    {
        const string Title = "~b~DriftPhysicsV~w~";

        readonly string iniPath;
        readonly string dataDir;
        /// <summary>For what the player changes with the menu or keys; not the driving mode and physics switches, which are for a while.</summary>
        readonly SettingsSaver saver;
        readonly VehicleState state = new VehicleState();
        readonly Telemetry telemetry;
        readonly HandlingEditor editor = new HandlingEditor();
        readonly SlidePower slidePower = new SlidePower();
        readonly YawAssist yawAssist = new YawAssist();
        readonly SteeringAssist steeringAssist = new SteeringAssist();
        readonly DriftAssist driftAssist = new DriftAssist();
        readonly StabilityAssist stabilityAssist = new StabilityAssist();
        readonly DriftSet driftSet = new DriftSet();
        readonly AdaptiveMode adaptiveMode = new AdaptiveMode();
        DriveMode mode = DriveMode.Adaptive;
        int modeVehicle;
        float driftBlend;
        readonly HandlingLayer layer = new HandlingLayer();
        readonly AirControl airControl = new AirControl();
        readonly DriftDetector driftDetector = new DriftDetector();
        readonly NearMissDetector nearMissDetector = new NearMissDetector();
        readonly AirDetector airDetector = new AirDetector();
        readonly Nitro nitro = new Nitro();
        readonly ScriptAudio audio;
        readonly NitroFx nitroFx;
        readonly DriftFx driftFx = new DriftFx();
        readonly CarCamera carCamera = new CarCamera();
        readonly Replay replay = new Replay();
        int audioMessages;
        bool realisticNitroWarned;
        DriftMenu menu;
        /// <summary>Drift effects test, opened from the debug items.</summary>
        readonly DriftMenu testMenu;
        /// <summary>Gauge texture state the menu was built for; the gauge's items show only once it's installed.</summary>
        GaugeTexturesState menuGauge;
        bool loaded, applyPending;
        Config config;

        public DriftPhysicsScript()
        {
            iniPath = Path.Combine(BaseDirectory, "DriftPhysicsV.ini");
            dataDir = Path.Combine(BaseDirectory, "DriftPhysics");
            saver = new SettingsSaver(iniPath);
            audio = new ScriptAudio(Path.Combine(dataDir, "sounds"));
            nitroFx = new NitroFx(audio);
            telemetry = new Telemetry(Path.Combine(dataDir, "logs"), audio) { NearMiss = nearMissDetector };
            carCamera.ShotChanged = shot => Save("CarCamera", "Shot", shot.ToString());
            replay.Notify = Notify;
            replay.Started += () =>
            {
                if (!replay.LayersOnly)
                {
                    nitro.SetLevel(replay.StartNitroLevel);
                }
                carCamera.StartForReplay(state.Vehicle);
            };
            replay.Stopped += carCamera.EndReplay;
            replay.Skipped += carCamera.Cut;
            replay.CameraCarChanged += carCamera.Cut;
            replay.NewLayerFx = (palette, full) => new LayerFx(config.Ini, driftFx.On, palette, config.MinSlipSpeed, full);
            replay.LayerColor = driftFx.PaletteColor;
            LoadSettings();
            menu = BuildMenu();
            testMenu = driftFx.BuildTestMenu();

            Tick += OnTick;
            KeyUp += OnKeyUp;
            Aborted += OnAborted;
        }

        void OnAborted(object sender, EventArgs e)
        {
            saver.Flush();
            // Runs on a script reload too: undo in-game handling edits, since the next instance can't.
            nitroFx.StopFiring(true);
            nitroFx.ClearSpeedo();
            driftFx.Dispose();
            replay.Dispose();
            carCamera.Dispose();
            audio.Dispose();
            telemetry.Dispose();
            steeringAssist.Restore();
            driftAssist.Restore();
            stabilityAssist.Restore();
            driftSet.Restore();
            editor.Apply(null, null, "reset");
            layer.RestoreAll();
        }

        void LoadSettings()
        {
            // The handling layer applies on the next tick, from the handlings as loaded.
            steeringAssist.Restore();
            driftAssist.Restore();
            stabilityAssist.Restore();
            driftSet.Restore();
            applyPending = true;
            // First, so the file has what the player changed, and is then the only source.
            saver.Flush();
            config = Config.Load(iniPath);
            saver.On = config.SaveChanges;
            telemetry.Overlay = config.OverlayAtStart;
            HandlingInfo.LoadNames(config, dataDir);
            slidePower.Load(config.Ini);
            yawAssist.Load(config.Ini);
            steeringAssist.Load(config.Ini);
            driftAssist.Load(config.Ini, !loaded);
            airControl.Load(config.Ini);
            stabilityAssist.Load(config.Ini);
            adaptiveMode.Load(config.Ini);
            driftSet.Load(config.Ini);
            driftDetector.Load(config.Ini);
            nearMissDetector.Load(config.Ini);
            airDetector.Load(config.Ini);
            nitro.Load(config.Ini);
            nitroFx.Load(config.Ini);
            driftFx.Load(config.Ini);
            carCamera.Load(config.Ini);
            replay.Load(config.Ini);
            replay.FilesDir = Path.Combine(dataDir, "replays");
            replay.PaletteCount = driftFx.PaletteNames.Length;
            replay.BasePalette = driftFx.PaletteIndex;
            carCamera.CloserKey = config.CameraCloserKey;
            carCamera.FartherKey = config.CameraFartherKey;
            loaded = true;
        }

        void OnTick(object sender, EventArgs e)
        {
            DriftFx.NewFrame();
            if (applyPending)
            {
                applyPending = false;
                ApplyHandling();
            }
            bool hasCar = state.Update(Game.Player.Character.CurrentVehicle, config.MinSlipSpeed);
            if (hasCar && state.Vehicle.Driver == Game.Player.Character && layer.EnsureApplied(state.Vehicle))
            {
                // An add-on handling got rules on first sight; fields read at spawn need a new car.
                Notify(VehicleRespawn.Respawn(state.Vehicle) != null ? "handling " + state.HandlingName + " changed; car respawned." : "~r~respawn failed");
                return;
            }
            state.Diagnosis = hasCar ? layer.Diagnose(state.Vehicle) : null;
            state.Policy = hasCar ? layer.PolicyOf(state.Handling.MemoryAddress) : HandlingPolicy.None;
            if (hasCar && state.Vehicle.Handle != modeVehicle)
            {
                // Each car starts in its own default mode.
                modeVehicle = state.Vehicle.Handle;
                mode = DefaultMode(state.HandlingName);
                adaptiveMode.Reset();
                driftBlend = mode == DriveMode.Drift ? 1f : 0f;
            }
            // Vanilla mode: the modules see no car, so they restore the handling and act on nothing; telemetry still
            // measures.
            // During a replay, the modules drive on the recorded inputs.
            replay.SetInputs(state, nitro);
            if (replay.Naming)
            {
                // Shift while typing a take's name.
                nitro.HeldOverride = false;
            }
            bool vanilla = mode == DriveMode.Vanilla;
            bool physics = hasCar && !vanilla;
            audio.Update();
            UpdateBlend(hasCar);
            state.DriftBlend = driftBlend;
            state.DriftMode = driftBlend >= 0.5f;
            driftAssist.Blend = driftBlend;
            airControl.Update(state, physics);
            slidePower.Kick = mode == DriveMode.Adaptive ? adaptiveMode.KickTorque : 0f;
            driftDetector.Update(state, hasCar, nitro.On || driftFx.On);
            nearMissDetector.Update((nitro.On && nitro.NearMissTrick) || driftFx.On);
            airDetector.Update(state, hasCar, (nitro.On && nitro.AirTrick) || driftFx.On);
            nitro.Update(state, hasCar, driftDetector, nearMissDetector, airDetector, config);
            slidePower.NitroInput = nitro.Multiplier;
            slidePower.NitroInDrift = nitro.InDrift;
            slidePower.UpdatePlayer(state, physics);
            if (!physics && nitro.Firing)
            {
                // Vanilla mode, and vehicles other than cars: nitro alone.
                nitro.Vehicle.EngineTorqueMultiplier = Math.Min(slidePower.MaxTorqueMultiplier, nitro.Multiplier);
            }
            if (!vanilla)
            {
                slidePower.UpdateNpcs(state.Vehicle);
            }
            yawAssist.Update(state, physics);
            steeringAssist.EdgeLatchAngle = physics ? stabilityAssist.EdgeLatchAngle(state.HandlingName) : 0f;
            steeringAssist.Update(state, physics);
            driftAssist.Update(state, physics);
            stabilityAssist.Update(state, physics, driftBlend, driftAssist.Player.Active ? driftAssist.Player.GripFactor : 0f,
                mode == DriveMode.Adaptive && adaptiveMode.Armed);
            driftSet.Update(state, physics, driftBlend);
            state.ApplySpin();
            replay.CameraFlies = carCamera.Active && carCamera.Shot == CarShot.ManualDrone;
            replay.TimeShown = carCamera.ShotNamesShown;
            replay.CameraShows = carCamera.Active;
            replay.Update(state, hasCar, nitro);
            carCamera.SetReplayInput(replay.Playing, replay.CameraForward, replay.CameraSteer, replay.CameraVertical, replay.CameraHorn);
            // Before the overlay, which it can hide.
            carCamera.Subject = replay.CameraSubject;
            carCamera.Update(state.Vehicle, MenuOpen);
            telemetry.Hidden = carCamera.HidesOverlay;
            nitroFx.Hidden = carCamera.HidesOverlay;
            telemetry.ModeName = ModeName();
            telemetry.AdaptiveTrigger = mode != DriveMode.Adaptive ? "" : adaptiveMode.Drifting ? adaptiveMode.Trigger : adaptiveMode.Kicking ? "kick" : adaptiveMode.Armed ? "armed" : "";
            telemetry.Update(state, slidePower, yawAssist, steeringAssist, driftAssist, airControl, stabilityAssist, driftSet, nitro, config, hasCar);
            // Before the nitro flames, which are particles on the car too.
            driftFx.Update(state, hasCar, driftDetector, nearMissDetector, airDetector, nitro.Firing, testMenu.Visible);
            replay.UpdateLayerFx();
            nitroFx.Update(nitro, telemetry.GaugeShown);
            saver.Update();
            PostMessages();
            if (telemetry.GaugeTextures != menuGauge)
            {
                RebuildMenu();
            }
            CheckMenuPad();
            // Before the main menu, so the press that opens the test menu doesn't select its first item.
            testMenu.Process();
            menu.Process();
        }

        /// <summary>Notifies of sound files that failed to load, settings that could not be saved, and once of RealisticNitro running.</summary>
        void PostMessages()
        {
            if (audio.Messages.Count > audioMessages)
            {
                Notify("~r~sound files~w~~n~" + string.Join("~n~", audio.Messages.GetRange(audioMessages, audio.Messages.Count - audioMessages)));
                audioMessages = audio.Messages.Count;
            }
            if (saver.Error != null)
            {
                Notify("~r~settings not saved:~w~ " + saver.Error);
                saver.Error = null;
            }
            // RealisticNitro posts its level to the script AppDomain each frame the player is in a vehicle.
            if (!realisticNitroWarned && AppDomain.CurrentDomain.GetData("RealisticNitro.LevelFrame") != null)
            {
                realisticNitroWarned = true;
                Notify("~r~RealisticNitro found.~w~ DriftPhysicsV has its own nitro; remove RealisticNitro.dll and RealisticNitro.ini from scripts.");
            }
        }

        /// <summary>DriftPhysicsV's menu or the drift effects test, or the game's pause menu, is open.</summary>
        bool MenuOpen => menu.Visible || testMenu.Visible || Function.Call<bool>(Hash.IS_PAUSE_MENU_ACTIVE);

        void ToggleMenu()
        {
            if (testMenu.Visible)
            {
                testMenu.Visible = false;
                return;
            }
            menu.Visible = !menu.Visible;
        }

        bool menuPadHeld;

        /// <summary>Opens or closes the menu when the MenuPad buttons are all held, once per press.</summary>
        void CheckMenuPad()
        {
            if (config.MenuPad.Length == 0)
            {
                return;
            }
            bool held = true;
            foreach (Control action in config.MenuPad)
            {
                held &= GameApi.IsControlHeld(action);
            }
            if (held && !menuPadHeld && Game.LastInputMethod == InputMethod.GamePad)
            {
                ToggleMenu();
            }
            menuPadHeld = held;
        }

        void OnKeyUp(object sender, KeyEventArgs e)
        {
            Keys key = e.KeyData;
            // Typing a take's name.
            if (key == Keys.None || replay.Naming)
            {
                return;
            }
            if (key == config.MenuKey)
            {
                ToggleMenu();
            }
            else if (key == config.ReloadKey)
            {
                Reload();
            }
            else if (key == config.OverlayKey)
            {
                NextOverlay();
            }
            else if (key == config.SlidePowerKey)
            {
                SetSlidePower(!slidePower.On);
            }
            else if (key == config.YawAssistKey)
            {
                SetYawAssist(!yawAssist.On);
            }
            else if (key == config.AirControlKey)
            {
                SetAirControl(!airControl.On);
            }
            else if (key == config.ModeKey)
            {
                SetMode(NextMode());
            }
            else if (key == config.NitroToggleKey)
            {
                SetNitro(!nitro.On);
            }
            else if (carCamera.Active && !MenuOpen && key == config.CameraResetKey)
            {
                carCamera.Reset(state.Vehicle);
            }
            else if (carCamera.Active && !MenuOpen && key == config.CameraFixKey)
            {
                carCamera.ToggleFixed();
            }
            else if (carCamera.Active && !MenuOpen && key == config.CameraPreviousShotKey)
            {
                carCamera.NextShot(-1);
            }
            else if (carCamera.Active && !MenuOpen && ShotPlace(key) >= 0)
            {
                carCamera.PickShot(ShotPlace(key));
            }
            else if (!MenuOpen && key == config.CameraNextCarKey)
            {
                replay.NextCameraCar();
            }
            else if (key == config.ReplayInstantKey)
            {
                replay.Instant(state.Vehicle);
            }
            else if (key == config.ReplayTakeKey)
            {
                replay.ToggleTake();
            }
            else if (key == config.ReplayPlayKey)
            {
                replay.TogglePlay(state.Vehicle);
            }
            else if (key == config.SteeringAssistKey)
            {
                SetSteeringAssist(!steeringAssist.On);
            }
            else if (config.Debug && key == config.LogKey)
            {
                ToggleLog();
            }
            else if (config.Debug && key == config.MarkKey)
            {
                Mark();
            }
            else if (config.Debug && key == config.DumpKey)
            {
                Dump();
            }
            else if (config.Debug && key == config.EditKey)
            {
                Edit();
            }
        }

        /// <summary>
        /// Place in the shot list a number key picks, from 0: 1 to 9 the first nine, 0 the tenth; with Shift too, which
        /// fires nitro. -1 for other keys.
        /// </summary>
        static int ShotPlace(Keys key)
        {
            if ((key & (Keys.Control | Keys.Alt)) != 0)
            {
                return -1;
            }
            Keys code = key & Keys.KeyCode;
            return code == Keys.D0 ? 9 : code >= Keys.D1 && code <= Keys.D9 ? code - Keys.D1 : -1;
        }

        DriftMenu BuildMenu()
        {
            var m = new DriftMenu("NFS-style driving", "v" + typeof(DriftPhysicsScript).Assembly.GetName().Version.ToString(3) + " - ");
            m.AddChoice("Mode",
                "Grip: stability assist and grip balance. Drift: drift assist, drift set, and less downforce when sideways. Adaptive: grip until a drift entry, then drift until the slide ends or the throttle is lifted. Vanilla: the game's physics, with every assist off.",
                Enum.GetNames(typeof(DriveMode)), () => (int)mode, i => SetMode((DriveMode)i));
            menuGauge = telemetry.GaugeTextures;
            bool gauge = menuGauge == GaugeTexturesState.Installed;
            // The gauge can be set in the INI without being installed.
            OverlayMode[] overlays = ((OverlayMode[])Enum.GetValues(typeof(OverlayMode))).Where(o => o != OverlayMode.Gauge || gauge || telemetry.Overlay == o).ToArray();
            m.AddChoice("Overlay",
                (gauge ? "Off, Gauge: tachometer, speed, gear, nitro, and car health, " : "Off, ")
                + "Minimal: mode, speed, drift angle, and inputs, or Full: every measurement.",
                Array.ConvertAll(overlays, o => o.ToString()), () => Array.IndexOf(overlays, telemetry.Overlay), i => SetOverlay(overlays[i]));
            if (gauge)
            {
                DriftMenu g = m.AddMenu("Gauge", "Gauge movement and rev beep.");
                g.AddToggle("Gauge movement", "The gauge moves slightly with the car's g-force.", () => config.GaugeSway, on => Save("Telemetry", "GaugeSway", config.GaugeSway = on));
                g.AddToggle("Rev beep", "A buzzer near the rev limiter, while the gauge shows.", () => config.GaugeRevBeep, on => Save("Telemetry", "GaugeRevBeep", config.GaugeRevBeep = on));
            }
            AddNitroItems(m.AddMenu("Nitro", "Nitro on the Nitro key, its charges, screen effect, and bar.", () => nitro.On));
            AddDriftFxItems(m.AddMenu("Drift effects", "Cartoon smoke, accents, wheel circles, and wings, and their colors.", () => driftFx.On));
            AddCarCameraItems(m.AddMenu("Car Camera", "Car shots on the game's cinematic button, with a camera moved by mouse or right stick.", () => carCamera.On));
            AddReplayItems(m.AddMenu("Replay", "Replays of the player's driving, played back under the game's physics, for Car Camera shots.", () => replay.BufferOn));
            AddTrailItems(m.AddMenu("Light trails", "Red light trails behind the taillights.", () => driftFx.Trails.Brake != BrakeTrails.Off || driftFx.Trails.Faint || driftFx.Trails.Handbrake));
            AddPhysicsItems(m.AddMenu("Physics", "Switches for each part of the driving physics. Not saved: all are on when the game starts."));
            if (config.Debug)
            {
                m.AddAction(() => telemetry.IsLogging ? "Stop log" : "Start log", "Records the player's car to a CSV file each frame.", ToggleLog, false);
                m.AddAction(() => "Mark maneuver", "Starts the next maneuver in the log, with a label.", Mark, true);
                m.AddAction(() => "Dump handling", "Writes the current car's handling memory to a file.", Dump, false);
                m.AddAction(() => "Edit handling", "Changes handling fields of the current car.", Edit, true);
                m.AddAction(() => "Fill nitro", "Fills the current vehicle's nitro tank.", nitro.Fill, false);
                m.AddAction(() => "Drift effects test", "Drift effect settings to try while driving, until the settings are reloaded.", () => testMenu.Visible = true, true);
                m.AddAction(() => "Survey vanilla handling", "Writes every vanilla vehicle's class, size, and handling to a file. Run on foot.", Survey, false);
            }
            m.AddAction(() => "Reload settings", "Reads DriftPhysicsV.ini again.", Reload, false);
            return m;
        }

        void AddPhysicsItems(DriftMenu m)
        {
            m.AddToggle("Slide power", "Extra engine torque while sliding.", () => slidePower.On, SetSlidePower);
            m.AddToggle("Yaw assist", "Rotation damping and alignment toward the front wheels.", () => yawAssist.On, SetYawAssist);
            m.AddToggle("Steering assist", "Steering lock against speed, and countersteer lock.", () => steeringAssist.On, SetSteeringAssist);
            m.AddToggle("Edge of grip", "With grip settings, the rear steps out at the cornering limit, held below a drift.", () => stabilityAssist.EdgeOn, SetEdge);
            m.AddToggle("Air control limit", "Limits rotating the car in the air.", () => airControl.On, SetAirControl);
        }

        void AddNitroItems(DriftMenu m)
        {
            m.AddToggle("Nitro", "Nitro on the Nitro key. Recharges from drifting, air time, and near misses with traffic.", () => nitro.On, SetNitro);
            var charges = new string[Nitro.MaxCharges + 1];
            for (int i = 0; i < charges.Length; i++)
            {
                charges[i] = i == 0 ? "Off" : i.ToString();
            }
            m.AddChoice("Charges",
                "Off: nitro fires while the key is held. 1 to 4: the tank is split into charges, and each press fires one whole charge.",
                charges, () => nitro.Charges, i => Save("Nitro", "Charges", (nitro.Charges = i).ToString()));
            m.AddToggle("Screen effect", "A screen effect while nitro fires.", () => nitroFx.ScreenEffects, SetScreenEffects);
            m.AddToggle("Nitro bar", "A small bar with the nitro level, when the gauge doesn't show.", () => nitroFx.Bar, on => Save("Nitro", "Bar", nitroFx.Bar = on));
        }

        void AddCarCameraItems(DriftMenu m)
        {
            m.AddToggle("Car Camera", "Takes over the game's cinematic button: a tap turns the camera on or off.", () => carCamera.On, SetCarCamera);
            m.AddChoice("Car", "The car the camera follows in a replay with replay cars. Gamepad: LB." + KeyHint(config.CameraNextCarKey),
                replay.CameraCarNames, () => replay.CameraCar, replay.SetCameraCar);
            CarShot[] shots = carCamera.Shots.ToArray();
            m.AddChoice("Shot", "Shots from the Shots list in DriftPhysicsV.ini. The look-behind button, C or the right stick, goes to the next one.",
                Array.ConvertAll(shots, s => CarCamera.ShotNames[(int)s]), () => Array.IndexOf(shots, carCamera.Shot), i => carCamera.SetShot(shots[i], true));
            m.AddChoice("Lens", "On every shot. Wide: a wider view, with the camera closer, so the car keeps its size and looks more dramatic. Narrow: a narrower view, with the camera farther, so the background looks closer.",
                Enum.GetNames(typeof(CameraLens)), () => (int)carCamera.Lens, i => Save("CarCamera", "Lens", (carCamera.Lens = (CameraLens)i).ToString()));
            m.AddChoice("Locked tilt", "Locked shot. Level: horizon stays level. Fixed: tilts with the car. Damped: follows the car's tilt smoothly, without bumps.",
                Enum.GetNames(typeof(LockedTilt)), () => (int)carCamera.Tilt, i => Save("CarCamera", "LockedTilt", (carCamera.Tilt = (LockedTilt)i).ToString()));
            m.AddChoice("Side", "Side shot: the side of the car it shows.", Enum.GetNames(typeof(ShotSide)), () => (int)carCamera.Side,
                i => Save("CarCamera", "Side", (carCamera.Side = (ShotSide)i).ToString()));
            m.AddChoice("Orbit direction", "Orbit shot: the way it circles the car, seen from above. Its speed is OrbitSpeed in DriftPhysicsV.ini.",
                new[] { "Counterclockwise", "Clockwise" }, () => carCamera.OrbitSpeed < 0f ? 1 : 0, i =>
                {
                    float speed = Math.Abs(carCamera.OrbitSpeed);
                    carCamera.OrbitSpeed = i == 1 ? -speed : speed;
                    Save("CarCamera", "OrbitSpeed", carCamera.OrbitSpeed.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture));
                });
            m.AddChoice("Drone control", "Drone shot. Flying, as a flight game: right flies it right, and up dives. Camera, as the other shots: right turns the view right, and up as the game's camera.",
                new[] { "Flying", "Camera" }, () => carCamera.DroneFly ? 0 : 1, i => Save("CarCamera", "DroneControl", (carCamera.DroneFly = i == 0) ? "Flying" : "Camera"));
            var flyingStyles = new[] { DroneStyle.Locked, DroneStyle.Partial, DroneStyle.Height };
            var cameraStyles = new[] { DroneStyle.Orbit, DroneStyle.Gimbal, DroneStyle.Height };
            m.AddChoice("Drone style", "Flying. Locked: the view stays on the car. Partial: the view follows only part of the way, so the car moves in the frame. Camera. Orbit: the drone swings around the car, aimed at it. Gimbal: up and down tilt the view alone. Height, with either: up and down raise and lower the drone straight, aimed at the car.",
                () => Array.ConvertAll(carCamera.DroneFly ? flyingStyles : cameraStyles, s => s.ToString()),
                () => carCamera.DroneFly ? Array.IndexOf(flyingStyles, carCamera.FlyingStyle) : Array.IndexOf(cameraStyles, carCamera.CameraStyle),
                i =>
                {
                    if (carCamera.DroneFly)
                    {
                        Save("CarCamera", "DroneFlyingStyle", (carCamera.FlyingStyle = flyingStyles[i]).ToString());
                    }
                    else
                    {
                        Save("CarCamera", "DroneCameraStyle", (carCamera.CameraStyle = cameraStyles[i]).ToString());
                    }
                });
            m.AddToggle("D-pad distance", "With a gamepad, d-pad up and down bring the camera closer and farther while it shows, in place of the phone and character wheel.",
                () => carCamera.PadDistance, on => Save("CarCamera", "PadDistance", carCamera.PadDistance = on));
            m.AddToggle("Block game recording", "Turns off the game's recording and action replay, for the Rockstar Editor, at all times, with their prompts. For recording with other programs.",
                () => carCamera.BlockGameRecording, on => Save("CarCamera", "BlockGameRecording", carCamera.BlockGameRecording = on));
            m.AddToggle("Shot names", "The shot's name shows briefly when it changes, and when the camera turns on; and a replay's time, while paused, scrubbing, or after a skip.",
                () => carCamera.ShotNamesShown, on => Save("CarCamera", "ShotNames", carCamera.ShotNamesShown = on));
            var huds = new[] { "Hidden", "Overlay only", "Shown" };
            m.AddChoice("HUD", "While the camera is on. Hidden: no HUD, radar, or DriftPhysicsV overlay. Overlay only: DriftPhysicsV's overlay without the game's HUD.",
                huds, () => (int)carCamera.Hud, i => Save("CarCamera", "Hud", (carCamera.Hud = (CarCameraHud)i).ToString()));
        }

        void AddTrailItems(DriftMenu m)
        {
            m.AddChoice("While braking", "Always, only at night, or never.", Enum.GetNames(typeof(BrakeTrails)),
                () => (int)driftFx.Trails.Brake, i => Save("LightTrails", "Brake", (driftFx.Trails.Brake = (BrakeTrails)i).ToString()));
            var brightness = new[] { 0.5f, 1f, 1.5f, 2f };
            m.AddChoice("Brightness", "Of all trails; also twice as bright by day.", Array.ConvertAll(brightness, b => b * 100f + "%"),
                () => Array.IndexOf(brightness, driftFx.Trails.Brightness), i => Save("LightTrails", "Brightness", (driftFx.Trails.Brightness = brightness[i]).ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture)));
            m.AddToggle("Handbrake", "Trails while the handbrake is held, day and night.", () => driftFx.Trails.Handbrake,
                on => Save("LightTrails", "Handbrake", driftFx.Trails.Handbrake = on));
            m.AddToggle("At speed", "Faint trails above 72 km/h while the lights are on, also when not braking.", () => driftFx.Trails.Faint, on => Save("LightTrails", "AtSpeed", driftFx.Trails.Faint = on));
        }

        void AddDriftFxItems(DriftMenu m)
        {
            m.AddToggle("Drift effects", "All of the effects below.", () => driftFx.On, SetDriftFx);
            m.AddToggle("Smoke", "Cartoon smoke in place of the game's while drifting, with bursts beside the car on near misses with traffic.", () => driftFx.ShowSmoke, on => Save("DriftFx", "Smoke", driftFx.ShowSmoke = on));
            m.AddChoice("Colors", "Custom: the colors in DriftPhysicsV.ini.", driftFx.PaletteNames, () => driftFx.PaletteIndex, i =>
            {
                driftFx.PaletteIndex = i;
                Save("DriftFx", "Palette", driftFx.PaletteNames[i]);
            });
            m.AddChoice("Outline", "Black: around the smoke. Accent A or B: the palette's first or second accent color along its upper edges. Alternate: A and B, changing with each new drift.",
                new[] { "Black", "Accent A", "Accent B", "Alternate", "Off" },
                () => (int)driftFx.Outline, i => Save("DriftFx", "Outline", (driftFx.Outline = (SmokeOutline)i).ToString()));
            m.AddToggle("Accents", "Drawn accents during drifts, when a drift or nitro starts, on near misses, and on some landings, changes of direction, drift ends, and nitro ends.", () => driftFx.ShowAccents, on => Save("DriftFx", "Accents", driftFx.ShowAccents = on));
            m.AddChoice("Accent amount", "Light: fewer accents and wheel circles, with the same smoke.", Enum.GetNames(typeof(DriftFxPreset)), () => (int)driftFx.Preset, i => Save("DriftFx", "Preset", (driftFx.Preset = (DriftFxPreset)i).ToString()));
            m.AddToggle("Wheel circles", "Circles scribbled around the wheels, on some drift starts and ends, changes of direction, landings, and fast corners at the edge of grip.", () => driftFx.ShowCircles, on => Save("DriftFx", "WheelCircles", driftFx.ShowCircles = on));
            m.AddToggle("Wings", "Wings on jumps.", () => driftFx.ShowWings, on => Save("DriftFx", "Wings", driftFx.ShowWings = on));
        }

        void SetSlidePower(bool on)
        {
            slidePower.On = on;
            Notify("slide power " + OnOff(on));
        }

        void SetYawAssist(bool on)
        {
            yawAssist.On = on;
            Notify("yaw assist " + OnOff(on));
        }

        void SetSteeringAssist(bool on)
        {
            steeringAssist.On = on;
            Notify("steering assist " + OnOff(on));
        }

        void SetMode(DriveMode next)
        {
            mode = next;
            adaptiveMode.Reset();
            Notify((next == DriveMode.Drift ? "~o~drift" : next == DriveMode.Adaptive ? "~g~adaptive"
                : next == DriveMode.Vanilla ? "~c~vanilla" : "~b~grip") + "~w~ mode");
        }

        /// <summary>Next overlay, skipping the gauge when driftgauge.ytd isn't installed.</summary>
        void NextOverlay()
        {
            bool gauge = telemetry.GaugeTextures == GaugeTexturesState.Installed;
            SetOverlay(telemetry.Overlay == OverlayMode.Off ? (gauge ? OverlayMode.Gauge : OverlayMode.Minimal)
                : telemetry.Overlay == OverlayMode.Gauge ? OverlayMode.Minimal
                : telemetry.Overlay == OverlayMode.Minimal ? OverlayMode.Full : OverlayMode.Off);
        }

        void SetOverlay(OverlayMode overlay) => Save("Telemetry", "OverlayAtStart", (telemetry.Overlay = overlay).ToString());

        void Save(string section, string name, bool value) => saver.Set(section, name, value);

        void Save(string section, string name, string value) => saver.Set(section, name, value);

        /// <summary>Builds the menu again, for items that come and go, keeping it open or closed.</summary>
        void RebuildMenu()
        {
            bool visible = menu.Visible;
            menu.Visible = false;
            menu = BuildMenu();
            menu.Visible = visible;
        }

        DriveMode NextMode() => mode == DriveMode.Grip ? DriveMode.Drift : mode == DriveMode.Drift ? DriveMode.Adaptive
            : mode == DriveMode.Adaptive ? DriveMode.Vanilla : DriveMode.Grip;

        string ModeName() => mode == DriveMode.Drift ? "Drift" : mode == DriveMode.Adaptive ? "Adaptive"
            : mode == DriveMode.Vanilla ? "Vanilla" : "Grip";

        /// <summary>Moves the drift blend toward the mode's target: in over BlendIn seconds, out over BlendOut seconds.</summary>
        void UpdateBlend(bool hasCar)
        {
            if (mode == DriveMode.Adaptive)
            {
                adaptiveMode.Update(state, hasCar);
            }
            AdaptiveModeSettings s = adaptiveMode.For(hasCar ? state.HandlingName : "");
            float target = mode == DriveMode.Drift || (mode == DriveMode.Adaptive && adaptiveMode.Drifting) ? 1f
                : mode == DriveMode.Adaptive && adaptiveMode.Armed ? s.ArmBlend : 0f;
            float blendOut = mode == DriveMode.Adaptive && adaptiveMode.LiftedOut ? s.LiftBlendOut : s.BlendOut;
            float dt = Game.LastFrameTime;
            driftBlend = target > driftBlend
                ? Math.Min(target, driftBlend + dt / Math.Max(0.01f, s.BlendIn))
                : Math.Max(target, driftBlend - dt / Math.Max(0.01f, blendOut));
        }

        /// <summary>The Mode key of the car's [Handling.NAME] section, else Default of [Mode].</summary>
        DriveMode DefaultMode(string handlingName)
        {
            string global = config.Ini.GetValue("Mode", "Default", "Adaptive");
            string text = config.Ini.GetValue("Handling." + handlingName, "Mode", global);
            switch (text.Trim().ToLowerInvariant())
            {
                case "drift": return DriveMode.Drift;
                case "grip": return DriveMode.Grip;
                case "vanilla": return DriveMode.Vanilla;
                default: return DriveMode.Adaptive;
            }
        }

        void SetEdge(bool on)
        {
            stabilityAssist.EdgeOn = on;
            Notify("edge of grip " + OnOff(on));
        }

        void SetNitro(bool on)
        {
            Save("Nitro", "Enabled", nitro.On = on);
            Notify("nitro " + OnOff(on));
        }

        void SetScreenEffects(bool on)
        {
            if (nitroFx.SetScreenEffects(on))
            {
                // The INI had none to turn on.
                Save("Nitro", "ScreenEffect", nitroFx.ScreenEffect);
            }
            Save("Nitro", "ScreenEffects", on);
        }

        void SetDriftFx(bool on)
        {
            driftFx.SetOn(on);
            Save("DriftFx", "Enabled", on);
            Notify("drift effects " + OnOff(on));
        }

        void AddReplayItems(DriftMenu m)
        {
            m.AddToggle("Buffer", "Keeps the last " + replay.BufferLength.ToString("0") + " s of driving, for an instant replay.", () => replay.BufferOn, on =>
            {
                replay.SetBuffer(on);
                Save("Replay", "Buffer", on);
            });
            m.AddAction(() => "Instant replay", "The buffer becomes the take, and plays from " + replay.InstantLength.ToString("0") + " s before its end." + KeyHint(config.ReplayInstantKey),
                () => replay.Instant(state.Vehicle), true);
            m.AddAction(() => replay.Recording ? "Stop take" : "Record take", "Records a take until stopped; with replay cars, against them." + KeyHint(config.ReplayTakeKey),
                replay.ToggleTake, true);
            m.AddAction(() => replay.Playing ? "Stop replay" : "Play take", "Plays the take once; again plays it again." + KeyHint(config.ReplayPlayKey),
                () => replay.TogglePlay(state.Vehicle), true, () => replay.TakeName);
            m.AddAction(() => "Save take", "Saves the take to a file in scripts/DriftPhysics/replays/.",
                replay.SaveTake, true);
            m.AddList("Files", "The newest " + ReplayFiles.Listed + " replay files. Selecting one makes it the take.",
                () =>
                {
                    replay.ReadFiles();
                    return replay.Files.Select(f => new DriftMenu.ListEntry
                    {
                        Title = f.Name,
                        AltTitle = $"{f.Length:0.0} s  {f.Car}",
                        Description = "Makes this file the take.",
                    }).ToList();
                },
                i => replay.LoadTake(replay.Files[i], state.Vehicle), "No replay files yet");
            m.AddAction(() => "Add take", "Adds the take as a replay car, played beside this car when recording a take and in playback.", replay.AddLayer, false,
                () => $"{replay.Layers.Count}/{replay.MaxLayers}");
            m.AddAction(() => replay.LayersOnly ? "Stop replay" : "Play replay cars", "Plays the replay cars alone, each as recorded, while this car waits where it is.",
                () => replay.TogglePlayLayers(state.Vehicle), true);
            m.AddBuiltMenu("Replay cars", "Takes played by replay cars, with their DriftFX colors in playback.", BuildLayerItems);
            m.AddChoice("Start", "Recording against replay cars. Behind: this car behind the first one. Here: where it is.", new[] { "Behind", "Here" },
                () => replay.StartBehind ? 0 : 1, i => Save("Replay", "Start", (replay.StartBehind = i == 0) ? "Behind" : "Here"));
            m.AddToggle("Catch-up", "Recording against replay cars: full throttle pushes this car toward the one ahead, strongly from far away.",
                () => replay.CatchUp, on => Save("Replay", "CatchUp", replay.CatchUp = on));
            m.AddToggle("Sync overlay", "Recording against replay cars: their paths and markers, and the distance to the one ahead.",
                () => replay.SyncOverlayOn, on => Save("Replay", "SyncOverlay", replay.SyncOverlayOn = on));
            m.AddChoice("After", "Where the car is when a replay ends. Left: where the replay ended. Back: where it was when the replay started.",
                Enum.GetNames(typeof(ReplayAfter)), () => (int)replay.After, i => Save("Replay", "After", (replay.After = (ReplayAfter)i).ToString()));
            m.AddChoice("Traffic", "During a replay. Cleared: no traffic or peds, and those near the take removed at its start. Thinned: fewer. Normal: as usual.",
                Enum.GetNames(typeof(ReplayTraffic)), () => (int)replay.Traffic, i => Save("Replay", "Traffic", (replay.Traffic = (ReplayTraffic)i).ToString()));
            var speeds = new[] { 1f, 0.5f, 0.25f };
            m.AddChoice("Slow motion", "Speed of the replay; the whole game slows with it.", new[] { "1x", "0.5x", "0.25x" },
                () => Array.IndexOf(speeds, replay.SlowMotion), i => Save("Replay", "SlowMotion", (replay.SlowMotion = speeds[i]).ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture)));
            m.AddToggle("Keep driver in", "During a replay, the driver isn't thrown through the windscreen in a crash.", () => replay.KeepDriver,
                on => Save("Replay", "KeepDriver", replay.KeepDriver = on));
        }

        void BuildLayerItems(DriftMenu m)
        {
            string[] palettes = driftFx.PaletteNames;
            if (replay.Layers.Count > 0)
            {
                // None, the followed car, then each replay car.
                var cars = new List<string> { "None", "Camera's car" };
                cars.AddRange(replay.CameraCarNames().Skip(1));
                m.AddChoice("Main car", "Replay car with full DriftFX, as this car's; the others' are lighter. Camera's car: whichever one Car Camera follows.",
                    cars.ToArray(), () => replay.MainLayer == Replay.MainNone ? 0 : replay.MainLayer == Replay.MainFollowed ? 1 : replay.MainLayer + 2,
                    i => replay.SetMainLayer(i == 0 ? Replay.MainNone : i == 1 ? Replay.MainFollowed : i - 2));
                m.AddChoice("Other cars", "DriftFX on the replay cars other than the main car.", new[] { "Light", "None" },
                    () => replay.OthersFx ? 0 : 1, i => Save("Replay", "OtherCarEffects", (replay.OthersFx = i == 0) ? "Light" : "None"));
            }
            for (int i = 0; i < replay.Layers.Count; i++)
            {
                int n = i;
                ReplayLayer layer = replay.Layers[i];
                m.AddChoice($"{n + 1}: {layer.Name}", "DriftFX colors of this replay car in playback.", palettes, () => layer.Palette, p => layer.Palette = p);
                m.AddAction(() => $"Remove {n + 1}", "", () =>
                {
                    replay.RemoveLayer(n);
                    m.Rebuild();
                }, false);
            }
            if (replay.Layers.Count == 0)
            {
                m.AddAction(() => "None yet", "Add take adds the take as one.", () => { }, false);
            }
        }

        static string KeyHint(Keys key) => key == Keys.None ? "" : " Key: " + Config.KeyName(key) + ".";

        void SetCarCamera(bool on)
        {
            carCamera.SetOn(on);
            Save("CarCamera", "Enabled", on);
            Notify("Car Camera " + OnOff(on));
        }

        void SetAirControl(bool on)
        {
            airControl.On = on;
            Notify("air control limit " + OnOff(on));
        }

        static string OnOff(bool on) => on ? "~g~on" : "~r~off";

        void Reload()
        {
            bool debug = config.Debug;
            string shots = string.Join(",", carCamera.Shots);
            LoadSettings();
            if (string.Join(",", carCamera.Shots) != shots && config.Debug == debug)
            {
                // The Shot choice lists the shot list.
                RebuildMenu();
            }
            if (config.Debug != debug)
            {
                if (!config.Debug && telemetry.IsLogging)
                {
                    ToggleLog();
                }
                if (!config.Debug)
                {
                    testMenu.Visible = false;
                    driftFx.StopTests();
                }
                // The debug switch adds or removes menu items.
                RebuildMenu();
            }
            Notify("settings reloaded.");
        }

        void ToggleLog()
        {
            if (telemetry.IsLogging)
            {
                Notify("log saved to ~y~" + Relative(telemetry.StopLog()));
            }
            else
            {
                telemetry.StartLog();
                Notify("logging." + (config.MarkKey != Keys.None ? " Mark: " + Config.KeyName(config.MarkKey) : ""));
            }
        }

        void Mark()
        {
            if (!telemetry.IsLogging)
            {
                Notify("start the log first.");
                return;
            }
            // The game keeps running while the text box is open. Prefilled with the last label; Esc cancels.
            string label = Game.GetUserInput(WindowTitle.EnterMessage60, telemetry.CurrentLabel, 60);
            if (label != null)
            {
                telemetry.Mark(label);
                Notify("mark " + telemetry.CurrentMark + " " + telemetry.CurrentLabel);
            }
        }

        void Survey()
        {
            string path = HandlingSurvey.Write(Path.Combine(dataDir, "dumps"), out int count);
            Notify(count + " vehicles surveyed to ~y~" + Relative(path));
        }

        void Dump()
        {
            if (RequireCar())
            {
                string path = HandlingDump.Write(state, Path.Combine(dataDir, "dumps"), out string lockCopies);
                Notify("handling dumped to ~y~" + Relative(path) + "~w~~n~steering lock at " + lockCopies);
            }
        }

        void Edit()
        {
            if (!RequireCar())
            {
                return;
            }
            string input = Game.GetUserInput(WindowTitle.EnterMessage60, editor.Last, 60);
            var messages = new List<string>();
            foreach (string statement in (input ?? "").Split(';'))
            {
                string message = statement.Trim().Equals("respawn", StringComparison.OrdinalIgnoreCase)
                    ? (VehicleRespawn.Respawn(state.Vehicle) != null ? "respawned" : "~r~respawn failed")
                    : editor.Apply(state.Vehicle, state.Handling, statement);
                if (message != null)
                {
                    messages.Add(message);
                }
            }
            if (input != null && input.Trim().Length > 0)
            {
                editor.Last = input.Trim();
            }
            if (messages.Count > 0)
            {
                Notify(state.HandlingName + ": " + string.Join("~n~", messages));
            }
        }

        /// <summary>Applies the handling policies; respawns the player's car when its handling changed.</summary>
        void ApplyHandling()
        {
            HashSet<IntPtr> changed = layer.Apply(config);
            foreach (string message in layer.Messages)
            {
                Notify("~r~" + message);
            }
            Ped player = Game.Player.Character;
            Vehicle car = player.CurrentVehicle;
            if (car != null && car.Exists() && car.Driver == player && car.HandlingData.IsValid
                && changed.Contains(car.HandlingData.MemoryAddress))
            {
                string name = HandlingInfo.Name(car, car.HandlingData);
                Notify(VehicleRespawn.Respawn(car) != null ? "handling " + name + " changed; car respawned." : "~r~respawn failed");
            }
        }

        bool RequireCar()
        {
            if (state.Handling != null)
            {
                return true;
            }
            Notify("get in a car first.");
            return false;
        }

        string Relative(string path)
        {
            return path.StartsWith(BaseDirectory) ? "scripts" + path.Substring(BaseDirectory.Length) : path;
        }

        static void Notify(string message)
        {
            GameApi.Notify(Title + " " + message);
        }
    }
}
