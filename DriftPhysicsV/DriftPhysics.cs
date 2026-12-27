// DriftPhysics: NFSU2-style driving physics for GTA V Legacy and Enhanced, ScriptHookVDotNet v3.

using System;
using System.Globalization;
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

    // Disposes its fields in OnAborted, when ScriptHookVDotNet stops the script.
#pragma warning disable CA1001
    public class DriftPhysicsScript : Script
#pragma warning restore CA1001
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
        readonly DriftBoost driftBoost = new DriftBoost();
        readonly DriftLamp driftLamp = new DriftLamp();
        readonly AdaptiveMode adaptiveMode = new AdaptiveMode();
        DriveMode mode = DriveMode.Adaptive;
        int modeVehicle;
        float driftBlend;
        readonly HandlingLayer layer = new HandlingLayer();
        readonly AirControl airControl = new AirControl();
        readonly PoliceBumpFix policeBumpFix = new PoliceBumpFix();
        readonly ManualTransmission manual = new ManualTransmission();
        readonly DriftDetector driftDetector = new DriftDetector();
        readonly NearMissDetector nearMissDetector = new NearMissDetector();
        readonly AirDetector airDetector = new AirDetector();
        readonly Nitro nitro = new Nitro();
        readonly ScriptAudio audio;
        readonly NitroFx nitroFx;
        readonly DriftFx driftFx = new DriftFx();
        readonly NpcTrails npcTrails = new NpcTrails();
        readonly HashSet<int> ownCars = new HashSet<int>();
        readonly CarCamera carCamera = new CarCamera();
        readonly RenderTest renderTest = new RenderTest();
        readonly AuraFx auraFx = new AuraFx();
        readonly AuraTrigger auraTrigger = new AuraTrigger(new Random());
        readonly BackfireFx backfireFx;
        readonly BackfireTrigger backfireTrigger = new BackfireTrigger(new Random());
        readonly TwoStep twoStep = new TwoStep();
        /// <summary>Car that 2-step holds by its handbrake; else null.</summary>
        Vehicle launchCar;
        /// <summary>Handle of the car the backfire's triggers follow.</summary>
        int backfireCar;
        /// <summary>Backfire test: time left of 2-step's shots, s; nitro's drawn flame; and the readout.</summary>
        float testSteps;
        bool testNitroFlame, backfireReadout;
        /// <summary>Time left to show nitro's drawn flame after a car's flame setting is changed, s.</summary>
        float offsetFlame;
        readonly ReadoutText backfireText = new ReadoutText(new System.Drawing.PointF(500f, 110f));
        readonly Weight weight = new Weight();
        readonly RealisticPower realisticPower = new RealisticPower();
        readonly NightLookFx nightLook = new NightLookFx();
        readonly ShaderBridge shaderBridge = new ShaderBridge();
        readonly StampFx stamp;
        readonly Headlights headlights = new Headlights();
        readonly Replay replay = new Replay();
        int audioMessages;
        bool realisticNitroWarned, manualWarned;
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
            backfireFx = new BackfireFx(audio);
            driftFx.Flames = backfireFx;
            telemetry = new Telemetry(Path.Combine(dataDir, "logs"), audio) { NearMiss = nearMissDetector };
            stamp = new StampFx(Path.Combine(dataDir, "telemetry"));
            carCamera.ShotChanged = shot => Save("CarCamera", "Shot", shot.ToString());
            replay.Notify = Notify;
            nightLook.Notify = Notify;
            replay.Started += () =>
            {
                if (!replay.LayersOnly)
                {
                    nitro.SetLevel(replay.StartNitroLevel);
                }
                // Replay cars alone show nothing on the game's camera.
                carCamera.StartForReplay(state.Vehicle, replay.LayersOnly);
            };
            replay.Stopped += carCamera.EndReplay;
            replay.Skipped += carCamera.Cut;
            replay.CameraCarChanged += carCamera.Cut;
            replay.NewLayerFx = (palette, full) => new LayerFx(config.Ini, driftFx, palette, config.MinSlipSpeed, full, auraFx, auraTrigger, () => auraFx.On || auraTrigger.Always,
                backfireFx, backfireTrigger, twoStep);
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
            // Runs on a script reload too: game memory first, since the next instance takes what it finds as the game's own.
            // ScriptHookVDotNet logs what the steps throw.
            Cleanup.Run(
                steeringAssist.Restore,
                driftAssist.Restore,
                stabilityAssist.Restore,
                driftSet.Restore,
                policeBumpFix.Restore,
                manual.Restore,
                headlights.Release,
                () => editor.Apply(null, null, "reset"),
                layer.RestoreAll,
                saver.Flush,
                () => nitroFx.StopFiring(true),
                () => nitroFx.ClearSpeedo(),
                driftFx.Dispose,
                npcTrails.Stop,
                replay.Dispose,
                carCamera.Dispose,
                renderTest.Clear,
                auraFx.Dispose,
                ReleaseLaunch,
                backfireFx.Dispose,
                nightLook.Clear,
                shaderBridge.Dispose,
                stamp.Dispose,
                audio.Dispose,
                telemetry.Dispose,
                () => TrailTrace.Stop(),
                () => CameraTrace.Stop(),
                () => CameraStopTrace.Stop(),
                () => CameraSwitchTrace.Stop());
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
            PadInput.Reset(config.PadComboOrder);
            saver.On = config.SaveChanges;
            telemetry.Overlay = OverlayChoices.AtStart(config.OverlayAtStart, config.Debug);
            HandlingInfo.LoadNames(config);
            slidePower.Load(config.Ini);
            yawAssist.Load(config.Ini);
            steeringAssist.Load(config.Ini);
            driftAssist.Load(config.Ini, !loaded);
            airControl.Load(config.Ini);
            policeBumpFix.Load(config.Ini);
            manual.Load(config.Ini);
            manual.UpKey = config.ShiftUpKey;
            manual.DownKey = config.ShiftDownKey;
            manual.UpPad = config.ShiftUpPad;
            manual.DownPad = config.ShiftDownPad;
            headlights.Load(config.Ini);
            stabilityAssist.Load(config.Ini);
            adaptiveMode.Load(config.Ini);
            driftSet.Load(config.Ini);
            driftBoost.Load(config.Ini);
            driftLamp.Load(config.Ini);
            driftDetector.Load(config.Ini);
            nearMissDetector.Load(config.Ini);
            airDetector.Load(config.Ini);
            nitro.Load(config.Ini);
            nitroFx.Load(config.Ini);
            driftFx.Load(config.Ini);
            npcTrails.Load(config.Ini);
            carCamera.Load(config.Ini);
            renderTest.Load(config.Ini);
            auraFx.Load(config.Ini);
            auraTrigger.Load(config.Ini);
            backfireFx.Load(config.Ini);
            backfireTrigger.Load(config.Ini);
            twoStep.On = config.Ini.GetValue("Backfire", "TwoStep", false);
            LoadBackfireSounds();
            nightLook.Load(config.Ini);
            shaderBridge.Load(config.Ini);
            stamp.Load(config.Ini);
            replay.Load(config.Ini);
            weight.Load(config.Ini);
            realisticPower.Load(config.Ini);
            replay.FilesDir = Path.Combine(dataDir, "replays");
            replay.PaletteCount = driftFx.PaletteNames.Length;
            replay.BasePalette = driftFx.PaletteIndex;
            carCamera.ToggleKey = config.CarCameraKey;
            carCamera.TogglePad = config.CarCameraPad;
            carCamera.CloserKey = config.CameraCloserKey;
            carCamera.FartherKey = config.CameraFartherKey;
            loaded = true;
        }

        void OnTick(object sender, EventArgs e)
        {
            DriftFx.NewFrame();
            PadInput.Update(config.MenuPad, config.NitroPad, config.CarCameraPad, config.ShiftUpPad, config.ShiftDownPad);
            if (applyPending)
            {
                applyPending = false;
                ApplyHandling();
            }
            VehicleRespawn.Update();
            bool hasCar = state.Update(Game.Player.Character.CurrentVehicle, config.MinSlipSpeed);
            if (hasCar)
            {
                layer.Keep(state.HandlingAddress);
            }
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
            weight.Update(state, layer, hasCar && state.Vehicle.Driver == Game.Player.Character);
            if (replay.Naming)
            {
                // Shift while typing a take's name.
                nitro.HeldOverride = false;
            }
            else if (MenuOpen && nitro.HeldOverride == null)
            {
                // Buttons that navigate a menu.
                nitro.HeldOverride = false;
            }
            bool vanilla = mode == DriveMode.Vanilla;
            bool physics = hasCar && !vanilla;
            policeBumpFix.Update(!vanilla);
            manual.Update(PlayerCar(), replay.PlayerGear, MenuOpen);
            if (headlights.Update(PlayerCar(), !MenuOpen && !replay.Playing && !replay.Naming))
            {
                SaveHeadlights();
            }
            UpdateTwoStep(hasCar);
            audio.Update();
            UpdateBlend(hasCar);
            state.DriftBlend = driftBlend;
            state.DriftMode = driftBlend >= 0.5f;
            driftAssist.Blend = driftBlend;
            airControl.Update(state, physics);
            slidePower.Kick = mode == DriveMode.Adaptive ? adaptiveMode.KickTorque : 0f;
            driftDetector.Update(state, hasCar, nitro.On || driftFx.On || driftLamp.On);
            nearMissDetector.Update((nitro.On && nitro.NearMissTrick) || driftFx.On);
            airDetector.Update(state, hasCar, ((nitro.On && nitro.AirTrick) || driftFx.On) && !replay.Scrubbing);
            nitro.Update(state, hasCar, driftDetector, nearMissDetector, airDetector, config);
            slidePower.NitroInput = nitro.Multiplier;
            slidePower.NitroInDrift = nitro.InDrift;
            realisticPower.Update(state, slidePower, physics && state.Vehicle.Driver == Game.Player.Character);
            bool boostOn = driftBoost.On && (mode == DriveMode.Drift || mode == DriveMode.Adaptive);
            driftBoost.Update(state, physics && boostOn);
            slidePower.DriftBoost = driftBoost.Player.Torque;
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
            replay.MenuOpen = MenuOpen;
            replay.TimeShown = carCamera.ShotNamesShown;
            replay.CameraShows = carCamera.Active;
            replay.Update(state, hasCar, nitro);
            // The game's camera only follows the player's car, which waits during the replay cars alone.
            carCamera.SetReplayInput(replay.Playing, replay.CameraForward, replay.CameraSteer, replay.CameraVertical, replay.CameraHorn,
                replay.LayersOnly || replay.CameraSubject != null);
            // Before the overlay, which it can hide.
            carCamera.Subject = replay.CameraSubject;
            TaillightGlow.CameraCar = (carCamera.Active ? carCamera.Subject ?? state.Vehicle : state.Vehicle)?.Handle ?? 0;
            carCamera.Fisheye = shaderBridge.FisheyeOn;
            carCamera.FisheyeFov = shaderBridge.FisheyeFov;
            Vehicle driven = PlayerCar();
            if (driven != null && carCamera.On)
            {
                PadActions.Disable(config.CarCameraPad);
            }
            if (driven != null && nitro.On && Nitro.IsLand(driven) && !replay.Playing)
            {
                PadActions.Disable(config.NitroPad);
            }
            if (telemetry.IsLogging)
            {
                telemetry.NitroButtons = string.Concat(config.NitroPad.Select(b => GameApi.IsControlHeld(b) ? "1" : "0"));
                telemetry.NitroPad = PadInput.Counts(config.NitroPad);
                telemetry.PadLast = Game.LastInputMethod == InputMethod.GamePad;
                telemetry.AimHeld = GameApi.IsControlHeld(Control.VehicleAim);
                telemetry.AimGame = Function.Call<bool>(Hash.IS_CONTROL_PRESSED, 0, (int)Control.VehicleAim);
                telemetry.DriveBy = Function.Call<bool>(Hash.IS_PED_DOING_DRIVEBY, Game.Player.Character);
            }
            carCamera.PadTaken = PadActions.HasDpad(config.CarCameraPad) || (manual.Shifting && (PadActions.HasDpad(config.ShiftUpPad) || PadActions.HasDpad(config.ShiftDownPad)))
                || (nitro.On && !replay.Playing && PadActions.HasDpad(config.NitroPad));
            carCamera.Update(state.Vehicle, MenuOpen);
            CarShot shown = carCamera.ShownShot;
            bool dashCam = carCamera.Active && shown == CarShot.DashCam;
            float lensFisheye = carCamera.ShownFisheyeFov;
            nightLook.Update(carCamera.Active, shown);
            carCamera.Darkness = nightLook.Darkness;
            renderTest.Update(carCamera.Subject ?? state.Vehicle);
            bool nightView = nightLook.InView(carCamera.Active, shown);
            shaderBridge.UpdateMarker();
            // The fisheye would curve the stamp and overlay with the picture, unless they're drawn after it.
            bool curved = lensFisheye > 0f && !shaderBridge.BeforeHud;
            stamp.Update(carCamera.Subject ?? state.Vehicle, nightView, curved, config.SpeedMph, replay.Playing);
            float lookStrength = nightLook.Look.LookStrength;
            shaderBridge.HudHidden = carCamera.HidesOverlay;
            shaderBridge.Gauge = telemetry.GaugeArea;
            shaderBridge.Update(dashCam ? LookView.DashCam : carCamera.Active ? LookView.CarCamera : LookView.Normal, lensFisheye, nightView, nightLook.Darkness,
                lookStrength, renderTest, stamp.Area, carCamera.Subject ?? state.Vehicle);
            CameraSwitchTrace.Record(carCamera, state.Vehicle, dashCam, nightView, lookStrength, lensFisheye, shaderBridge.On);
            bool overlayHidden = carCamera.HidesOverlay || curved;
            telemetry.Hidden = overlayHidden;
            nitroFx.Hidden = overlayHidden;
            driftLamp.Hidden = overlayHidden;
            telemetry.ModeName = ModeName();
            telemetry.PoliceBumpFix = policeBumpFix.Active;
            telemetry.ManualGear = manual.Gear;
            telemetry.RevCut = manual.Cutting;
            telemetry.RevMatch = manual.Matching;
            telemetry.EngineBrake = manual.EngineBrake;
            telemetry.GearTop = manual.GearTop;
            telemetry.AdaptiveTrigger = mode != DriveMode.Adaptive ? "" : adaptiveMode.Drifting ? adaptiveMode.Trigger : adaptiveMode.Kicking ? "kick" : adaptiveMode.Armed ? "armed" : "";
            telemetry.Update(state, slidePower, yawAssist, steeringAssist, driftAssist, airControl, stabilityAssist, driftSet, driftBoost, nitro, config, hasCar);
            UpdateBackfire(hasCar);
            // Before the nitro flames, which are particles on the car too.
            driftFx.Update(state, hasCar, driftDetector, nearMissDetector, airDetector, nitro.Firing, testMenu.Visible);
            backfireFx.Finish();
            ShowBackfireReadout();
            UpdateAura(hasCar);
            replay.UpdateLayerFx();
            UpdateNpcTrails();
            nitroFx.Update(nitro, telemetry.GaugeShown);
            driftLamp.Update(hasCar && state.PlayerDrives && !telemetry.GaugeShown, driftDetector.Active, boostOn, driftBoost.Player);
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

        /// <summary>
        /// Notifies of sound files that failed to load, settings that could not be saved, and once each of RealisticNitro
        /// running and of manual transmission set in the INI but unable to work.
        /// </summary>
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
            if (!manualWarned && manual.On && (manual.OtherFound || manual.Unsupported))
            {
                manualWarned = true;
                Notify("manual transmission " + (manual.OtherFound ? "~r~off~w~: remove Manual Transmission (Gears.asi) to use it" : "~r~not supported~w~ in this game version"));
            }
            // RealisticNitro posts its level to the script AppDomain each frame the player is in a vehicle.
            if (!realisticNitroWarned && AppDomain.CurrentDomain.GetData("RealisticNitro.LevelFrame") != null)
            {
                realisticNitroWarned = true;
                Notify("~r~RealisticNitro found.~w~ DriftPhysicsV has its own nitro; remove RealisticNitro.dll and RealisticNitro.ini from scripts.");
            }
        }

        /// <summary>DriftPhysicsV's menu, the drift effects test, the game's pause menu, or a game prompt such as Exit race is open.</summary>
        bool MenuOpen => menu.Visible || testMenu.Visible || Function.Call<bool>(Hash.IS_PAUSE_MENU_ACTIVE) || PromptOpen();

        int promptEnd;

        /// <summary>A game prompt is open, or closed in the last 300 ms; the button that closes it can arrive after it closes.</summary>
        bool PromptOpen()
        {
            if (Function.Call<bool>(Hash.IS_WARNING_MESSAGE_ACTIVE))
            {
                promptEnd = Game.GameTime + 300;
            }
            return Game.GameTime < promptEnd;
        }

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
            bool held = PadInput.Counts(config.MenuPad);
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
            else if (key == config.OverlayKey)
            {
                NextOverlay();
            }
            else if (key == config.NitroToggleKey)
            {
                SetNitro(!nitro.On);
            }
            else if (!MenuOpen && key == config.WipersKey)
            {
                SetWipers((WiperSetting)(((int)shaderBridge.Wipers + 1) % Enum.GetValues(typeof(WiperSetting)).Length));
                Notify("wipers " + shaderBridge.Wipers.ToString().ToLowerInvariant());
            }
            else if (!MenuOpen && key == config.LookKey)
            {
                SetLook((LookChoice)(((int)shaderBridge.Look.Look + 1) % LookNames.Length));
                Notify("look " + (shaderBridge.Look.Look == LookChoice.Off ? "off" : LookNames[(int)shaderBridge.Look.Look]) + (shaderBridge.On ? "" : ", with ReShade effects off"));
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
            else if (config.Debug && key == config.LogKey)
            {
                ToggleLog();
            }
            else if (config.Debug && key == config.MarkKey)
            {
                Mark();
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
            m.AddChoice("Transmission", "Auto: the game's gearbox. Manual: shift up and down on the shift keys.", new[] { "Auto", "Manual" },
                () => manual.On && !manual.Unsupported && !manual.OtherFound ? 1 : 0, i => SetTransmission(i == 1));
            menuGauge = telemetry.GaugeTextures;
            AddOverlayItems(m.AddMenu("Overlay", "What shows on the screen while driving, and gauge options.", () => telemetry.Overlay.ToString()));
            AddNitroItems(m.AddMenu("Nitro", "Nitro on the Nitro key, its charges, screen effect, and bar.", () => nitro.On));
            AddDriftFxItems(m.AddMenu("Drift effects", "Cartoon smoke, accents, wheel circles, wings, and their colors; and the aura.", () => driftFx.On));
            AddLightItems(m.AddMenu("Lights", "Red light trails behind the taillights, taillight glow, coronas, and headlights.",
                () => headlights.Keep || driftFx.Trails.Brake != BrakeTrails.Off || driftFx.Trails.Faint || driftFx.Trails.Handbrake || driftFx.Glow.On));
            AddCarCameraItems(m.AddMenu("Car Camera", "Car shots on the game's cinematic button, with a camera moved by mouse or right stick.", () => carCamera.On));
            AddReplayItems(m.AddMenu("Replay", "Record your driving and play it back, for Car Camera shots.",
                () => replay.Recording ? "Recording" : replay.Playing ? "Playing" : ""));
            AddReShadeItems(m.AddMenu("ReShade", "Effects drawn by ReShade.", () => shaderBridge.On));
            AddPhysicsItems(m.AddMenu("Physics", "Preset, power, drift boost, and switches for each part of the driving physics. Switches from Slide power down aren't saved: all are on when the game starts."));
            if (config.Debug)
            {
                AddDebugItems(m.AddMenu("Debug", "Logs, handling dumps and edits, and tests."));
            }
            m.AddAction(() => "Reload settings", "Reads DriftPhysicsV.ini again.", Reload, false);
            return m;
        }

        void AddOverlayItems(DriftMenu m)
        {
            bool gauge = menuGauge == GaugeTexturesState.Installed;
            // The gauge can be set in the INI without being installed.
            OverlayMode[] overlays = OverlayChoices.All(gauge, config.Debug, telemetry.Overlay);
            m.AddChoice("Overlay",
                (gauge ? "Gauge: tachometer, speed, gear, nitro, and car health. " : "") + "Minimal: mode, speed, drift angle, and inputs."
                + (config.Debug ? " Full: every measurement." : ""),
                Array.ConvertAll(overlays, o => o.ToString()), () => Array.IndexOf(overlays, telemetry.Overlay), i => SetOverlay(overlays[i]));
            if (gauge)
            {
                m.AddToggle("Gauge movement", "The gauge moves slightly with the car's g-force.", () => config.GaugeSway, on => Save("Telemetry", "GaugeSway", config.GaugeSway = on));
                m.AddToggle("Rev beep", "A buzzer near the rev limiter, with the gauge on.", () => config.GaugeRevBeep, on => Save("Telemetry", "GaugeRevBeep", config.GaugeRevBeep = on));
            }
            m.AddToggle("Drift lamp", "Blue while drifting and gold during drift boost, with a bar for the boost. Hidden while the gauge shows.",
                () => driftLamp.On, on => Save("DriftLamp", "Enabled", driftLamp.On = on));
        }

        void AddDebugItems(DriftMenu m)
        {
            m.AddAction(() => telemetry.IsLogging ? "Stop log" : "Start log", "Records the player's car to a CSV file each frame.", ToggleLog, false);
            m.AddAction(() => "Mark maneuver", "Starts the next maneuver in the log, with a label.", Mark, true);
            m.AddAction(() => "Dump handling", "Writes the current car's handling memory to a file.", Dump, false);
            m.AddAction(() => "Edit handling", "Changes handling fields of the current car.", Edit, true);
            m.AddAction(() => "Fill nitro", "Fills the current vehicle's nitro tank.", nitro.Fill, false);
            m.AddAction(() => "Drift effects test", "Drift effect settings to try while driving, until the settings are reloaded.", () => testMenu.Visible = true, true);
            m.AddAction(() => TrailTrace.On ? "Stop light trail trace" : "Start light trail trace", "Records the light trails and replay moves to a file each frame.", ToggleTrailTrace, false);
            m.AddAction(() => CameraTrace.On ? "Stop camera trace" : "Start camera trace", "Records Car Camera's outside shots to a CSV file each frame.", ToggleCameraTrace, false);
            m.AddAction(() => CameraStopTrace.On ? "Stop camera stop trace" : "Start camera stop trace", "Records what turns Car Camera off to a CSV file.", ToggleCameraStopTrace, false);
            m.AddAction(() => CameraSwitchTrace.On ? "Stop camera switch trace" : "Start camera switch trace",
                "Records the camera, screen effects, and timecycle modifiers to a CSV file each frame.", ToggleCameraSwitchTrace, false);
            m.AddChoice("Test FOV", "Dash cam and rear bumper cam's field of view, deg. Not saved.", TestFovs.Select(Choice).ToArray(),
                () => Math.Max(0, Array.IndexOf(TestFovs, carCamera.TestFov)), i => carCamera.TestFov = TestFovs[i]);
            m.AddChoice("Test near clip", "Dash cam and rear bumper cam's near clip, m. Not saved.", TestNearClips.Select(Choice).ToArray(),
                () => Math.Max(0, Array.IndexOf(TestNearClips, carCamera.TestNearClip)), i => carCamera.TestNearClip = TestNearClips[i]);
            m.AddChoice("Test tilt", "Dash cam and rear bumper cam's tilt, deg; up is positive. Not saved.", TestTilts.Select(TiltChoice).ToArray(),
                () => Math.Max(0, Array.IndexOf(TestTilts, carCamera.TestTilt)), i => carCamera.TestTilt = TestTilts[i]);
            m.AddAction(() => "Dash cam height", "Shows the dash cam's height in the current car.", ShowDashMount, false);
            m.AddAction(() => "Door cam place", "Shows where the door cam is on the current car.", ShowDoorMount, false);
            m.AddAction(() => "Wiper state", "Shows the wipers' mode, speed factor, stroke time, and place in their sweep.",
                () => Notify(shaderBridge.WiperReport()), false);
            m.AddAction(() => "Headlight state", "Shows the headlight setting, and the lights as the game reports them.",
                () => Notify(headlights.Report(PlayerCar())), false);
            m.AddAction(() => "Police bump state", "Shows whether police bump fix is active, and the game code it found.",
                () => Notify("police bump fix " + policeBumpFix.Report()), false);
            AddRenderTestItems(m.AddMenu("Render test", "Tests for the dash cam's effects. Not saved."));
            AddAuraTestItems(m.AddMenu("Aura test", "Tests for drawing the aura. Not saved."));
            AddBackfireTestItems(m.AddMenu("Backfire test", "Tests for exhaust flames and their sounds. Not saved."));
            AddWeightTestItems(m.AddMenu("Weight test", "Tests for the Heavy preset and Realistic power. Not saved."));
            AddDriftBoostTestItems(m.AddMenu("Drift boost test", "Tests for drift boost. Not saved."));
            m.AddAction(() => "Gearbox state", "Shows whether manual transmission's hold on the game's gearbox is active, and the game code it found.",
                () => Notify(manual.Report()), false);
            m.AddAction(() => "Dump game code", "Writes the game executable's memory to a file.", DumpGameCode, false);
            m.AddAction(() => "Survey vanilla handling", "Writes every vanilla vehicle's class, size, and handling to a file. Run on foot.", Survey, false);
        }

        void AddRenderTestItems(DriftMenu m)
        {
            m.AddToggle("Test bridge", "Shows the values the ReShade shader reads, as bars: green when exact.", () => renderTest.Bridge, on => renderTest.Bridge = on);
            m.AddToggle("Test drop", "A large drop in the middle of the screen, drawn by the shader.", () => renderTest.Drop, on => renderTest.Drop = on);
            m.AddToggle("Test HUD mask", "Shows what the shader takes as the HUD, in white.", () => renderTest.HudMask, on => renderTest.HudMask = on);
            m.AddChoice("Test marker", "ReShade's effects run before the HUD, by the ReShade add-on. Auto: with ReShade effects on.", Enum.GetNames(typeof(MarkerTest)),
                () => (int)shaderBridge.MarkerTest, i => shaderBridge.MarkerTest = (MarkerTest)i);
            m.AddAction(() => "Marker state", "Shows whether the ReShade add-on is found, and where effects run.", () => Notify(shaderBridge.MarkerReport()), false);
            m.AddAction(() => "Trace ReShade frame", "Enhanced: writes a few frames' drawing to a file, for finding problems with effects before the HUD.",
                () => Notify(shaderBridge.TraceMarker() ? "wrote DriftPhysicsV-trace.txt" : "ReShade add-on not found"), false);
            m.AddChoice("Test fisheye", "Curves the screen to a fisheye with this horizontal field of view, deg.", TestFisheyes.Select(Choice).ToArray(),
                () => Math.Max(0, Array.IndexOf(TestFisheyes, renderTest.Fisheye)), i => renderTest.Fisheye = TestFisheyes[i]);
            m.AddChoice("Test rain", "Rain on the glass at this level, in place of the weather's, in every view.", TestRains.Select(r => r < 0f ? "Off" : r.ToString("0.##", CultureInfo.InvariantCulture)).ToArray(),
                () => Math.Max(0, Array.IndexOf(TestRains, renderTest.Rain)), i => renderTest.Rain = TestRains[i]);
            m.AddChoice("Test rain on screen", "Rain on the screen at this level, in place of the weather's, in every view in a car.",
                TestRains.Select(r => r < 0f ? "Off" : r.ToString("0.##", CultureInfo.InvariantCulture)).ToArray(),
                () => Math.Max(0, Array.IndexOf(TestRains, renderTest.ScreenRain)), i => renderTest.ScreenRain = TestRains[i]);
            m.AddChoice("Test modifier", "Timecycle modifier from the INI's TestModifiers.", () => new[] { "Off" }.Concat(renderTest.Modifiers).ToArray(),
                () => renderTest.Modifier + 1, i => renderTest.Modifier = i - 1);
            m.AddChoice("Modifier strength", "Test modifier's strength.", TestStrengths.Select(Choice).ToArray(),
                () => Math.Max(0, Array.IndexOf(TestStrengths, renderTest.ModifierStrength)), i => renderTest.ModifierStrength = TestStrengths[i]);
            m.AddToggle("Test flares", "Light coronas and flares off, by the INI's TestFlaresModifier.", () => renderTest.Flares, on => renderTest.Flares = on);
            m.AddAction(() => "Show modifiers", "Shows the game's timecycle modifier and extra modifier, by index.", () => Notify(renderTest.Report()), false);
            m.AddChoice("Test motion blur", "Car Camera's motion blur.", TestBlurs.Select(BlurChoice).ToArray(),
                () => Math.Max(0, Array.IndexOf(TestBlurs, carCamera.TestMotionBlur)), i => carCamera.TestMotionBlur = TestBlurs[i]);
            m.AddToggle("Test taillight glow", "A red light behind the car, from the INI's TestGlow keys.", () => renderTest.Glow, on => renderTest.Glow = on);
        }

        /// <summary>
        /// 2-step on the player's car, after manual transmission's writes: the handbrake holds it, both pedals are taken from
        /// the game, which would do a burnout, and its revs are written. During a replay, by the take's pedals.
        /// </summary>
        void UpdateTwoStep(bool hasCar)
        {
            Vehicle own = hasCar ? PlayerCar() : null;
            bool can = own != null && !replay.LayersOnly && !replay.Scrubbing && own.IsEngineRunning && !state.InAir && !(manual.On && manual.Gear == 0);
            bool hold = twoStep.Update(can, own == null ? 0f : state.Speed, state.ThrottleInput, state.BrakeInput, Game.LastFrameTime);
            if (!hold || own != launchCar)
            {
                ReleaseLaunch();
            }
            if (!hold)
            {
                return;
            }
            launchCar = own;
            Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, (int)Control.VehicleAccelerate, true);
            Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, (int)Control.VehicleBrake, true);
            Function.Call(Hash.SET_VEHICLE_HANDBRAKE, own, true);
            own.CurrentRPM = twoStep.Rpm;
        }

        void ReleaseLaunch()
        {
            if (launchCar != null && launchCar.Exists())
            {
                Function.Call(Hash.SET_VEHICLE_HANDBRAKE, launchCar, false);
            }
            launchCar = null;
        }

        /// <summary>
        /// Backfire on the player's car: its shots, with their flames and sounds; nitro's drawn flame; and the tests. Before
        /// DriftFX, whose smoke can cover them.
        /// </summary>
        void UpdateBackfire(bool hasCar)
        {
            // Flames stand still in a paused replay.
            float dt = replay.Paused ? 0f : Game.LastFrameTime;
            Vehicle own = hasCar ? PlayerCar() : null;
            bool live = own != null && !replay.LayersOnly && !replay.Scrubbing;
            if (!live || own.Handle != backfireCar)
            {
                backfireTrigger.Reset();
                backfireCar = live ? own.Handle : 0;
            }
            backfireFx.HideGamePops(backfireTrigger.Mode != BackfireMode.Off ? own : null);
            backfireFx.DriftFxColor = driftFx.PaletteColor(driftFx.PaletteIndex);
            if (live)
            {
                testSteps = Math.Max(0f, testSteps - dt);
                var input = new BackfireInput
                {
                    Rpm = state.Rpm,
                    Throttle = state.ThrottleInput,
                    Brake = state.BrakeInput,
                    Gear = state.Gear,
                    Speed = state.Speed,
                    Cutting = manual.Cutting,
                    Held = twoStep.Holding || testSteps > 0f,
                };
                foreach (BackfireShot shot in backfireTrigger.Update(dt, input))
                {
                    backfireFx.Fire(shot);
                }
            }
            offsetFlame = Math.Max(0f, offsetFlame - dt);
            bool nitroFlame = testNitroFlame || offsetFlame > 0f || (nitro.Firing && nitroFx.Flames && nitroFx.DrawnFlames);
            backfireFx.Update(own ?? nitro.Vehicle, nitroFlame, dt);
            nitroFx.DrawnMissing = backfireFx.Missing;
        }

        static string Centimeters(float m) => Math.Abs(m) < 100f ? $"{m * 100f:F0} cm" : "?";

        void ShowBackfireReadout()
        {
            if (backfireReadout)
            {
                backfireText.Draw($"backfire {backfireTrigger.Mode}   revs {state.Rpm:F2}   throttle {state.ThrottleInput:F2}   brake {state.BrakeInput:F2}   gear {state.Gear}"
                    + $"~n~2-step {(twoStep.Holding ? "holding" : "off")}   antilag {(backfireTrigger.Banging ? "banging" : "off")}   limiter {(manual.Cutting ? "cutting" : "off")}"
                    + $"~n~{backfireFx.Exhausts} exhausts   {backfireFx.Triangles} triangles{(backfireFx.Inside ? ", camera inside" : "")}   tone {backfireFx.Tone}"
                    + $"~n~pipe {Centimeters(backfireFx.PipeHeight)} and flame {Centimeters(backfireFx.LowestJet)} over the road~n~{DriftFx.FrameTriangles}");
            }
        }

        /// <summary>
        /// The aura on the player's car, or on their last car while they stand within reach of it, by its triggers; or
        /// the test's, at full level on the car the camera shows. Before the replay cars', which tail it.
        /// </summary>
        void UpdateAura(bool hasCar)
        {
            float dt = Game.LastFrameTime;
            bool drifting = hasCar && driftDetector.Active;
            replay.PlayerDrifting = drifting;
            replay.TailGap = auraTrigger.TailGap;
            Vehicle own = hasCar ? state.Vehicle : NearLastCar();
            float tail = replay.TailLevel(own, drifting);
            float chase = NearbyCars(hasCar ? own : null, out float chasePull);
            // No parked trigger while the player's car waits frozen for the replay cars. Playing a take, it's parked by the
            // take's speed, so a paused replay isn't parked.
            bool near = own != null && !replay.LayersOnly;
            float speed = own == null ? 0f : replay.TakeSpeed ?? own.Speed;
            float level = auraTrigger.Update(dt, own != null, drifting, hasCar && nitro.Firing, speed, near, tail, chase, chasePull, driftBoost.Player.Left);
            if ((auraFx.On || auraTrigger.Always) && auraFx.Readout && !auraFx.Test)
            {
                string layers = replay.LayerAuraReadout();
                auraFx.Info = $"combo {auraTrigger.ComboLevel:F2}   boost {auraTrigger.BoostLevel:F2}   parked {auraTrigger.ParkedLevel:F0}   tandem {auraTrigger.TailLevel:F2}   chase {auraTrigger.ChaseLevel:F2}   pass {auraTrigger.PassLevel:F0}   chain {auraTrigger.ChainLevel:F2}"
                    + (layers != null ? "~n~" + layers : "");
            }
            else
            {
                auraFx.Info = null;
            }
            if (auraFx.Test)
            {
                auraFx.Update(carCamera.Subject ?? state.Vehicle, 1f, dt);
            }
            else
            {
                auraFx.Update(own, auraFx.On || auraTrigger.Always ? level : 0f, dt, auraTrigger.QuickFall);
            }
        }

        /// <summary>
        /// Chase's level, with its lead's pull, and passes for the player's car, own, by Replay.NearbyCars: any car but a
        /// replay car; any car while it plays a take, as replay cars. own can be null.
        /// </summary>
        float NearbyCars(Vehicle own, out float pull) => Replay.NearbyCars(own, auraTrigger, replay.TakeSpeed.HasValue ? null : (Func<Vehicle, bool>)replay.IsReplayCar,
            auraFx.On && auraTrigger.Chase, auraFx.On && auraTrigger.Pass, out pull);

        /// <summary>The player's last car, while the player stands within the aura's reach of it; else null.</summary>
        Vehicle NearLastCar()
        {
            Ped player = Game.Player.Character;
            if (player.IsDead)
            {
                return null;
            }
            Vehicle last = Function.Call<Vehicle>(Hash.GET_PLAYERS_LAST_VEHICLE);
            return last != null && last.Exists() && !last.IsDead && last.Position.DistanceTo(player.Position) <= auraTrigger.Reach ? last : null;
        }

        void AddBackfireTestItems(DriftMenu m)
        {
            m.AddAction(() => "Pop", "One of Normal's pops.", () => TestShot(BackfireKind.Pop, 1), false);
            for (int i = 1; i <= BackfireShot.Bursts; i++)
            {
                int bangs = i;
                m.AddAction(() => "Burst of " + bangs, "One of Antilag's bursts.", () => TestShot(BackfireKind.Burst, bangs), false);
            }
            m.AddAction(() => "2-step shots", "2-step's shots for 2 s, with the car free.", () => testSteps = 2f, false);
            m.AddToggle("Test nitro flame", "The DriftFX nitro flame, without nitro.", () => testNitroFlame, on =>
            {
                backfireFx.Retry();
                testNitroFlame = on;
            });
            m.AddToggle("Readout", "What the backfire's triggers read, and its triangles, at the top of the screen.", () => backfireReadout, on => backfireReadout = on);
        }

        void TestShot(BackfireKind kind, int number)
        {
            backfireFx.Retry();
            backfireFx.Fire(new BackfireShot { Kind = kind, Number = number, Level = 0.9f });
        }

        void AddAuraTestItems(DriftMenu m)
        {
            m.AddToggle("Test aura", "The aura at full level on the car the camera shows.", () => auraFx.Test, on =>
            {
                auraFx.Retry();
                auraFx.Test = on;
            });
            m.AddToggle("Core pass", "A lighter glow near the car, over the sheets.", () => auraFx.Core, on => auraFx.Core = on);
            m.AddToggle("Readout", "The aura's measurements and trigger levels at the top of the screen.", () => auraFx.Readout, on => auraFx.Readout = on);
        }

        void AddWeightTestItems(DriftMenu m)
        {
            m.AddChoice("Test brake force", "Limit on the car's brake force, for every car with its handling, in place of the preset's.", TestBrakes.Select(BlurChoice).ToArray(),
                () => Math.Max(0, Array.IndexOf(TestBrakes, weight.TestBrake)), i => weight.TestBrake = TestBrakes[i]);
            m.AddChoice("Test clutch", "Factor on the car's clutch change rates, for every car with its handling, in place of the preset's.", TestClutches.Select(BlurChoice).ToArray(),
                () => Math.Max(0, Array.IndexOf(TestClutches, weight.TestClutch)), i => weight.TestClutch = TestClutches[i]);
            m.AddChoice("Test turbo", "The game's turbo boost, held at this value.", TestTurbos.Select(BlurChoice).ToArray(),
                () => Math.Max(0, Array.IndexOf(TestTurbos, weight.TestTurbo)), i => weight.TestTurbo = TestTurbos[i]);
        }

        void AddDriftBoostTestItems(DriftMenu m)
        {
            m.AddChoice("Test torque", "Torque added after a full drift, in place of the car's setting.", TestBoostTorques.Select(BlurChoice).ToArray(),
                () => Math.Max(0, Array.IndexOf(TestBoostTorques, driftBoost.TestTorque)), i => driftBoost.TestTorque = TestBoostTorques[i]);
            m.AddChoice("Test pull", "Pull toward the nose while the car straightens, m/s2, in place of the car's setting.", TestPulls.Select(BlurChoice).ToArray(),
                () => Math.Max(0, Array.IndexOf(TestPulls, driftBoost.TestPull)), i => driftBoost.TestPull = TestPulls[i]);
        }

        /// <summary>The player's vehicle while they drive it; else null.</summary>
        static Vehicle PlayerCar()
        {
            Vehicle v = Game.Player.Character.CurrentVehicle;
            return v != null && v.Driver == Game.Player.Character ? v : null;
        }

        void DumpGameCode()
        {
            string dir = Path.Combine(dataDir, "dumps");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, $"game-{Game.FileVersion}-{Memory.ModuleBase:X}.bin");
            Memory.DumpModule(path);
            Notify("game code dumped to ~y~" + Relative(path));
        }

        /// <summary>Weight tests' values; NaN is off.</summary>
        static readonly float[] TestBrakes = { float.NaN, 0.1f, 0.12f, 0.15f, 0.18f, 0.2f, 0.25f };
        static readonly float[] TestClutches = { float.NaN, 0.25f, 0.5f, 0.75f };
        static readonly float[] TestTurbos = { float.NaN, -1f, 0f, 0.5f, 1f };
        /// <summary>Drift boost tests' values; NaN is off.</summary>
        static readonly float[] TestBoostTorques = { float.NaN, 0f, 0.5f, 1f, 1.5f };
        static readonly float[] TestPulls = { float.NaN, 0f, 5f, 10f };

        /// <summary>LookChoice's names in the menu.</summary>
        static readonly string[] LookNames = { "Off", "Palm City (Auto)", "Palm City (Clear day)", "Palm City (Rainy day)", "Palm City (Night)" };
        static readonly float[] TestFisheyes = { 0f, 100f, 105f, 110f, 115f, 120f };
        static readonly float[] TestRains = { -1f, 0f, 0.25f, 0.5f, 1f };
        static readonly float[] TestStrengths = { 0.1f, 0.25f, 0.5f, 0.75f, 1f };
        /// <summary>Test motion blur's values; NaN is off.</summary>
        static readonly float[] TestBlurs = { float.NaN, 0f, 0.25f, 0.5f, 0.75f, 1f };

        static string BlurChoice(float value) => float.IsNaN(value) ? "Off" : value.ToString("0.##", CultureInfo.InvariantCulture);

        /// <summary>Debug tests' values; 0 is off.</summary>
        static readonly float[] TestFovs = { 0f, 60f, 65f, 70f, 75f, 80f, 85f, 90f, 95f, 100f };
        static readonly float[] TestNearClips = { 0f, 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.8f, 1f, 1.25f, 1.5f, 2f };
        /// <summary>Test tilt's values; NaN is off.</summary>
        static readonly float[] TestTilts = { float.NaN, -6f, -4f, -2f, 0f, 2f, 4f, 6f, 8f };

        static string Choice(float value) => value > 0f ? value.ToString("0.##", CultureInfo.InvariantCulture) : "Off";

        static string TiltChoice(float value) => float.IsNaN(value) ? "Off" : value.ToString("+0;-0;0", CultureInfo.InvariantCulture);

        void AddPhysicsItems(DriftMenu m)
        {
            m.AddChoice("Preset", "Heavy: gentler brakes and slower shifts, for every car with your car's handling.", Enum.GetNames(typeof(WeightPreset)),
                () => (int)weight.Preset, i => Save("Weight", "Preset", (weight.Preset = (WeightPreset)i).ToString()));
            m.AddChoice("Power", "Realistic: engines pull by revs, and turbos build boost.", new[] { "Normal", "Realistic" },
                () => realisticPower.On ? 1 : 0, i => Save("Power", "Realistic", realisticPower.On = i == 1));
            m.AddToggle("Drift boost", "Extra torque for a moment after a drift, and a quicker exit, with the throttle held. In Drift and Adaptive modes.",
                () => driftBoost.On, on => Save("DriftBoost", "Enabled", driftBoost.On = on));
            m.AddToggle("Slide power", "Extra engine torque while sliding.", () => slidePower.On, SetSlidePower);
            m.AddToggle("Yaw assist", "Rotation damping and alignment toward the front wheels.", () => yawAssist.On, SetYawAssist);
            m.AddToggle("Steering assist", "Steering lock against speed, and countersteer lock.", () => steeringAssist.On, SetSteeringAssist);
            m.AddToggle("Edge of grip", "With grip settings, the rear steps out at the cornering limit, held below a drift.", () => stabilityAssist.EdgeOn, SetEdge);
            m.AddToggle("Air control limit", "Limits rotating the car in the air.", () => airControl.On, SetAirControl);
            m.AddToggle("Police bump fix", "Police bumping your car doesn't turn its front wheels.", () => policeBumpFix.On && !policeBumpFix.Unsupported, SetPoliceBumpFix);
        }

        void AddNitroItems(DriftMenu m)
        {
            m.AddToggle("Nitro", "Nitro on the Nitro key. Recharges from drifting, air time, and near misses with traffic.", () => nitro.On, SetNitro);
            var charges = new string[Nitro.MaxCharges + 1];
            for (int i = 0; i < charges.Length; i++)
            {
                charges[i] = i == 0 ? "Off" : i.ToString(CultureInfo.InvariantCulture);
            }
            m.AddChoice("Charges",
                "Off: nitro fires while the key is held. 1 to 4: the tank is split into charges, and each press fires one whole charge.",
                charges, () => nitro.Charges, i => Save("Nitro", "Charges", (nitro.Charges = i).ToString(CultureInfo.InvariantCulture)));
            m.AddChoice("Flames", "Game: the game's exhaust flames. DriftFX: a drawn flame with sparks.", new[] { "Off", "Game", "DriftFX" },
                () => !nitroFx.Flames ? 0 : nitroFx.DrawnFlames ? 2 : 1, SetNitroFlames);
            m.AddToggle("Screen effect", "A screen effect while nitro fires.", () => nitroFx.ScreenEffects, SetScreenEffects);
            m.AddToggle("Nitro bar", "A small bar with the nitro level, when the gauge doesn't show.", () => nitroFx.Bar, on => Save("Nitro", "Bar", nitroFx.Bar = on));
        }

        void AddCarCameraItems(DriftMenu m)
        {
            m.AddToggle("Car Camera", "Replaces the game's cinematic camera with custom camera views.", () => carCamera.On, SetCarCamera);
            CarShot[] shots = carCamera.Shots.ToArray();
            m.AddChoice("Shot", "The camera view in use. The look-behind button, C or the right stick, switches to the next one.",
                Array.ConvertAll(shots, s => CarCamera.ShotNames[(int)s]), () => Array.IndexOf(shots, carCamera.Shot), i => carCamera.SetShot(shots[i], true));
            m.AddChoice("Lens", "Field of view for every shot.",
                Enum.GetNames(typeof(CameraLens)), () => (int)carCamera.Lens, i => Save("CarCamera", "Lens", (carCamera.Lens = (CameraLens)i).ToString()));
            var huds = new[] { "Hidden", "Overlay only", "Shown" };
            m.AddChoice("HUD", "What shows on screen while the camera is on. Overlay only hides the game's HUD and radar but keeps DriftPhysicsV's overlay.",
                huds, () => (int)carCamera.Hud, i => Save("CarCamera", "Hud", (carCamera.Hud = (CarCameraHud)i).ToString()));
            m.AddToggle("Stay on", "Turns the camera back on after the game turns it off, such as for a cutscene or a new car. Only its button turns it off.",
                () => carCamera.StayOn, on => Save("CarCamera", "StayOn", carCamera.StayOn = on));
            m.AddToggle("Shot names", "Shows the shot's name when it changes, and the replay time while paused or scrubbing.",
                () => carCamera.ShotNamesShown, on => Save("CarCamera", "ShotNames", carCamera.ShotNamesShown = on));
            DriftMenu shotMenu = m.AddMenu("Shot settings", "Options for the Locked, Side, Orbit, drone, dash cam, and door cam shots.");
            shotMenu.AddChoice("Locked tilt", "How the Locked shot follows the car's tilt. Level keeps the horizon level, Fixed tilts with the car, and Damped follows it smoothly.",
                Enum.GetNames(typeof(LockedTilt)), () => (int)carCamera.Tilt, i => Save("CarCamera", "LockedTilt", (carCamera.Tilt = (LockedTilt)i).ToString()));
            shotMenu.AddChoice("Side", "Which side of the car the Side shot shows.", Enum.GetNames(typeof(ShotSide)), () => (int)carCamera.Side,
                i => Save("CarCamera", "Side", (carCamera.Side = (ShotSide)i).ToString()));
            shotMenu.AddChoice("Orbit direction", "Which way the Orbit shot circles the car, seen from above.",
                new[] { "Counterclockwise", "Clockwise" }, () => carCamera.OrbitSpeed < 0f ? 1 : 0, i =>
                {
                    float speed = Math.Abs(carCamera.OrbitSpeed);
                    carCamera.OrbitSpeed = i == 1 ? -speed : speed;
                    Save("CarCamera", "OrbitSpeed", carCamera.OrbitSpeed.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture));
                });
            shotMenu.AddChoice("Drone control", "How the drone responds to the stick. Flying works like a flight game. Camera works like the other shots.",
                new[] { "Flying", "Camera" }, () => carCamera.DroneFly ? 0 : 1, i => Save("CarCamera", "DroneControl", (carCamera.DroneFly = i == 0) ? "Flying" : "Camera"));
            var flyingStyles = new[] { DroneStyle.Locked, DroneStyle.Partial, DroneStyle.Height };
            var cameraStyles = new[] { DroneStyle.Orbit, DroneStyle.Gimbal, DroneStyle.Height };
            shotMenu.AddChoice("Drone style", "How the drone moves. With Flying, Locked keeps the car in the center and Partial lets it move in the frame. With Camera, Orbit circles the car and Gimbal tilts the view. Height raises and lowers the drone.",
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
            shotMenu.AddChoice("Door cam side", "Which door the door cam is on.", Enum.GetNames(typeof(DoorSide)), () => (int)carCamera.DoorSide,
                i => Save("DoorCam", "Side", (carCamera.DoorSide = (DoorSide)i).ToString()));
            shotMenu.AddChoice("Dash cam motion", "How the dash cam, rear bumper cam, and door cam move. Spring follows the car's tilt smoothly. Road and Track are fixed to the car and vibrate with the road; Track shakes more.",
                Enum.GetNames(typeof(DashMotion)), () => (int)carCamera.DashMotion, i => Save("DashCam", "Motion", (carCamera.DashMotion = (DashMotion)i).ToString()));
            shotMenu.AddChoice("Night look", "The dash cam's night: darker surroundings, with lights kept bright. Needs DriftPhysicsV's dlcpack.",
                Enum.GetNames(typeof(NightLookChoice)), () => (int)nightLook.Look.Look, i =>
                {
                    nightLook.Retry();
                    Save("DashCam", "NightLook", (nightLook.Look.Look = (NightLookChoice)i).ToString());
                });
            shotMenu.AddChoice("Stamp", "Speed, label, and date and time along the bottom, as on a real dashcam. Exported writes them to CSV and SRT files.",
                new[] { "Off", "Burned in", "Exported", "Both" }, () => (int)stamp.Mode, i => Save("Stamp", "Stamp", (stamp.Mode = (StampMode)i).ToString()));
            shotMenu.AddChoice("Stamp style", "Text over the picture, or on a solid strip. Without the ReShade add-on, the fisheye always uses the strip.",
                new[] { "Text", "Strip" }, () => (int)stamp.Style, i => Save("Stamp", "Style", (stamp.Style = (StampStyle)i).ToString()));
            shotMenu.AddChoice("Coronas", "Glow around lights in the dash cam, if Lights > Coronas doesn't hide it in every view. Off: none on near lights. All off: distant lights hidden too. Needs DriftPhysicsV's dlcpack.",
                new[] { "Normal", "Off", "All off" }, () => (int)nightLook.Look.Coronas, i =>
                {
                    nightLook.Retry();
                    Save("DashCam", "Coronas", (nightLook.Look.Coronas = (CoronaChoice)i).ToString());
                });
            m.AddToggle("D-pad distance", "On a gamepad, d-pad up and down move the camera closer or farther, instead of opening the phone or character wheel.",
                () => carCamera.PadDistance, on => Save("CarCamera", "PadDistance", carCamera.PadDistance = on));
            m.AddToggle("Block game recording", "Turns off the Rockstar Editor's recording and action replay, and their prompts, for recording with other software.",
                () => carCamera.BlockGameRecording, on => Save("CarCamera", "BlockGameRecording", carCamera.BlockGameRecording = on));
            m.AddChoice("Car", "Which car the camera follows in a replay with replay cars. Gamepad: LB." + KeyHint(config.CameraNextCarKey),
                replay.CameraCarNames, () => replay.CameraCar, replay.SetCameraCar);
        }

        void AddReShadeItems(DriftMenu m)
        {
            m.AddToggle("ReShade effects", "Turns on the effects here, and overexposed taillights and glare at night on the dash cam. Needs ReShade with DriftPhysicsV.fx.",
                () => shaderBridge.On, on => Save("DashCam", "ReShade", shaderBridge.On = on));
            ScreenLook look = shaderBridge.Look;
            m.AddChoice("Look", "Changes the colors in the game's own views. Auto follows the hour and the weather.",
                LookNames, () => (int)look.Look, i => SetLook((LookChoice)i));
            m.AddChoice("Car Camera look", "The look in Car Camera, aside from the dash cam. Same: as in the game's own views.",
                new[] { "Same" }.Concat(LookNames).ToArray(), () => (int)look.CarCameraLook,
                i => Save("Look", "CarCameraLook", (look.CarCameraLook = (CarCameraLook)i).ToString()));
            var strengths = new[] { 0.25f, 0.5f, 0.75f, 1f };
            m.AddChoice("Look strength", "How far the look changes the game's colors.", Array.ConvertAll(strengths, s => s * 100f + "%"),
                () => Array.IndexOf(strengths, look.Strength), i => Save("Look", "Strength", (look.Strength = strengths[i]).ToString("0.0#", CultureInfo.InvariantCulture)));
            m.AddToggle("Faded blacks", "Blacks turn dark grey, as in a washed-out recording.", () => look.FadedBlacks, on => Save("Look", "FadedBlacks", look.FadedBlacks = on));
            m.AddChoice("Rain on screen", "Small drops that fade, when it rains and you're in a car. None in first person or on the dash cam.",
                new[] { "Off", "Normal views", "Car Camera", "Both" }, () => (int)look.Rain, i => Save("Look", "ScreenRain", (look.Rain = (ScreenRainViews)i).ToString()));
            DriftMenu dash = m.AddMenu("Dash cam", "The dash cam's lens, rain on its glass, and wipers.");
            dash.AddChoice("Lens", "Fisheye curves the picture as a real dashcam's, and without the ReShade add-on, hides the overlay.",
                Enum.GetNames(typeof(DashLens)), () => (int)shaderBridge.Lens, i => Save("DashCam", "Lens", (shaderBridge.Lens = (DashLens)i).ToString()));
            dash.AddToggle("Rain on glass", "Drops on the glass when it rains.",
                () => shaderBridge.RainOn, on => Save("DashCam", "Rain", shaderBridge.RainOn = on));
            dash.AddChoice("Glass", "Repellent: water beads and blows off at speed. Plain: water stays until the wipers clear it.",
                Enum.GetNames(typeof(DashGlass)), () => (int)shaderBridge.Glass, i => Save("DashCam", "Glass", (shaderBridge.Glass = (DashGlass)i).ToString()));
            dash.AddChoice("Wipers", "Wipers, with rain on glass. Auto sets their speed from the rain and your speed.",
                Enum.GetNames(typeof(WiperSetting)), () => (int)shaderBridge.Wipers, i => SetWipers((WiperSetting)i));
            dash.AddChoice("Wiper side", "Which way the wipers sweep. Auto: mirrored for a car with its driver on the right.",
                Enum.GetNames(typeof(WiperSide)), () => (int)shaderBridge.WiperSide,
                i => Save("DashCam", "WiperSide", (shaderBridge.WiperSide = (WiperSide)i).ToString()));
        }

        void AddLightItems(DriftMenu m)
        {
            m.AddChoice("Trails while braking", "Always, only at night, or never.", Enum.GetNames(typeof(BrakeTrails)),
                () => (int)driftFx.Trails.Brake, i => Save("LightTrails", "Brake", (driftFx.Trails.Brake = (BrakeTrails)i).ToString()));
            var brightness = new[] { 0.5f, 1f, 1.5f, 2f };
            m.AddChoice("Trail brightness", "Of all trails; also twice as bright by day.", Array.ConvertAll(brightness, b => b * 100f + "%"),
                () => Array.IndexOf(brightness, driftFx.Trails.Brightness), i => Save("LightTrails", "Brightness", (driftFx.Trails.Brightness = brightness[i]).ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture)));
            m.AddToggle("Handbrake trails", "Trails while the handbrake is held, day and night.", () => driftFx.Trails.Handbrake,
                on => Save("LightTrails", "Handbrake", driftFx.Trails.Handbrake = on));
            m.AddToggle("Trails at speed", "Faint trails above 72 km/h while the lights are on, also when not braking.", () => driftFx.Trails.Faint, on => Save("LightTrails", "AtSpeed", driftFx.Trails.Faint = on));
            m.AddToggle("Trails on other cars", "Trails on traffic near the camera too.", () => npcTrails.Enabled, on => Save("LightTrails", "OtherCars", npcTrails.Enabled = on));
            m.AddToggle("Taillight glow", "Red light from the taillights on the road and bumper at night, brighter while braking.", () => driftFx.Glow.On,
                on => Save("LightTrails", "Glow", driftFx.Glow.On = on));
            m.AddChoice("Glow on", "Which cars get the taillight glow. Other cars: not the car the camera is on.", new[] { "All cars", "Other cars" },
                () => (int)driftFx.Glow.Cars, i => Save("LightTrails", "GlowCars", (driftFx.Glow.Cars = (GlowCars)i).ToString()));
            m.AddChoice("Coronas", "Glow around every light, such as taillights and street lights, in every view. Off: none on near lights. All off: distant lights hidden too. Needs DriftPhysicsV's dlcpack.",
                new[] { "Normal", "Off", "All off" }, () => (int)nightLook.Look.EveryViewCoronas, i =>
                {
                    nightLook.Retry();
                    Save("LightTrails", "Coronas", (nightLook.Look.EveryViewCoronas = (CoronaChoice)i).ToString());
                });
            m.AddToggle("Keep headlights", "Your headlight setting stays, day and night, in every car.", () => headlights.Keep, SetKeepHeadlights);
        }

        /// <summary>Light trails on traffic; not on the player's car or replay cars, which have their own.</summary>
        void UpdateNpcTrails()
        {
            ownCars.Clear();
            if (state.Vehicle != null)
            {
                ownCars.Add(state.Vehicle.Handle);
            }
            Vehicle current = Game.Player.Character.CurrentVehicle;
            if (current != null)
            {
                ownCars.Add(current.Handle);
            }
            foreach (ReplayLayer layer in replay.Layers)
            {
                Vehicle v = layer.Vehicle;
                if (v != null)
                {
                    ownCars.Add(v.Handle);
                }
            }
            npcTrails.Update(driftFx.Trails, driftFx.ShowTrails, ownCars, Game.LastFrameTime);
        }

        void AddDriftFxItems(DriftMenu m)
        {
            m.AddToggle("Drift effects", "Smoke, accents, wheel circles, and wings.", () => driftFx.On, SetDriftFx);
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
            AddAuraItems(m.AddMenu("Aura", "Light rising around the car on a nitro combo, while parked, in a tandem or a chase, and after a pass.", () => auraFx.On));
            AddBackfireItems(m.AddMenu("Backfire", "Exhaust flames and bangs, and 2-step.", () => backfireTrigger.Mode != BackfireMode.Off || twoStep.On));
        }

        void AddBackfireItems(DriftMenu m)
        {
            m.AddChoice("Mode", "Normal: pops on lifting off the throttle, on shifts, and at the rev limiter. Antilag: bursts of bangs off the throttle, or with brake and throttle, while moving.",
                Enum.GetNames(typeof(BackfireMode)), () => (int)backfireTrigger.Mode, i =>
                {
                    backfireTrigger.Mode = (BackfireMode)i;
                    PrepareBackfire();
                    Save("Backfire", "Mode", backfireTrigger.Mode.ToString());
                });
            m.AddToggle("2-step", "Hold brake and throttle while stopped to hold the car at launch revs. Release the brake to launch.", () => twoStep.On, on =>
            {
                twoStep.On = on;
                PrepareBackfire();
                Save("Backfire", "TwoStep", on);
            });
            m.AddChoice("Color", "The color of the exhaust flames.", Enum.GetNames(typeof(BackfireColor)),
                () => (int)backfireFx.ColorChoice, i => Save("Backfire", "Color", (backfireFx.ColorChoice = (BackfireColor)i).ToString()));
            m.AddChoice("Flame offset", "How far behind the exhaust pipes flames start, cm, saved for the current car.",
                FlameOffsets.Select(cm => cm.ToString("+0;-0;0", CultureInfo.InvariantCulture)).ToArray(), FlameOffsetIndex, SetFlameOffset);
            m.AddToggle("Merge flames", "One flame for exhaust tips close together, saved for the current car.", () => CarBackfire(out _)?.MergeFlames ?? false, SetMergeFlames);
            var volumes = new[] { 0f, 0.2f, 0.4f, 0.6f, 0.8f, 1f };
            m.AddChoice("Volume", "Volume of the bangs.", Array.ConvertAll(volumes, v => Math.Round(v * 100f) + "%"), () => Math.Max(0, Array.IndexOf(volumes, backfireFx.Volume)),
                i => Save("Backfire", "Volume", (backfireFx.Volume = volumes[i]).ToString("0.0#", CultureInfo.InvariantCulture)));
            m.AddChoice("Tone", "Sound of Antilag's and 2-step's bangs.", Enum.GetNames(typeof(BackfireTone)), () => (int)backfireFx.Tone, i =>
            {
                Save("Backfire", "Tone", (backfireFx.Tone = (BackfireTone)i).ToString());
                TestShot(BackfireKind.Burst, 2);
            });
            m.AddToggle("Lift-off", "Normal's pops on lifting off the throttle at high revs.", () => backfireTrigger.LiftOff, on => Save("Backfire", "LiftOff", backfireTrigger.LiftOff = on));
            m.AddToggle("Shifts", "Pops on shifts at high revs.", () => backfireTrigger.Shifts, on => Save("Backfire", "Shifts", backfireTrigger.Shifts = on));
            m.AddToggle("Rev limiter", "Pops at the rev limiter, with Manual transmission.", () => backfireTrigger.Limiter, on => Save("Backfire", "Limiter", backfireTrigger.Limiter = on));
        }

        /// <summary>Menu choices, cm.</summary>
        static readonly int[] FlameOffsets = { -30, -25, -20, -15, -12, -10, -9, -8, -7, -6, -5, -4, -3, -2, -1, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 15, 20, 25, 30 };

        /// <summary>The choice nearest to the current car's offset; 0 cm on foot.</summary>
        int FlameOffsetIndex()
        {
            float offset = (CarBackfire(out _)?.FlameOffset ?? 0f) * 100f;
            return Array.IndexOf(FlameOffsets, FlameOffsets.OrderBy(cm => Math.Abs(cm - offset)).First());
        }

        void SetFlameOffset(int i)
        {
            BackfireCarSettings settings = CarBackfire(out string name);
            if (settings == null)
            {
                return;
            }
            settings.FlameOffset = FlameOffsets[i] / 100f;
            Save("Handling." + name, "Backfire.FlameOffset", settings.FlameOffset.ToString("0.0#", CultureInfo.InvariantCulture));
            backfireFx.Retry();
            offsetFlame = 3f;
        }

        void SetMergeFlames(bool on)
        {
            BackfireCarSettings settings = CarBackfire(out string name);
            if (settings == null)
            {
                return;
            }
            settings.MergeFlames = on;
            Save("Handling." + name, "Backfire.MergeFlames", on);
            backfireFx.Retry();
            offsetFlame = 3f;
        }

        /// <summary>The current car's backfire settings, and its handling's name; null on foot.</summary>
        BackfireCarSettings CarBackfire(out string name)
        {
            Vehicle own = PlayerCar();
            name = null;
            return own == null ? null : backfireFx.SettingsOf(own, out name);
        }

        /// <summary>After backfire or 2-step is turned on: looks for the textures again, and loads the sounds.</summary>
        void PrepareBackfire()
        {
            backfireFx.Retry();
            LoadBackfireSounds();
        }

        void LoadBackfireSounds()
        {
            if (backfireTrigger.Mode != BackfireMode.Off || twoStep.On)
            {
                backfireFx.LoadSounds();
            }
        }

        void SetNitroFlames(int choice)
        {
            backfireFx.Retry();
            nitroFx.Flames = choice > 0;
            Save("Nitro", "Flames", nitroFx.Flames);
            if (nitroFx.Flames)
            {
                nitroFx.DrawnFlames = choice == 2;
                Save("Nitro", "FlameStyle", nitroFx.DrawnFlames ? "DriftFX" : "Game");
            }
        }

        void AddAuraItems(DriftMenu m)
        {
            m.AddToggle("Aura", "Light rising around the car on the triggers below.", () => auraFx.On, SetAura);
            m.AddChoice("Style", "Plasma: flows up like a liquid. Aurora: slowly rising glow with brushed strands. Cloud: a softer cloud, slower and steadier. Halo: silky rings that rise, widen, and fade.", Enum.GetNames(typeof(AuraStyle)),
                () => (int)auraFx.Style, i => Save("Aura", "Style", (auraFx.Style = (AuraStyle)i).ToString()));
            m.AddChoice("Color", "The aura's color.", Enum.GetNames(typeof(AuraColor)),
                () => (int)auraFx.ColorChoice, i => Save("Aura", "Color", (auraFx.ColorChoice = (AuraColor)i).ToString()));
            var strengths = new[] { 0.25f, 0.5f, 0.75f, 1f };
            m.AddChoice("Strength", "Opacity and light on the paint.", Array.ConvertAll(strengths, a => a * 100f + "%"),
                () => Math.Max(0, Array.IndexOf(strengths, auraFx.Strength)),
                i => Save("Aura", "Strength", (auraFx.Strength = strengths[i]).ToString("0.0#", CultureInfo.InvariantCulture)));
            m.AddChoice("Particles", "White specks that rise, or dark feathers that drift around the car.", Enum.GetNames(typeof(AuraParticles)),
                () => (int)auraFx.Particles, i => Save("Aura", "Particles", (auraFx.Particles = (AuraParticles)i).ToString()));
            m.AddChoice("Paint light", "Lights around the car: 1 above the roof, 2 at the sides, 3 at the sides and rear, 4 at the sides, front, and rear.",
                new[] { "Off", "1", "2", "3", "4" }, () => auraFx.Lights, i => Save("Aura", "PaintLights", (auraFx.Lights = i).ToString(CultureInfo.InvariantCulture)));
            m.AddToggle("Combo", "Nitro during a drift or just after it.", () => auraTrigger.Combo, on => Save("Aura", "Combo", auraTrigger.Combo = on));
            m.AddToggle("Drift boost", "A faint aura during drift boost, brighter and longer after longer drifts. Needs Drift boost on, in the Physics menu.",
                () => auraTrigger.Boost, on => Save("Aura", "DriftBoost", auraTrigger.Boost = on));
            m.AddToggle("Parked", "Now and then while parked, with the player in the car or near it.", () => auraTrigger.Parked, on => Save("Aura", "Parked", auraTrigger.Parked = on));
            m.AddToggle("Tandem", "Drifting close behind a drifting replay car.", () => auraTrigger.Tailing, on => Save("Aura", "Tandem", auraTrigger.Tailing = on));
            m.AddToggle("Chase", "Close behind any car, at high speed.", () => auraTrigger.Chase, on => Save("Aura", "Chase", auraTrigger.Chase = on));
            m.AddToggle("Passing", "A short burst after passing a car at high speed.", () => auraTrigger.Pass, on => Save("Aura", "Pass", auraTrigger.Pass = on));
            m.AddToggle("Drift chains", "Now and then after a long chain of drifts.", () => auraTrigger.Chains, on => Save("Aura", "DriftChains", auraTrigger.Chains = on));
            m.AddToggle("Always", "The aura at full strength, with Aura on or off, until switched off. Not saved.", () => auraTrigger.Always, on =>
            {
                auraFx.Retry();
                auraTrigger.Always = on;
            });
        }

        void SetAura(bool on)
        {
            auraFx.Retry();
            auraFx.On = on;
            Save("Aura", "Enabled", on);
            Notify("aura " + OnOff(on));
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

        void NextOverlay()
        {
            bool gauge = telemetry.GaugeTextures == GaugeTexturesState.Installed;
            SetOverlay(OverlayChoices.Next(gauge, config.Debug, telemetry.Overlay));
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

        void SetLook(LookChoice look) => Save("Look", "Look", (shaderBridge.Look.Look = look).ToString());

        void SetWipers(WiperSetting setting) => Save("DashCam", "Wipers", (shaderBridge.Wipers = setting).ToString());

        void SetKeepHeadlights(bool on)
        {
            headlights.Keep = on;
            if (on)
            {
                headlights.Take(PlayerCar());
            }
            SaveHeadlights();
        }

        void SaveHeadlights()
        {
            Save("Headlights", "Keep", headlights.Keep);
            Save("Headlights", "Setting", headlights.Setting.ToString());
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
            m.AddToggle("Buffer", "Always records the last " + replay.BufferLength.ToString("0", CultureInfo.InvariantCulture) + " s of driving, for instant replays.", () => replay.BufferOn, on =>
            {
                replay.SetBuffer(on);
                Save("Replay", "Buffer", on);
            });
            m.AddAction(() => "Instant replay", "Replays the last " + replay.InstantLength.ToString("0", CultureInfo.InvariantCulture) + " s of driving." + KeyHint(config.ReplayInstantKey),
                () => replay.Instant(state.Vehicle), true);
            m.AddAction(() => replay.Recording ? "Stop take" : "Record take", "Records your driving until you stop it. Replay cars drive alongside you." + KeyHint(config.ReplayTakeKey),
                replay.ToggleTake, true);
            m.AddAction(() => replay.Playing ? "Stop replay" : "Play take", "Plays the active take on your car." + KeyHint(config.ReplayPlayKey),
                () => replay.TogglePlay(state.Vehicle), true, () => replay.HasTake ? DriftMenu.Fit(replay.TakeName, 22) : "None");
            m.AddAction(() => "Save take", "Saves the active take to a file, with a name you type.",
                replay.SaveTake, true);
            m.AddList("Files", "Your newest " + ReplayFiles.Listed + " replay files. Choose one to make it the active take.",
                () =>
                {
                    replay.ReadFiles();
                    return replay.Files.Select(f =>
                    {
                        string alt = $"{f.Length:0.0} s  {f.Car}";
                        return new DriftMenu.ListEntry
                        {
                            Title = DriftMenu.Fit(f.Name, FileListWidth - alt.Length),
                            AltTitle = alt,
                            Description = $"Loads {f.Name} as the active take.",
                        };
                    }).ToList();
                },
                i => replay.LoadTake(replay.Files[i], state.Vehicle), "No replay files yet");
            m.AddAction(() => replay.LayersOnly ? "Stop replay" : "Play replay cars", "Plays only the replay cars, while your car stays where it is.",
                () => replay.TogglePlayLayers(state.Vehicle), true);
            m.AddBuiltMenu("Replay cars", "Choose takes and files to play alongside your car.", BuildLayerItems,
                () => $"{replay.Layers.Count}/{replay.MaxLayers}");
            m.AddBuiltMenu("Replay car settings", "Effects and colors of the replay cars, and how you record with them.", BuildLayerSettings);
            m.AddChoice("After", "Where your car ends up after a replay. Left: where the replay ended. Back: where it was before the replay.",
                Enum.GetNames(typeof(ReplayAfter)), () => (int)replay.After, i => Save("Replay", "After", (replay.After = (ReplayAfter)i).ToString()));
            m.AddChoice("Traffic", "Traffic and pedestrians during a replay. Cleared removes them, Parked keeps only parked cars, Thinned reduces them, and Normal leaves them as they are.",
                Enum.GetNames(typeof(ReplayTraffic)), () => (int)replay.Traffic, i => Save("Replay", "Traffic", (replay.Traffic = (ReplayTraffic)i).ToString()));
            var speeds = new[] { 1f, 0.5f, 0.25f };
            m.AddChoice("Slow motion", "Playback speed. The whole game slows down with it.", new[] { "1x", "0.5x", "0.25x" },
                () => Array.IndexOf(speeds, replay.SlowMotion), i => Save("Replay", "SlowMotion", (replay.SlowMotion = speeds[i]).ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture)));
            m.AddToggle("Keep driver in", "Stops the driver from flying through the windshield in a crash during a replay.", () => replay.KeepDriver,
                on => Save("Replay", "KeepDriver", replay.KeepDriver = on));
        }

        /// <summary>Characters that fit on a menu line: beside a list entry's text, and a checkbox or a submenu's arrows.</summary>
        const int FileListWidth = 38, CheckWidth = 32;

        /// <summary>A take's name with its car after it, the name cut to fit.</summary>
        static string CarTitle(string name, string car, int width)
        {
            car = car ?? "";
            return car.Length == 0 ? DriftMenu.Fit(name, width) : DriftMenu.Fit(name, Math.Max(8, width - car.Length - 2)) + "  " + car;
        }

        /// <summary>Replay cars: a checklist of the active take, earlier takes, and replay files.</summary>
        void BuildLayerItems(DriftMenu m)
        {
            int rows = 0;
            if (replay.HasTake)
            {
                m.AddToggle(CarTitle("Active take", replay.TakeCar, CheckWidth), $"Adds the active take as a replay car. {replay.TakeName}, {replay.TakeLength:0.0} s.",
                    () => replay.TakeIsLayer, on =>
                    {
                        replay.SetTakeLayer(on);
                        m.Rebuild();
                    });
                rows++;
            }
            replay.ReadFiles();
            // Earlier takes, and files no longer among the newest.
            foreach (ReplayLayer layer in replay.Layers)
            {
                if (replay.IsTake(layer) || (layer.File != null && replay.Files.Exists(f => string.Equals(f.Name, layer.File, StringComparison.OrdinalIgnoreCase))))
                {
                    continue;
                }
                ReplayLayer l = layer;
                m.AddToggle(CarTitle(l.Name, l.Look?.Name, CheckWidth), $"An earlier take: {l.Name}, {l.Length:0.0} s.", () => replay.Layers.Contains(l), on =>
                {
                    if (!on)
                    {
                        replay.RemoveLayer(replay.Layers.IndexOf(l));
                    }
                    m.Rebuild();
                });
                rows++;
            }
            foreach (ReplayFileInfo file in replay.Files)
            {
                ReplayFileInfo f = file;
                m.AddToggle(CarTitle(f.Name, f.Car, CheckWidth), $"Adds {f.Name} as a replay car. {f.Length:0.0} s.", () => replay.FileIsLayer(f), on =>
                {
                    replay.SetFileLayer(f, on);
                    m.Rebuild();
                });
                rows++;
            }
            if (rows == 0)
            {
                m.AddAction(() => "No takes yet", "Record a take to add one.", () => { }, false);
            }
            if (replay.Layers.Count > 0)
            {
                m.AddAction(() => "Clear all", "Removes every replay car.", () =>
                {
                    replay.ClearLayers();
                    m.Rebuild();
                }, false);
            }
        }

        /// <summary>Replay car settings: the main car, each car's colors and aura, the other cars' effects, and recording with them.</summary>
        void BuildLayerSettings(DriftMenu m)
        {
            string[] palettes = driftFx.PaletteNames;
            if (replay.Layers.Count > 0)
            {
                // None, the followed car, then each replay car.
                var cars = new List<string> { "None", "Camera's car" };
                cars.AddRange(replay.CameraCarNames().Skip(1));
                m.AddChoice("Main car", "Which replay car gets full DriftFX. The others get lighter effects. Camera's car: the one Car Camera follows.",
                    cars.ToArray(), () => replay.MainLayer == Replay.MainNone ? 0 : replay.MainLayer == Replay.MainFollowed ? 1 : replay.MainLayer + 2,
                    i => replay.SetMainLayer(i == 0 ? Replay.MainNone : i == 1 ? Replay.MainFollowed : i - 2));
                for (int i = 0; i < replay.Layers.Count; i++)
                {
                    ReplayLayer layer = replay.Layers[i];
                    string car = layer.Look?.Name ?? "";
                    DriftMenu c = m.AddMenu(DriftMenu.Fit($"{i + 1}: " + (car.Length > 0 ? car + " - " : "") + layer.Name, CheckWidth),
                        $"DriftFX colors, aura, and backfire for {layer.Name}" + (car.Length > 0 ? $", in the {car}." : "."));
                    c.AddChoice("DriftFX colors", "Colors of this car's DriftFX.", palettes, () => layer.Palette, p => layer.Palette = p);
                    c.AddChoice("Aura style", "Yours: the style in Drift effects > Aura.", new[] { "Yours" }.Concat(Enum.GetNames(typeof(AuraStyle))).ToArray(),
                        () => layer.AuraStyle.HasValue ? (int)layer.AuraStyle.Value + 1 : 0, s => layer.AuraStyle = s == 0 ? (AuraStyle?)null : (AuraStyle)(s - 1));
                    c.AddChoice("Aura color", "Yours: the color in Drift effects > Aura.", new[] { "Yours" }.Concat(Enum.GetNames(typeof(AuraColor))).ToArray(),
                        () => layer.AuraColor.HasValue ? (int)layer.AuraColor.Value + 1 : 0, s => layer.AuraColor = s == 0 ? (AuraColor?)null : (AuraColor)(s - 1));
                    c.AddChoice("Backfire", "Yours: the mode in Drift effects > Backfire.", new[] { "Yours" }.Concat(Enum.GetNames(typeof(BackfireMode))).ToArray(),
                        () => layer.BackfireMode.HasValue ? (int)layer.BackfireMode.Value + 1 : 0, s => layer.BackfireMode = s == 0 ? (BackfireMode?)null : (BackfireMode)(s - 1));
                    c.AddChoice("Flame color", "Yours: the color in Drift effects > Backfire. DriftFX: the first accent color of this car's DriftFX colors.",
                        new[] { "Yours" }.Concat(Enum.GetNames(typeof(BackfireColor))).ToArray(),
                        () => layer.BackfireColor.HasValue ? (int)layer.BackfireColor.Value + 1 : 0, s => layer.BackfireColor = s == 0 ? (BackfireColor?)null : (BackfireColor)(s - 1));
                }
                m.AddChoice("Other cars' DriftFX", "DriftFX on the other replay cars.", new[] { "Light", "None" },
                    () => replay.OthersFx ? 0 : 1, i => Save("Replay", "OtherCarEffects", (replay.OthersFx = i == 0) ? "Light" : "None"));
                m.AddChoice("Other cars' aura", "Aura on the other replay cars. Light: fewer, wider sheets with no lighter glow.", Enum.GetNames(typeof(OtherCarAura)),
                    () => (int)replay.OthersAura, i => Save("Replay", "OtherCarAura", (replay.OthersAura = (OtherCarAura)i).ToString()));
                m.AddToggle("Other cars' light trails", "Light trails on the other replay cars.",
                    () => replay.OthersTrails, on => Save("Replay", "OtherCarTrails", replay.OthersTrails = on));
            }
            m.AddChoice("Start", "Where you start when recording with replay cars. Behind: behind the first car. Here: where you are. Mark: at the start you marked.",
                new[] { "Behind", "Here", "Mark" }, () => (int)replay.Start, i => Save("Replay", "Start", (replay.Start = (ReplayStart)i).ToString()));
            m.AddAction(() => "Mark start", "Marks where your car is as the start, and sets Start to Mark.", MarkStart, false);
            m.AddAction(() => "Go to start", "Takes your car to the marked start.", GoToStart, true);
            m.AddToggle("Catch-up", "When recording with replay cars, full throttle pulls you toward the car ahead.",
                () => replay.CatchUp, on => Save("Replay", "CatchUp", replay.CatchUp = on));
            m.AddToggle("Sync overlay", "When recording with replay cars, shows their paths and the distance to the car ahead.",
                () => replay.SyncOverlayOn, on => Save("Replay", "SyncOverlay", replay.SyncOverlayOn = on));
        }

        static string KeyHint(Keys key) => key == Keys.None ? "" : " Key: " + Config.KeyName(key) + ".";

        void MarkStart()
        {
            if (!(replay.MarkStart() is ReplayMark mark))
            {
                Notify("get in a car first.");
                return;
            }
            Save("Replay", "StartMark", mark.Format());
            Save("Replay", "Start", (replay.Start = ReplayStart.Mark).ToString());
            Notify("start marked.");
        }

        void GoToStart()
        {
            string why = replay.GoToMark();
            if (why != null)
            {
                Notify(why);
            }
        }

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

        void SetTransmission(bool manualOn)
        {
            if (manualOn && !manual.Prepare())
            {
                Notify("manual transmission " + (manual.OtherFound ? "~r~off~w~: remove Manual Transmission (Gears.asi) to use it" : "~r~not supported~w~ in this game version"));
                return;
            }
            manual.On = manualOn;
            Save("Transmission", "Mode", manualOn ? "Manual" : "Auto");
        }

        void SetPoliceBumpFix(bool on)
        {
            policeBumpFix.On = on;
            Notify("police bump fix " + (on && policeBumpFix.Unsupported ? "~r~not supported~w~ in this game version" : OnOff(on)));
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
                    auraFx.Test = auraFx.Readout = false;
                    testNitroFlame = backfireReadout = false;
                    driftBoost.TestTorque = driftBoost.TestPull = float.NaN;
                }
                // The debug switch adds or removes menu items.
                RebuildMenu();
            }
            Notify("settings reloaded.");
        }

        void ShowDashMount()
        {
            if (RequireCar())
            {
                Notify(carCamera.DashMountReport(state.Vehicle));
            }
        }

        void ShowDoorMount()
        {
            if (RequireCar())
            {
                Notify(carCamera.DoorMountReport(state.Vehicle));
            }
        }

        void ToggleCameraTrace()
        {
            if (CameraTrace.On)
            {
                Notify("trace saved to ~y~" + Relative(CameraTrace.Stop()));
            }
            else
            {
                CameraTrace.Start(Path.Combine(dataDir, "logs"));
                Notify("tracing the camera.");
            }
        }

        void ToggleCameraStopTrace()
        {
            if (CameraStopTrace.On)
            {
                Notify("trace saved to ~y~" + Relative(CameraStopTrace.Stop()));
            }
            else
            {
                CameraStopTrace.Start(Path.Combine(dataDir, "logs"));
                Notify("tracing Car Camera stops.");
            }
        }

        void ToggleCameraSwitchTrace()
        {
            if (CameraSwitchTrace.On)
            {
                Notify("trace saved to ~y~" + Relative(CameraSwitchTrace.Stop()));
            }
            else
            {
                CameraSwitchTrace.Start(Path.Combine(dataDir, "logs"), new[] { nitroFx.ScreenEffect, nitroFx.ScreenEffectOut });
                Notify("tracing camera switches.");
            }
        }

        void ToggleTrailTrace()
        {
            if (TrailTrace.On)
            {
                Notify("trace saved to ~y~" + Relative(TrailTrace.Stop()));
            }
            else
            {
                TrailTrace.Start(Path.Combine(dataDir, "logs"));
                Notify("tracing light trails.");
            }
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
            return path.StartsWith(BaseDirectory, StringComparison.Ordinal) ? "scripts" + path.Substring(BaseDirectory.Length) : path;
        }

        static void Notify(string message)
        {
            GameApi.Notify(Title + " " + message);
        }
    }
}
