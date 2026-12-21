// Replay: takes of the player's driving, played back under the game's physics for Car Camera shots.
// Plan: references/car-camera-plan.md.

using System;
using System.Globalization;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using Control = GTA.Control;

namespace DriftPhysics
{
    enum ReplayAfter { Left, Back }

    enum ReplayTraffic { Cleared, Parked, Thinned, Normal }

    /// <summary>Aura on replay cars other than the main car.</summary>
    enum OtherCarAura { Full, Light, Off }

    /// <summary>One frame of a take: the car's state, measured, and the player's inputs.</summary>
    struct ReplayFrame
    {
        /// <summary>Seconds from the take's start, as the sum of the game's frame times.</summary>
        public float Time;
        public Vector3 Position, Velocity;
        public Quaternion Rotation;
        /// <summary>Angular velocity in world axes, rad/s.</summary>
        public Vector3 Spin;
        /// <summary>Inputs: steering, -1 to 1, positive left, as VehicleState; throttle and brake, 0 to 1.</summary>
        public float Steer, Throttle, Brake;
        /// <summary>Front wheels' angle, deg, positive left, as VehicleState.SteeringAngle.</summary>
        public float SteerAngle;
        public bool Handbrake, Nitro;
        public float NitroLevel;
        /// <summary>Gear, as VehicleState: 0 is reverse; -1 when the file has none.</summary>
        public int Gear;
    }

    /// <summary>
    /// Records the player's car each frame: into a buffer of the last BufferLength s while it is on, and into a take while
    /// the player records one. Plays the take back: the car is moved to its first frame, the recorded inputs drive it, and
    /// its velocity and spin are nudged each frame toward the recording, or the car moved there when it strays too far.
    /// </summary>
    sealed class Replay
    {
        const float MaxTakeLength = 300f;
        /// <summary>Rates the correction pulls the car's position and rotation in, 1/s, and blends its velocity and spin, 1/s.</summary>
        const float PositionGain = 2f, RotationGain = 4f, VelocityBlend = 6f;
        /// <summary>Gap in position, m, and rotation, deg, beyond which the car is moved to the recording.</summary>
        const float SnapDistance = 5f, SnapAngle = 60f;
        /// <summary>Spacing, m, and radius, m, of the areas cleared of traffic along a take at its start.</summary>
        const float ClearSpacing = 40f, ClearRadius = 60f;
        /// <summary>Speed below which an empty car counts as parked, m/s.</summary>
        const float ParkedSpeed = 0.5f;
        /// <summary>Real time without the clock's minute changing, ms, after which it is taken as paused.</summary>
        const int ClockPausedAfter = 4000;
        /// <summary>Skip length, s; scrub speed, as a multiple of playback; and the dead zone of the controls.</summary>
        const float SkipLength = 5f, ScrubSpeed = 3f, DeadZone = 0.15f;
        /// <summary>
        /// Taken from the game during a replay: getting out, the radio and headlights on the skip buttons, the horn the
        /// manual drone uses, and the radio wheel on LB, the next car.
        /// </summary>
        static readonly Control[] Blocked =
        {
            Control.VehicleExit, Control.VehicleHeadlight, Control.VehicleNextRadio, Control.VehiclePrevRadio,
            Control.VehicleNextRadioTrack, Control.VehiclePrevRadioTrack, Control.VehicleHorn, Control.VehicleRadioWheel,
        };
        /// <summary>Distance from the car, m, within which other vehicles are checked for contact.</summary>
        const float ContactReach = 8f;

        public bool BufferOn;
        /// <summary>The manual drone flies on the car's controls, set by the script each frame.</summary>
        public bool CameraFlies;
        /// <summary>A menu is open, whose navigation shares the replay's buttons; set by the script each frame.</summary>
        public bool MenuOpen;
        /// <summary>The replay's time shows while paused, scrubbing, or after a skip.</summary>
        public bool TimeShown = true;
        /// <summary>The player's controls for Car Camera this frame, during a replay: as SetReplayInput takes them.</summary>
        public float CameraForward { get; private set; }
        public float CameraSteer { get; private set; }
        public float CameraVertical { get; private set; }
        public bool CameraHorn { get; private set; }
        bool paused, scrubbing;
        /// <summary>A scrub moves the cars at once each frame; what is measured of their motion means nothing.</summary>
        public bool Scrubbing => Playing && scrubbing;
        public bool Paused => Playing && paused;
        public float BufferLength = 60f, InstantLength = 15f;
        public ReplayAfter After = ReplayAfter.Left;
        public ReplayTraffic Traffic = ReplayTraffic.Cleared;
        public float SlowMotion = 1f;
        /// <summary>The player isn't thrown through the windshield in a crash during a replay.</summary>
        public bool KeepDriver = true;
        /// <summary>Every take kept is saved to a file too.</summary>
        public bool AutoSave;
        /// <summary>Folder of the replay files, set by the script.</summary>
        public string FilesDir = "";
        /// <summary>The game's keyboard is open to name a take being saved; hotkeys wait.</summary>
        public bool Naming => naming != null;
        List<ReplayFrame> naming;
        VehicleLook namingLook;
        const int MaxNameLength = 40;
        /// <summary>Newest replay files, read when the Files submenu opens and after a save.</summary>
        public List<ReplayFileInfo> Files { get; private set; } = new List<ReplayFileInfo>();
        /// <summary>Called with each message for the player.</summary>
        public Action<string> Notify;

        readonly List<ReplayFrame> buffer = new List<ReplayFrame>();
        int bufferVehicle;
        float bufferTime;
        List<ReplayFrame> recording;
        int recordingVehicle;
        float recordingTime;
        List<ReplayFrame> take;
        /// <summary>Look of the car each was recorded in, from its start: model, colors, and mods, for replay cars.</summary>
        VehicleLook bufferLook, recordingLook, takeLook;

        Vehicle car;
        /// <summary>The player's car's invulnerability during a replay.</summary>
        readonly CarProtection protection = new CarProtection();
        float time;
        int index;
        Vector3 backPosition, backVelocity;
        Quaternion backRotation;
        bool pausedClock;
        /// <summary>The player's own windshield flag, put back when the replay ends.</summary>
        Ped driver;
        bool driverCouldFly;
        int clockMinute = -1, clockChanged;

        // Replay cars: layers of takes, each played by a replay car beside the player's car.
        public readonly List<ReplayLayer> Layers = new List<ReplayLayer>();
        /// <summary>Most layers, MaxReplayCars.</summary>
        public int MaxLayers = 3;
        /// <summary>Recording against the layers: the player's car behind the first one's start, where it is, or at the mark.</summary>
        public ReplayStart Start = ReplayStart.Behind;
        /// <summary>Marked start; null for none.</summary>
        public ReplayMark? StartMark;
        /// <summary>Catch-up assist, and the sync overlay, while recording against the layers.</summary>
        public bool CatchUp, SyncOverlayOn = true;
        public float CatchUpAccel = 20f, CatchUpFar = 100f, CatchUpNear = 10f;
        /// <summary>Speed the catch-up assist can add over the target car's, m/s, at full push.</summary>
        const float CatchUpOverSpeed = 30f;
        /// <summary>Countdown before recording against the layers, s; and the gap between the first one's rear and the player's front, m.</summary>
        const float Countdown = 3f, BehindGap = 3f;
        /// <summary>DriftFX for a layer's car during playback, with its palette, from the script; and a palette's overlay color.</summary>
        public Func<int, bool, LayerFx> NewLayerFx;
        /// <summary>
        /// The layer whose car has full DriftFX in playback, as the player's: MainNone for none, all of them lighter; or
        /// MainFollowed for the one Car Camera follows at the moment.
        /// </summary>
        public int MainLayer { get; private set; } = MainNone;
        public const int MainNone = -1, MainFollowed = -2;
        /// <summary>Replay cars other than the main car have the lighter DriftFX; or none.</summary>
        public bool OthersFx = true;
        /// <summary>Replay cars other than the main car have light trails, with or without DriftFX.</summary>
        public bool OthersTrails = true;
        public OtherCarAura OthersAura = OtherCarAura.Light;
        /// <summary>The layer with full DriftFX now; -1 for none.</summary>
        int FullLayer => MainLayer == MainFollowed ? CameraCar - 1 : MainLayer;
        public Func<int, Color> LayerColor = i => Color.White;
        /// <summary>DriftFX's palettes, and the player's, which new layers' colors follow.</summary>
        public int PaletteCount = 1, BasePalette;
        public readonly SyncOverlay Overlay = new SyncOverlay();
        /// <summary>Recording against the layers, from the countdown on.</summary>
        bool layered;
        float layerWait;
        Vehicle layerOwn;
        /// <summary>Catch-up assist's push this frame, 0 to 1.</summary>
        public float CatchUpPush { get; private set; }

        /// <summary>Car Camera's car during a replay or while recording against the layers: 0 the player's, else layer CameraCar - 1.</summary>
        public int CameraCar { get; private set; }
        /// <summary>Car Camera shows, set by the script each frame; the world loads around a replay car it follows.</summary>
        public bool CameraShows;
        bool focused;
        /// <summary>Car Camera's car changed; it cuts to it.</summary>
        public event Action CameraCarChanged;
        public bool Layered => layered;
        /// <summary>Playing the replay cars alone: the player's car waits, frozen, where it is.</summary>
        bool layersOnly;
        public bool LayersOnly => Playing && layersOnly;
        /// <summary>Gear recorded for the player's car this frame of a replay; -1 for none.</summary>
        public int PlayerGear { get; private set; } = -1;
        /// <summary>Length of what plays: the take, or the longest replay car's take.</summary>
        float PlayLength => layersOnly ? LayersLength : TakeLength;
        float LayersLength
        {
            get
            {
                float length = 0f;
                foreach (ReplayLayer layer in Layers)
                {
                    length = Math.Max(length, layer.Length);
                }
                return length;
            }
        }

        public bool Recording => recording != null;
        public bool Playing => car != null;
        public bool HasTake => take != null && take.Count > 1;
        /// <summary>The take's file name once saved or loaded; else what it is.</summary>
        public string TakeName { get; private set; } = "";
        public float TakeLength => HasTake ? take[take.Count - 1].Time : 0f;
        /// <summary>The take's car, for the menu; empty when unknown.</summary>
        public string TakeCar => takeLook?.Name ?? "";
        /// <summary>Name of the replay file the take was loaded from or saved to; null for none.</summary>
        string takeFile;
        /// <summary>Nitro tank where the replay starts.</summary>
        public float StartNitroLevel => Playing && !layersOnly ? Sample(time).NitroLevel : 0f;
        /// <summary>Started this frame; Car Camera turns on with it.</summary>
        public event Action Started, Stopped;
        /// <summary>A skip moved the car this frame; Car Camera cuts to it.</summary>
        public event Action Skipped;

        public void Load(IniFile ini)
        {
            BufferOn = ini.GetValue("Replay", "Buffer", false);
            BufferLength = Clamp(ini.GetValue("Replay", "BufferLength", 60f), 10f, 300f);
            InstantLength = Clamp(ini.GetValue("Replay", "InstantLength", 15f), 2f, 300f);
            After = Parse(ini.GetValue("Replay", "After", "Left"), ReplayAfter.Left);
            Traffic = Parse(ini.GetValue("Replay", "Traffic", "Cleared"), ReplayTraffic.Cleared);
            SlowMotion = Clamp(ini.GetValue("Replay", "SlowMotion", 1f), 0.1f, 1f);
            KeepDriver = ini.GetValue("Replay", "KeepDriver", true);
            AutoSave = ini.GetValue("Replay", "AutoSave", false);
            OthersFx = !ini.GetValue("Replay", "OtherCarEffects", "Light").Trim().Equals("None", StringComparison.OrdinalIgnoreCase);
            OthersTrails = ini.GetValue("Replay", "OtherCarTrails", true);
            OthersAura = Parse(ini.GetValue("Replay", "OtherCarAura", "Light"), OtherCarAura.Light);
            MaxLayers = Math.Max(1, Math.Min(5, ini.GetValue("Replay", "MaxReplayCars", 3)));
            Start = Parse(ini.GetValue("Replay", "Start", "Behind"), ReplayStart.Behind);
            StartMark = ReplayMark.TryParse(ini.GetValue("Replay", "StartMark", ""), out ReplayMark mark) ? mark : (ReplayMark?)null;
            CatchUp = ini.GetValue("Replay", "CatchUp", false);
            CatchUpAccel = Clamp(ini.GetValue("Replay", "CatchUpAccel", 20f), 1f, 50f);
            CatchUpFar = Clamp(ini.GetValue("Replay", "CatchUpFar", 100f), 10f, 1000f);
            CatchUpNear = Clamp(ini.GetValue("Replay", "CatchUpNear", 10f), 0f, CatchUpFar - 1f);
            SyncOverlayOn = ini.GetValue("Replay", "SyncOverlay", true);
            Overlay.PathAhead = Clamp(ini.GetValue("Replay", "PathAhead", 5f), 1f, 30f);
            Overlay.DriftAngle = ini.GetValue("Nitro", "DriftAngle", 15f);
            Overlay.DriftSpeed = ini.GetValue("Nitro", "DriftSpeed", 8f);
            if (!BufferOn)
            {
                buffer.Clear();
            }
        }

        public void SetBuffer(bool on)
        {
            BufferOn = on;
            if (!on)
            {
                buffer.Clear();
            }
        }

        /// <summary>Starts recording a take, or stops it and keeps it.</summary>
        public void ToggleTake()
        {
            if (Playing)
            {
                return;
            }
            if (layered && recording == null)
            {
                // During the countdown.
                EndLayered();
                Notify?.Invoke("recording against the replay cars cancelled.");
                return;
            }
            if (recording == null && Layers.Count > 0)
            {
                StartLayered();
                return;
            }
            if (recording == null)
            {
                recording = new List<ReplayFrame>();
                recordingVehicle = 0;
                recordingTime = 0f;
                Notify?.Invoke("recording a take.");
                return;
            }
            KeepTake(recording);
            recording = null;
            EndLayered();
        }

        /// <summary>The whole buffer becomes the take, and plays from InstantLength s before its end.</summary>
        public void Instant(Vehicle current)
        {
            if (Playing || layered)
            {
                return;
            }
            if (!BufferOn)
            {
                Notify?.Invoke("turn the replay buffer on first.");
                return;
            }
            if (buffer.Count < 2)
            {
                Notify?.Invoke("nothing recorded yet.");
                return;
            }
            if (recording != null)
            {
                recording = null;
                Notify?.Invoke("take recording stopped for the instant replay.");
            }
            take = Rebase(buffer);
            takeLook = bufferLook;
            takeFile = null;
            TakeName = "Instant replay";
            Play(current, Math.Max(0f, TakeLength - InstantLength), false);
        }

        /// <summary>Plays the take, or stops it while it plays.</summary>
        public void TogglePlay(Vehicle current)
        {
            if (Playing)
            {
                Stop();
                return;
            }
            if (recording != null)
            {
                // Playing ends a take being recorded, and plays it.
                KeepTake(recording);
                recording = null;
            }
            EndLayered();
            Play(current, 0f, true);
        }

        void KeepTake(List<ReplayFrame> frames)
        {
            if (frames.Count < 2)
            {
                Notify?.Invoke("take too short; nothing kept.");
                return;
            }
            take = Rebase(frames);
            takeLook = recordingLook;
            takeFile = null;
            TakeName = "Not saved";
            Notify?.Invoke($"take kept: {TakeLength:0.0} s.");
            if (AutoSave)
            {
                WriteTake(ReplayFiles.DefaultName(), take, takeLook);
            }
        }

        /// <summary>Opens the game's keyboard to name the take, with the date and time to start; Enter saves it to a file.</summary>
        public void SaveTake()
        {
            if (Naming)
            {
                return;
            }
            if (Playing || layered)
            {
                // Its controls read the keys typed.
                Notify?.Invoke("stop the replay to save the take.");
                return;
            }
            if (Recording)
            {
                KeepTake(recording);
                recording = null;
                if (AutoSave)
                {
                    // KeepTake saved it.
                    return;
                }
            }
            if (!HasTake)
            {
                Notify?.Invoke("no take yet.");
                return;
            }
            naming = take;
            namingLook = takeLook;
            Function.Call(Hash.DISPLAY_ONSCREEN_KEYBOARD, 6, "FMMC_KEY_TIP8", "", ReplayFiles.DefaultName(), "", "", "", MaxNameLength);
        }

        /// <summary>While the keyboard is open to name a take: saves it on Enter, or not on Esc.</summary>
        void UpdateNaming()
        {
            if (!Naming)
            {
                return;
            }
            // 0 while typing, 1 when entered, 2 when cancelled, 3 when it isn't showing.
            int state = Function.Call<int>(Hash.UPDATE_ONSCREEN_KEYBOARD);
            if (state == 0)
            {
                return;
            }
            List<ReplayFrame> frames = naming;
            naming = null;
            if (state != 1)
            {
                Notify?.Invoke("take not saved.");
                return;
            }
            WriteTake(Function.Call<string>(Hash.GET_ONSCREEN_KEYBOARD_RESULT), frames, namingLook);
        }

        void WriteTake(string name, List<ReplayFrame> frames, VehicleLook look)
        {
            try
            {
                name = ReplayFiles.Save(FilesDir, name, frames, look);
                if (frames == take)
                {
                    TakeName = name;
                    takeFile = name;
                }
                foreach (ReplayLayer layer in Layers)
                {
                    if (layer.Take == frames)
                    {
                        layer.Name = name;
                        layer.File = name;
                    }
                }
                Notify?.Invoke($"take saved: {name}.");
                ReadFiles();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Notify?.Invoke("~r~take not saved: " + e.Message);
            }
        }

        /// <summary>Reads the list of replay files again.</summary>
        public void ReadFiles()
        {
            try
            {
                Files = ReplayFiles.List(FilesDir);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Files = new List<ReplayFileInfo>();
            }
        }

        /// <summary>Makes a file the take; notes when its car differs from the player's.</summary>
        public void LoadTake(ReplayFileInfo file, Vehicle current)
        {
            if (Playing || layered)
            {
                return;
            }
            if (Recording)
            {
                recording = null;
                Notify?.Invoke("take recording stopped for the file.");
            }
            try
            {
                // A replay car's take already, when it is one.
                ReplayLayer layer = Layers.Find(l => SameFile(l.File, file.Name));
                take = layer?.Take ?? ReplayFiles.Load(file.Path, out takeLook);
                takeLook = layer != null ? layer.Look : takeLook;
                index = 0;
                TakeName = file.Name;
                takeFile = file.Name;
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)
            {
                Notify?.Invoke("~r~take not loaded: " + (e is EndOfStreamException ? "the file is cut short." : e.Message));
                return;
            }
            string note = takeLook != null && current != null && current.Exists() && current.Model.Hash != takeLook.Model
                ? $" Recorded in the {takeLook.Name}; plays on this car." : "";
            Notify?.Invoke($"take loaded: {file.Name}.{note}");
        }

        /// <summary>Plays the take from startAt, with every layer on the same clock when withLayers.</summary>
        void Play(Vehicle current, float startAt, bool withLayers)
        {
            if (!HasTake)
            {
                Notify?.Invoke("no take yet.");
                return;
            }
            Ped player = Game.Player.Character;
            if (current == null || !current.Exists() || current.IsDead || current.Driver != player)
            {
                Notify?.Invoke("get in a car first.");
                return;
            }
            car = current;
            layersOnly = false;
            backPosition = car.Position;
            backRotation = car.Quaternion;
            backVelocity = car.Velocity;
            time = startAt;
            index = 0;
            Function.Call(Hash.SET_VEHICLE_FIXED, car);
            MoveTo(Sample(time));
            if (withLayers && !SpawnLayers(startAt, current, take))
            {
                car = null;
                return;
            }
            foreach (ReplayLayer layer in Layers)
            {
                if (layer.Vehicle != null)
                {
                    StartFx(layer);
                }
            }
            CameraCar = 0;
            StartWorld(car);
            protection.Apply(car);
            driver = player;
            driverCouldFly = Function.Call<bool>(Hash.GET_PED_CONFIG_FLAG, player, 32, true);
            HoldDriver();
            Started?.Invoke();
            if (TrailTrace.On)
            {
                TrailTrace.Event($"replay started, layers only {layersOnly}, replay cars {Layers.Count}");
            }
        }

        /// <summary>Clears traffic along the take, per the Traffic choice, and pauses the clock, at a replay's start.</summary>
        void StartWorld(Vehicle own)
        {
            if (Traffic == ReplayTraffic.Cleared || Traffic == ReplayTraffic.Parked)
            {
                bool keepParked = Traffic == ReplayTraffic.Parked;
                if (!layered && !layersOnly)
                {
                    ClearAlong(take, own, keepParked);
                }
                foreach (ReplayLayer layer in Layers)
                {
                    ClearAlong(layer.Take, own, keepParked);
                }
            }
            pausedClock = !ClockPaused();
            if (pausedClock)
            {
                Function.Call(Hash.PAUSE_CLOCK, true);
            }
        }

        /// <summary>With KeepDriver, the player can't be thrown through the windshield; each frame, for a change in the menu.</summary>
        void HoldDriver()
        {
            if (driver != null && driver.Exists())
            {
                Function.Call(Hash.SET_PED_CONFIG_FLAG, driver, 32, driverCouldFly && !KeepDriver);
            }
        }

        /// <summary>Runs the clock again if the replay paused it, and the game at full speed.</summary>
        void EndWorld()
        {
            if (pausedClock)
            {
                Function.Call(Hash.PAUSE_CLOCK, false);
                // Running again from now, so the next replay doesn't take it as paused.
                clockChanged = Game.GameTime;
                pausedClock = false;
            }
            Function.Call(Hash.SET_TIME_SCALE, 1f);
        }

        /// <summary>A replay car plays the take.</summary>
        public bool IsTake(ReplayLayer layer) => HasTake && layer.Take == take;

        /// <summary>The take is a replay car.</summary>
        public bool TakeIsLayer => HasTake && Layers.Exists(l => l.Take == take);

        /// <summary>A replay file is a replay car.</summary>
        public bool FileIsLayer(ReplayFileInfo file) => Layers.Exists(l => SameFile(l.File, file.Name));

        static bool SameFile(string a, string b) => a != null && b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>Makes the take a replay car, or not.</summary>
        public void SetTakeLayer(bool on)
        {
            if (!CanChangeLayers())
            {
                return;
            }
            if (Recording)
            {
                KeepTake(recording);
                recording = null;
            }
            if (!HasTake)
            {
                Notify?.Invoke("no take yet.");
                return;
            }
            ReplayLayer layer = Layers.Find(l => l.Take == take);
            if (!on)
            {
                RemoveLayer(layer);
            }
            else if (layer == null)
            {
                AddLayer(take, takeLook, TakeName, takeFile);
            }
        }

        /// <summary>Makes a replay file a replay car, or not; the take's file plays the take.</summary>
        public void SetFileLayer(ReplayFileInfo file, bool on)
        {
            if (!CanChangeLayers())
            {
                return;
            }
            ReplayLayer layer = Layers.Find(l => SameFile(l.File, file.Name));
            if (!on)
            {
                RemoveLayer(layer);
                return;
            }
            if (layer != null)
            {
                return;
            }
            if (HasTake && SameFile(takeFile, file.Name))
            {
                AddLayer(take, takeLook, TakeName, takeFile);
                return;
            }
            if (Layers.Count >= MaxLayers)
            {
                Notify?.Invoke($"up to {MaxLayers} replay cars.");
                return;
            }
            try
            {
                List<ReplayFrame> frames = ReplayFiles.Load(file.Path, out VehicleLook look);
                AddLayer(frames, look, file.Name, file.Name);
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)
            {
                Notify?.Invoke("~r~replay car not loaded: " + (e is EndOfStreamException ? "the file is cut short." : e.Message));
            }
        }

        bool CanChangeLayers()
        {
            if (Playing || layered)
            {
                Notify?.Invoke("stop the replay to change the replay cars.");
                return false;
            }
            return true;
        }

        void AddLayer(List<ReplayFrame> frames, VehicleLook look, string name, string file)
        {
            if (Layers.Count >= MaxLayers)
            {
                Notify?.Invoke($"up to {MaxLayers} replay cars.");
                return;
            }
            Layers.Add(new ReplayLayer
            {
                Take = frames,
                Look = look,
                Name = name,
                File = file,
                Palette = NextPalette(),
            });
        }

        /// <summary>The first palette after the player's that no replay car has, else the next in turn.</summary>
        int NextPalette()
        {
            int count = Math.Max(1, PaletteCount);
            for (int i = 1; i < count; i++)
            {
                int p = (BasePalette + i) % count;
                if (!Layers.Exists(l => l.Palette == p))
                {
                    return p;
                }
            }
            return (BasePalette + Layers.Count + 1) % count;
        }

        /// <summary>Plays the replay cars alone, each as recorded, with the player's car frozen where it is; or stops it.</summary>
        public void TogglePlayLayers(Vehicle current)
        {
            if (Playing)
            {
                Stop();
                return;
            }
            if (layered)
            {
                return;
            }
            if (Layers.Count == 0)
            {
                Notify?.Invoke("no replay cars yet.");
                return;
            }
            Ped player = Game.Player.Character;
            if (current == null || !current.Exists() || current.IsDead || current.Driver != player)
            {
                Notify?.Invoke("get in a car first.");
                return;
            }
            if (Recording)
            {
                KeepTake(recording);
                recording = null;
            }
            if (!SpawnLayers(0f, current))
            {
                return;
            }
            car = current;
            layersOnly = true;
            backPosition = car.Position;
            backRotation = car.Quaternion;
            backVelocity = Vector3.Zero;
            car.Velocity = Vector3.Zero;
            Function.Call(Hash.FREEZE_ENTITY_POSITION, car, true);
            time = 0f;
            foreach (ReplayLayer layer in Layers)
            {
                StartFx(layer);
            }
            CameraCar = 1;
            StartWorld(car);
            protection.Apply(car);
            driver = player;
            driverCouldFly = Function.Call<bool>(Hash.GET_PED_CONFIG_FLAG, player, 32, true);
            HoldDriver();
            Started?.Invoke();
            if (TrailTrace.On)
            {
                TrailTrace.Event($"replay started, layers only {layersOnly}, replay cars {Layers.Count}");
            }
        }

        void RemoveLayer(ReplayLayer layer)
        {
            if (layer != null)
            {
                RemoveLayer(Layers.IndexOf(layer));
            }
        }

        public void RemoveLayer(int i)
        {
            if (!Playing && !layered && i >= 0 && i < Layers.Count)
            {
                Layers.RemoveAt(i);
                if (MainLayer >= 0)
                {
                    MainLayer = MainLayer == i ? MainNone : MainLayer > i ? MainLayer - 1 : MainLayer;
                }
            }
        }

        void StartFx(ReplayLayer layer)
        {
            if (NewLayerFx != null)
            {
                layer.StartFx(NewLayerFx(layer.Palette, Layers.IndexOf(layer) == FullLayer));
            }
        }

        /// <summary>Gives a layer's car full DriftFX, or the followed one's, and the others lighter; at once during playback.</summary>
        public void SetMainLayer(int i) => MainLayer = i == MainFollowed || (i >= 0 && i < Layers.Count) ? i : MainNone;

        public void ClearLayers()
        {
            if (!Playing && !layered)
            {
                Layers.Clear();
                MainLayer = MainLayer == MainFollowed ? MainFollowed : MainNone;
            }
        }

        /// <summary>Spawns every layer's car at time t, apart from skip's, which the player's car plays; on a failure, none stay.</summary>
        bool SpawnLayers(float t, Vehicle own, List<ReplayFrame> skip = null)
        {
            VehicleLook fallback = null;
            foreach (ReplayLayer layer in Layers)
            {
                if (layer.Take == skip)
                {
                    continue;
                }
                if (layer.Look == null && fallback == null)
                {
                    fallback = VehicleLook.Of(own);
                }
                if (!layer.Spawn(t, fallback))
                {
                    DeleteLayers();
                    Notify?.Invoke("~r~replay car not created.");
                    return false;
                }
            }
            return true;
        }

        void DeleteLayers()
        {
            foreach (ReplayLayer layer in Layers)
            {
                layer.Delete();
            }
        }

        /// <summary>
        /// Recording against the layers: their cars at their first frames, the player's car behind the first or where it is,
        /// all held through a countdown; then they play, and the take records, from the same moment.
        /// </summary>
        void StartLayered()
        {
            Ped player = Game.Player.Character;
            Vehicle own = player.CurrentVehicle;
            if (own == null || !own.Exists() || own.IsDead || own.Driver != player)
            {
                Notify?.Invoke("get in a car first.");
                return;
            }
            if (!SpawnLayers(0f, own))
            {
                return;
            }
            layered = true;
            layerOwn = own;
            if (Start == ReplayStart.Behind)
            {
                PutBehind(own, Layers[0].Vehicle, Layers[0].Take[0]);
            }
            else if (Start == ReplayStart.Mark)
            {
                if (StartMark is ReplayMark at)
                {
                    PutAt(own, at);
                }
                else
                {
                    Notify?.Invoke("no start marked; starting here.");
                }
            }
            Function.Call(Hash.FREEZE_ENTITY_POSITION, own, true);
            layerWait = Countdown;
            time = 0f;
            CameraCar = 0;
            CatchUpPush = 0f;
            StartWorld(own);
            Notify?.Invoke($"recording against {Layers.Count} replay car{(Layers.Count > 1 ? "s" : "")}.");
        }

        /// <summary>Ends recording against the layers, once the take is kept or dropped.</summary>
        void EndLayered()
        {
            if (!layered)
            {
                return;
            }
            if (layerWait > 0f && layerOwn != null && layerOwn.Exists())
            {
                Function.Call(Hash.FREEZE_ENTITY_POSITION, layerOwn, false);
            }
            layered = false;
            layerWait = 0f;
            layerOwn = null;
            CatchUpPush = 0f;
            CameraCar = 0;
            DeleteLayers();
            ClearFocus();
            EndWorld();
        }

        /// <summary>
        /// While recording against the layers, before the take's frame is recorded: the countdown, then their cars driven on
        /// the take's clock. False during the countdown, when nothing records.
        /// </summary>
        bool UpdateLayered(VehicleState state)
        {
            Ped player = Game.Player.Character;
            if (layerOwn == null || !layerOwn.Exists() || !player.IsInVehicle(layerOwn) || player.IsDead || Function.Call<bool>(Hash.IS_CUTSCENE_PLAYING))
            {
                if (recording != null && recording.Count > 1)
                {
                    KeepTake(recording);
                }
                recording = null;
                EndLayered();
                return false;
            }
            HoldWorld();
            if (layerWait > 0f)
            {
                layerWait -= Game.LastFrameTime;
                Vector3 p = layerOwn.Position;
                Function.Call(Hash.REQUEST_COLLISION_AT_COORD, p.X, p.Y, p.Z);
                foreach (ReplayLayer layer in Layers)
                {
                    layer.HoldStart();
                }
                if (layerWait > 0f)
                {
                    DrawOverlay(-1, 0f, Math.Ceiling(layerWait).ToString("0", CultureInfo.InvariantCulture));
                    return false;
                }
                foreach (ReplayLayer layer in Layers)
                {
                    layer.MoveTo(0f);
                }
                Function.Call(Hash.FREEZE_ENTITY_POSITION, layerOwn, false);
                if (Start == ReplayStart.Behind)
                {
                    // Both go at the take's first speed.
                    layerOwn.Velocity = Layers[0].Take[0].Velocity;
                }
                recording = new List<ReplayFrame>();
                recordingTime = 0f;
                recordingVehicle = 0;
                Notify?.Invoke("recording a take.");
            }
            return true;
        }

        /// <summary>After the take's frame is recorded: the layers' cars at its time, the catch-up assist, and the overlay.</summary>
        void DriveLayered(VehicleState state)
        {
            // On the take's clock, which starts at its first frame.
            time = recordingTime - recording[0].Time;
            foreach (ReplayLayer layer in Layers)
            {
                layer.Drive(time);
            }
            int target = Target(out float distance);
            CatchUpPush = CatchUp && target >= 0 ? PushToward(state, Layers[target].Vehicle, distance) : 0f;
            DrawOverlay(target, distance, null);
            Focus();
        }

        void DrawOverlay(int target, float distance, string countdown)
        {
            if (SyncOverlayOn)
            {
                Overlay.Draw(Layers, layerOwn, time, target, distance, CatchUpPush, LayerColor, countdown);
            }
            else if (countdown != null)
            {
                timeLabel.Caption = countdown;
                timeLabel.Draw();
            }
        }

        /// <summary>The nearest replay car the player's car is behind, along its direction of travel; -1 for none.</summary>
        int Target(out float distance)
        {
            int best = -1;
            distance = float.MaxValue;
            for (int i = 0; i < Layers.Count; i++)
            {
                Vehicle v = Layers[i].Vehicle;
                if (v == null)
                {
                    continue;
                }
                Vector3 gap = v.Position - layerOwn.Position;
                Vector3 travel = v.Velocity.Length() > 1f ? Vector3.Normalize(v.Velocity) : v.ForwardVector;
                float d = gap.Length();
                if (Vector3.Dot(gap, travel) > 0f && d < distance)
                {
                    best = i;
                    distance = d;
                }
            }
            if (best < 0)
            {
                distance = 0f;
            }
            return best;
        }

        /// <summary>
        /// Catch-up assist: at full throttle, in a forward gear, on the ground, with no brake, pushes the player's car along its
        /// direction of travel, full from CatchUpFar m out and none at CatchUpNear, up to the target's speed plus
        /// CatchUpOverSpeed scaled the same. Returns the push, 0 to 1.
        /// </summary>
        float PushToward(VehicleState state, Vehicle target, float distance)
        {
            if (state.Vehicle != layerOwn || state.ThrottleInput < 0.9f || state.BrakeInput > 0.1f || state.HandbrakeInput || state.Gear < 1
                || state.LocalVelocity.Y < 1f || state.InAir)
            {
                return 0f;
            }
            float push = DriftSmoke.Smooth((distance - CatchUpNear) / (CatchUpFar - CatchUpNear));
            if (push <= 0f)
            {
                return 0f;
            }
            Vector3 velocity = layerOwn.Velocity;
            float speed = velocity.Length(), cap = target.Velocity.Length() + CatchUpOverSpeed * push;
            if (speed < cap)
            {
                layerOwn.Velocity = velocity + velocity / speed * Math.Min(CatchUpAccel * push * Game.LastFrameTime, cap - speed);
            }
            return push;
        }

        /// <summary>Moves Car Camera to the next car: the player's, then each replay car; only the replay cars while they play alone.</summary>
        public void NextCameraCar()
        {
            if (!Playing && !layered)
            {
                Notify?.Invoke("no replay cars now.");
                return;
            }
            SetCameraCar((CameraCar + 1) % (Layers.Count + 1));
        }

        public void SetCameraCar(int i)
        {
            if (LayersOnly && i == 0)
            {
                // The player's car waits, parked: skipped, to the last replay car going back from the first, else to the first.
                i = CameraCar == 1 ? Layers.Count : 1;
            }
            if ((Playing || layered) && i >= 0 && i <= Layers.Count && i != CameraCar)
            {
                CameraCar = i;
                CameraCarChanged?.Invoke();
            }
        }

        /// <summary>Names of the cars Car Camera can follow, as SetCameraCar counts them.</summary>
        public string[] CameraCarNames()
        {
            var names = new string[Layers.Count + 1];
            names[0] = "This car";
            for (int i = 0; i < Layers.Count; i++)
            {
                string car = Layers[i].Look?.Name ?? "";
                names[i + 1] = DriftMenu.Fit($"{i + 1}: " + (car.Length > 0 ? car + " - " : "") + Layers[i].Name, 20);
            }
            return names;
        }

        /// <summary>The replay car Car Camera follows; null for the player's.</summary>
        public Vehicle CameraSubject => (Playing || layered) && CameraCar > 0 && CameraCar <= Layers.Count ? Layers[CameraCar - 1].Vehicle : null;

        /// <summary>While Car Camera shows a replay car, the world loads around it, and collision around the player's car.</summary>
        void Focus()
        {
            Vehicle subject = CameraSubject;
            if (!CameraShows || subject == null)
            {
                ClearFocus();
                return;
            }
            Vehicle own = car ?? layerOwn;
            Vector3 p = subject.Position, v = subject.Velocity;
            Function.Call(Hash.SET_FOCUS_POS_AND_VEL, p.X, p.Y, p.Z, v.X, v.Y, v.Z);
            if (own != null && own.Exists())
            {
                Vector3 o = own.Position;
                Function.Call(Hash.REQUEST_COLLISION_AT_COORD, o.X, o.Y, o.Z);
            }
            focused = true;
        }

        void ClearFocus()
        {
            if (focused)
            {
                Function.Call(Hash.CLEAR_FOCUS);
                focused = false;
            }
        }

        /// <summary>The player's car drifts this frame, for tailing; set by the script before UpdateLayerFx.</summary>
        public bool PlayerDrifting;
        /// <summary>Gap behind another car within which tailing counts, m; AuraTrigger's.</summary>
        public float TailGap = 8f;

        /// <summary>
        /// The tailing level of the player's car, own, drifting or not, behind a drifting replay car: in playback, or while
        /// recording against them, at half; 0 otherwise.
        /// </summary>
        public float TailLevel(Vehicle own, bool drifting)
        {
            if (own == null || !own.Exists() || !drifting || !(Playing || layered))
            {
                return 0f;
            }
            float level = 0f;
            foreach (ReplayLayer layer in Layers)
            {
                Vehicle lead = layer.Vehicle;
                bool leadDrifting = Playing ? layer.Drifting : layer.TakeDrifting(time, Overlay.DriftAngle, Overlay.DriftSpeed);
                if (lead != null && lead.Handle != own.Handle && leadDrifting)
                {
                    level = Math.Max(level, TailOf(own, lead));
                }
            }
            return layered ? level / 2f : level;
        }

        /// <summary>A replay car's tailing level, during playback: behind the player's car or another replay car, all drifting.</summary>
        float LayerTail(int i)
        {
            ReplayLayer layer = Layers[i];
            Vehicle own = layer.Vehicle;
            if (own == null || !layer.Drifting)
            {
                return 0f;
            }
            float level = PlayerDrifting && car != null && car.Exists() ? TailOf(own, car) : 0f;
            for (int j = 0; j < Layers.Count; j++)
            {
                Vehicle lead = Layers[j].Vehicle;
                if (j != i && lead != null && Layers[j].Drifting)
                {
                    level = Math.Max(level, TailOf(own, lead));
                }
            }
            return level;
        }

        /// <summary>A replay car, in playback or while recording against it.</summary>
        public bool IsReplayCar(Vehicle v) => Layers.Exists(l => l.Vehicle != null && l.Vehicle.Handle == v.Handle);

        /// <summary>The tailing level of own behind lead, by AuraTrigger.TailLevelOf, from their models' sizes, within gap m.</summary>
        public static float TailOf(Vehicle own, Vehicle lead, float gap)
        {
            own.Model.GetDimensions(out Vector3 ownMin, out Vector3 ownMax);
            lead.Model.GetDimensions(out Vector3 leadMin, out Vector3 leadMax);
            float reach = (ownMax.Y - ownMin.Y + leadMax.Y - leadMin.Y) / 2f;
            return AuraTrigger.TailLevelOf(own.Position, lead.Position, lead.Velocity, (leadMax.X - leadMin.X) / 2f, reach, gap);
        }

        /// <summary>The tailing level of own behind lead, by AuraTrigger.TailLevelOf, from their models' sizes.</summary>
        float TailOf(Vehicle own, Vehicle lead) => TailOf(own, lead, TailGap);

        /// <summary>
        /// The cars near own but those leftOut, for trigger: chase's level, by its ChaseLevelOf, the highest, returned, with
        /// pull, how fast that lead pulls away, by AuraTrigger.PullOf; and passes, by its SeePass. With chase or pass off, or
        /// own below ChaseSpeed or PassSpeed, that one isn't searched. own and leftOut can be null.
        /// </summary>
        public static float NearbyCars(Vehicle own, AuraTrigger trigger, Func<Vehicle, bool> leftOut, bool chase, bool pass, out float pull)
        {
            pull = 0f;
            float speed = own != null ? own.Speed : 0f;
            chase &= speed >= trigger.ChaseSpeed;
            pass &= speed >= trigger.PassSpeed;
            float level = 0f;
            if (own != null && (chase || pass))
            {
                Vector3 position = own.Position, velocity = own.Velocity;
                foreach (Vehicle other in World.GetNearbyVehicles(position, Math.Max(trigger.ChaseGap, trigger.PassWidth) + 10f))
                {
                    if (other.Handle == own.Handle || !other.Exists() || other.IsDead || (leftOut != null && leftOut(other)))
                    {
                        continue;
                    }
                    if (chase)
                    {
                        float behind = trigger.ChaseLevelOf(speed, other.Speed, TailOf(own, other, trigger.ChaseGap));
                        if (behind > level)
                        {
                            level = behind;
                            pull = AuraTrigger.PullOf(velocity, other.Velocity);
                        }
                    }
                    if (pass)
                    {
                        trigger.SeePass(other.Handle, position, velocity, other.Position, other.Velocity);
                    }
                }
            }
            trigger.EndPasses();
            return level;
        }

        /// <summary>The take's speed at the replay time, m/s, while it plays on the player's car; else null.</summary>
        public float? TakeSpeed => Playing && !layersOnly ? Sample(time).Velocity.Length() : (float?)null;

        /// <summary>Each replay car's aura readout in playback, one line each, after its number; null when not playing.</summary>
        public string LayerAuraReadout()
        {
            if (!Playing)
            {
                return null;
            }
            var lines = new List<string>();
            for (int i = 0; i < Layers.Count; i++)
            {
                string readout = Layers[i].AuraReadout;
                if (readout != null)
                {
                    lines.Add((i + 1).ToString(CultureInfo.InvariantCulture) + ": " + readout);
                }
            }
            return lines.Count > 0 ? string.Join("~n~", lines) : null;
        }

        /// <summary>
        /// The replay cars' DriftFX, light trails, and auras during playback; after the player's, which come first.
        /// </summary>
        public void UpdateLayerFx()
        {
            if (!Playing)
            {
                return;
            }
            // The main car's first, for the shared triangles.
            int full = FullLayer;
            if (full >= 0 && full < Layers.Count)
            {
                Layers[full].UpdateFx(time, scrubbing, true, aura: OtherCarAura.Full, tail: LayerTail(full), paused: paused);
            }
            for (int i = 0; i < Layers.Count; i++)
            {
                if (i == full)
                {
                    continue;
                }
                if (OthersFx || OthersTrails || OthersAura != OtherCarAura.Off)
                {
                    Layers[i].UpdateFx(time, scrubbing, false, OthersFx, OthersTrails, OthersAura, LayerTail(i), paused);
                }
                else
                {
                    Layers[i].HideFx();
                }
            }
        }

        /// <summary>Puts a car behind another at a take's first frame, facing the same way, at its height above the ground.</summary>
        static void PutBehind(Vehicle own, Vehicle ahead, ReplayFrame first)
        {
            own.Model.GetDimensions(out Vector3 ownMin, out Vector3 ownMax);
            ahead.Model.GetDimensions(out Vector3 aheadMin, out _);
            Vector3 forward = first.Rotation * Vector3.RelativeFront;
            Vector3 place = first.Position + forward * (aheadMin.Y - ownMax.Y - BehindGap);
            float above = first.Position.Z - Ground(first.Position);
            float ground = Ground(place);
            if (!float.IsNaN(above) && !float.IsNaN(ground))
            {
                place.Z = ground + above;
            }
            Function.Call(Hash.REQUEST_COLLISION_AT_COORD, place.X, place.Y, place.Z);
            Function.Call(Hash.SET_ENTITY_COORDS_NO_OFFSET, own, place.X, place.Y, place.Z, false, false, false);
            own.Quaternion = first.Rotation;
            own.Velocity = Vector3.Zero;
        }

        /// <summary>Marks where the player's car is as the start; null when not driving a car.</summary>
        public ReplayMark? MarkStart()
        {
            Vehicle own = Game.Player.Character.CurrentVehicle;
            if (own == null || !own.Exists())
            {
                return null;
            }
            Vector3 p = own.Position;
            StartMark = new ReplayMark(p.X, p.Y, p.Z, own.Heading);
            return StartMark;
        }

        /// <summary>Takes the player's car to the marked start, stopped; a reason when it can't, else null.</summary>
        public string GoToMark()
        {
            Vehicle own = Game.Player.Character.CurrentVehicle;
            if (!(StartMark is ReplayMark at))
            {
                return "no start marked.";
            }
            if (own == null || !own.Exists() || own.IsDead)
            {
                return "get in a car first.";
            }
            if (Playing || Recording)
            {
                return "stop the replay or take first.";
            }
            PutAt(own, at);
            return null;
        }

        static void PutAt(Vehicle own, ReplayMark at)
        {
            Function.Call(Hash.REQUEST_COLLISION_AT_COORD, at.X, at.Y, at.Z);
            Function.Call(Hash.SET_ENTITY_COORDS_NO_OFFSET, own, at.X, at.Y, at.Z, false, false, false);
            own.Heading = at.Heading;
            own.Velocity = Vector3.Zero;
            own.LocalRotationVelocity = Vector3.Zero;
        }

        /// <summary>Ground height under a point, from 2 m above it; NaN where there's none loaded.</summary>
        internal static float Ground(Vector3 p)
        {
            var z = new OutputArgument();
            return Function.Call<bool>(Hash.GET_GROUND_Z_FOR_3D_COORD, p.X, p.Y, p.Z + 2f, z, false, false) ? z.GetResult<float>() : float.NaN;
        }

        public void Stop()
        {
            if (car == null)
            {
                return;
            }
            if ((paused || layersOnly) && car.Exists())
            {
                Function.Call(Hash.FREEZE_ENTITY_POSITION, car, false);
            }
            layersOnly = false;
            paused = false;
            if (After == ReplayAfter.Back && car.Exists())
            {
                Function.Call(Hash.SET_ENTITY_COORDS_NO_OFFSET, car, backPosition.X, backPosition.Y, backPosition.Z, false, false, false);
                car.Quaternion = backRotation;
                car.Velocity = backVelocity;
            }
            EndWorld();
            protection.Restore();
            if (driver != null && driver.Exists())
            {
                Function.Call(Hash.SET_PED_CONFIG_FLAG, driver, 32, driverCouldFly);
            }
            driver = null;
            car = null;
            DeleteLayers();
            CameraCar = 0;
            ClearFocus();
            scrubbing = false;
            Stopped?.Invoke();
            if (TrailTrace.On)
            {
                TrailTrace.Event("replay stopped");
            }
        }

        /// <summary>
        /// Early in the frame, after VehicleState's measurement: during a replay, gives DriftPhysicsV's modules and nitro the
        /// recorded inputs in place of the player's.
        /// </summary>
        public void SetInputs(VehicleState state, Nitro nitro)
        {
            nitro.HeldOverride = null;
            PlayerGear = -1;
            if (!Playing)
            {
                return;
            }
            if (!StillPlayable())
            {
                Stop();
                return;
            }
            if (layersOnly)
            {
                // The player's car waits; its inputs are no one's.
                state.SteerInput = state.ThrottleInput = state.BrakeInput = 0f;
                state.HandbrakeInput = false;
                nitro.HeldOverride = false;
                return;
            }
            ReplayFrame f = Sample(time);
            PlayerGear = f.Gear;
            state.SteerInput = f.Steer;
            state.ThrottleInput = f.Throttle;
            state.BrakeInput = f.Brake;
            state.HandbrakeInput = f.Handbrake;
            nitro.HeldOverride = f.Nitro;
        }

        /// <summary>
        /// Late in the frame, after the physics modules: records, and during a replay, drives and corrects the car and holds
        /// the world.
        /// </summary>
        public void Update(VehicleState state, bool hasCar, Nitro nitro)
        {
            UpdateNaming();
            WatchClock();
            if (Playing)
            {
                HoldDriver();
                protection.KeepClean();
                Drive(state);
                Focus();
                return;
            }
            if (layered && !UpdateLayered(state))
            {
                return;
            }
            bool driving = hasCar && state.Vehicle.Driver == Game.Player.Character;
            if (!driving)
            {
                if (recording != null && recording.Count > 0)
                {
                    // Out of the car: the take ends there.
                    KeepTake(recording);
                    recording = null;
                }
                return;
            }
            float dt = Game.LastFrameTime;
            ReplayFrame frame = Measure(state, nitro);
            if (BufferOn)
            {
                if (state.Vehicle.Handle != bufferVehicle)
                {
                    buffer.Clear();
                    bufferVehicle = state.Vehicle.Handle;
                    bufferLook = VehicleLook.Of(state.Vehicle);
                    bufferTime = 0f;
                }
                bufferTime += dt;
                frame.Time = bufferTime;
                buffer.Add(frame);
                int old = buffer.FindIndex(f => f.Time >= bufferTime - BufferLength);
                if (old > 0)
                {
                    buffer.RemoveRange(0, old);
                }
            }
            if (recording != null)
            {
                if (recording.Count > 0 && state.Vehicle.Handle != recordingVehicle)
                {
                    KeepTake(recording);
                    recording = null;
                    return;
                }
                if (recording.Count == 0)
                {
                    recordingLook = VehicleLook.Of(state.Vehicle);
                }
                recordingVehicle = state.Vehicle.Handle;
                recordingTime += dt;
                frame.Time = recordingTime;
                recording.Add(frame);
                if (recordingTime >= MaxTakeLength)
                {
                    Notify?.Invoke("take reached the 5-minute limit; recording stopped.");
                    KeepTake(recording);
                    recording = null;
                }
            }
            if (layered)
            {
                if (recording == null)
                {
                    EndLayered();
                }
                else
                {
                    DriveLayered(state);
                }
            }
        }

        public void Dispose()
        {
            Stop();
            EndLayered();
        }

        static ReplayFrame Measure(VehicleState state, Nitro nitro)
        {
            Vehicle v = state.Vehicle;
            return new ReplayFrame
            {
                Position = v.Position,
                Velocity = v.Velocity,
                Rotation = v.Quaternion,
                Spin = state.WorldSpin,
                Steer = state.SteerInput,
                SteerAngle = state.SteeringAngle,
                Throttle = state.ThrottleInput,
                Brake = state.BrakeInput,
                Handbrake = state.HandbrakeInput,
                Nitro = nitro.Held,
                NitroLevel = nitro.Level,
                Gear = state.Gear,
            };
        }

        void Drive(VehicleState state)
        {
            if (!StillPlayable())
            {
                Stop();
                return;
            }
            Function.Call(Hash.SET_TIME_SCALE, SlowMotion);
            HoldWorld();
            foreach (Control control in Blocked)
            {
                Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, (int)control, true);
            }
            float dt = Game.LastFrameTime;
            ReadControls(out float forward, out float steer, out float vertical, out bool pause, out int skip, out bool horn, out bool nextCar);
            if (MenuOpen)
            {
                // Read anyway, so a key held as the menu closes isn't taken as a press.
                forward = steer = vertical = 0f;
                pause = horn = nextCar = false;
                skip = 0;
            }
            if (nextCar)
            {
                NextCameraCar();
            }
            // Throttle and brake scrub the take, unless the manual drone flies on them.
            bool scrub = !CameraFlies && Math.Abs(forward) > DeadZone;
            CameraForward = CameraFlies ? forward : 0f;
            CameraSteer = steer;
            CameraVertical = vertical;
            CameraHorn = horn;
            if (pause)
            {
                SetPaused(!paused);
            }
            if (skip != 0)
            {
                if (TrailTrace.On)
                {
                    TrailTrace.Event($"replay skip {skip} from {TrailTrace.F(time)}");
                }
                Seek(time + skip * SkipLength);
                if (Playing)
                {
                    Skipped?.Invoke();
                }
            }
            if (scrub)
            {
                if (!scrubbing && TrailTrace.On)
                {
                    TrailTrace.Event($"replay scrub start at {TrailTrace.F(time)}, paused {paused}");
                }
                Seek(time + forward * ScrubSpeed * dt);
            }
            else if (scrubbing)
            {
                if (TrailTrace.On)
                {
                    TrailTrace.Event($"replay scrub end at {TrailTrace.F(time)}, paused {paused}");
                }
            }
            scrubbing = scrub;
            ShowTime(paused || scrub || skip != 0);
            if (!Playing || paused || scrub)
            {
                return;
            }
            time += dt;
            if (time >= PlayLength)
            {
                Stop();
                return;
            }
            foreach (ReplayLayer layer in Layers)
            {
                layer.Drive(time);
            }
            if (layersOnly)
            {
                return;
            }
            ReplayFrame f = Sample(time);
            KeepGear(car, f.Gear, "player");
            // The game drives the car from its controls; their steering is -1 for full left, and the frame's positive left.
            Function.Call(Hash.SET_CONTROL_VALUE_NEXT_FRAME, 0, (int)Control.VehicleMoveLeftRight, -f.Steer);
            Function.Call(Hash.SET_CONTROL_VALUE_NEXT_FRAME, 0, (int)Control.VehicleAccelerate, f.Throttle);
            Function.Call(Hash.SET_CONTROL_VALUE_NEXT_FRAME, 0, (int)Control.VehicleBrake, f.Brake);
            Function.Call(Hash.SET_CONTROL_VALUE_NEXT_FRAME, 0, (int)Control.VehicleHandbrake, f.Handbrake ? 1f : 0f);
            if (HittingTraffic())
            {
                // Keeps the recorded speed through another vehicle, which the crash knocks aside.
                car.Velocity = f.Velocity;
            }
            Correct(car, f, state.Vehicle == car ? state.AppliedWorldSpin : f.Spin);
        }

        /// <summary>
        /// Nudges a car's velocity and spin toward the recording, from its spin in world axes this frame, or moves it there
        /// when it strays too far; true when it was moved.
        /// </summary>
        internal static bool Correct(Vehicle car, ReplayFrame f, Vector3 spin)
        {
            Vector3 gap = f.Position - car.Position;
            Quaternion turn = f.Rotation * Quaternion.Invert(car.Quaternion);
            if (turn.W < 0f)
            {
                turn = new Quaternion(-turn.X, -turn.Y, -turn.Z, -turn.W);
            }
            float angle = 2f * (float)Math.Acos(Math.Min(1f, turn.W));
            if (gap.Length() > SnapDistance || angle * 180f / Math.PI > SnapAngle)
            {
                MoveTo(car, f);
                return true;
            }
            float dt = Game.LastFrameTime;
            float blend = 1f - (float)Math.Exp(-VelocityBlend * dt);
            Vector3 velocity = car.Velocity;
            car.Velocity = velocity + (f.Velocity + gap * PositionGain - velocity) * blend;

            Vector3 axis = new Vector3(turn.X, turn.Y, turn.Z);
            float sin = axis.Length();
            Vector3 pull = sin > 1e-5f ? axis / sin * (angle * RotationGain) : Vector3.Zero;
            Vector3 target = spin + (f.Spin + pull - spin) * blend;
            car.LocalRotationVelocity = ToLocal(car, target);
            return false;
        }

        /// <summary>The car is touching another vehicle.</summary>
        bool HittingTraffic()
        {
            foreach (Vehicle v in World.GetNearbyVehicles(car.Position, ContactReach))
            {
                if (v.Handle != car.Handle && Function.Call<bool>(Hash.IS_ENTITY_TOUCHING_ENTITY, car, v))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Goes to time t of the take at once, the car with it; past the end, the replay stops.</summary>
        void Seek(float t)
        {
            if (t >= PlayLength)
            {
                Stop();
                return;
            }
            t = Math.Max(0f, t);
            if (t < time)
            {
                index = 0;
            }
            time = t;
            if (!layersOnly)
            {
                MoveTo(Sample(time));
            }
            foreach (ReplayLayer layer in Layers)
            {
                layer.MoveTo(time);
                if (paused)
                {
                    layer.Freeze(true);
                }
            }
        }

        void SetPaused(bool on)
        {
            if (TrailTrace.On)
            {
                TrailTrace.Event($"replay paused {on} at {TrailTrace.F(time)}");
            }
            paused = on;
            Function.Call(Hash.FREEZE_ENTITY_POSITION, car, on || layersOnly);
            foreach (ReplayLayer layer in Layers)
            {
                layer.Freeze(on);
            }
            if (!on)
            {
                // Its speed and spin back, as at that frame.
                if (!layersOnly)
                {
                    MoveTo(Sample(time));
                }
                foreach (ReplayLayer layer in Layers)
                {
                    layer.MoveTo(time);
                }
            }
        }

        /// <summary>
        /// The player's controls during a replay, read from the keys and the gamepad's own buttons, since the car's controls
        /// carry the recorded inputs: forward and back, -1 to 1; steering, positive right; up and down, positive up; and presses.
        /// </summary>
        void ReadControls(out float forward, out float steer, out float vertical, out bool pause, out int skip, out bool horn, out bool nextCar)
        {
            // The next car's key, Delete, is read with the hotkeys.
            nextCar = false;
            if (Game.LastInputMethod == InputMethod.GamePad)
            {
                nextCar = JustPressed(Control.ScriptLB);
                forward = Dead(GameApi.GetControlValue(Control.ScriptRT) - GameApi.GetControlValue(Control.ScriptLT));
                steer = Dead(GameApi.GetControlValue(Control.ScriptLeftAxisX));
                vertical = Dead(-GameApi.GetControlValue(Control.ScriptLeftAxisY));
                pause = JustPressed(Control.ScriptRB);
                skip = JustPressed(Control.ScriptPadRight) ? 1 : JustPressed(Control.ScriptPadLeft) ? -1 : 0;
                horn = JustPressed(Control.ScriptLS);
                return;
            }
            forward = (Game.IsKeyPressed(Keys.W) ? 1f : 0f) - (Game.IsKeyPressed(Keys.S) ? 1f : 0f);
            steer = (Game.IsKeyPressed(Keys.D) ? 1f : 0f) - (Game.IsKeyPressed(Keys.A) ? 1f : 0f);
            // Up and Down fly the manual drone up and down, as the left stick.
            vertical = CameraFlies ? (Game.IsKeyPressed(Keys.Up) ? 1f : 0f) - (Game.IsKeyPressed(Keys.Down) ? 1f : 0f) : 0f;
            pause = KeyPress(Keys.Space, ref spaceHeld);
            bool right = KeyPress(Keys.Right, ref rightHeld), left = KeyPress(Keys.Left, ref leftHeld);
            skip = right ? 1 : left ? -1 : 0;
            horn = KeyPress(Keys.E, ref hornHeld);
        }

        bool spaceHeld, rightHeld, leftHeld, hornHeld;

        static bool KeyPress(Keys key, ref bool held)
        {
            bool now = Game.IsKeyPressed(key);
            bool pressed = now && !held;
            held = now;
            return pressed;
        }

        static float Dead(float value) => Math.Abs(value) < DeadZone ? 0f : value;

        static bool JustPressed(Control control) => Function.Call<bool>(Hash.IS_DISABLED_CONTROL_JUST_PRESSED, 0, (int)control);

        readonly TextElement timeLabel = new TextElement("", new PointF(640f, 670f), 0.4f, Color.White, GTA.UI.Font.ChaletLondon, Alignment.Center) { Shadow = true, Outline = true };

        /// <summary>The replay's time, while paused, scrubbing, or just skipped, unless ShowTime is off.</summary>
        void ShowTime(bool now)
        {
            if (now)
            {
                timeShownUntil = Game.GameTime + 1000;
            }
            if (TimeShown && Game.GameTime < timeShownUntil)
            {
                timeLabel.Caption = (paused ? "Paused  " : "") + $"{time:0.0} / {PlayLength:0.0} s";
                timeLabel.Draw();
            }
        }

        int timeShownUntil;

        void MoveTo(ReplayFrame f) => MoveTo(car, f);

        /// <summary>
        /// Puts a car going forward back in gear, at least first, when the game's gearbox shows reverse: a car moved at
        /// once can keep it for a minute.
        /// </summary>
        internal static void KeepGear(Vehicle car, int gear, string name)
        {
            if (gear == 0 || car.CurrentGear != 0 || Vector3.Dot(car.Velocity, car.ForwardVector) < 2f)
            {
                return;
            }
            gear = Math.Max(1, gear);
            car.CurrentGear = gear;
            car.NextGear = gear;
            if (TrailTrace.On)
            {
                TrailTrace.Event($"{name} gear 0 set to {gear}, reads {car.CurrentGear}");
            }
        }

        /// <summary>Puts a car at a frame's place, rotation, velocity, and spin at once.</summary>
        internal static void MoveTo(Vehicle car, ReplayFrame f)
        {
            Function.Call(Hash.SET_ENTITY_COORDS_NO_OFFSET, car, f.Position.X, f.Position.Y, f.Position.Z, false, false, false);
            car.Quaternion = f.Rotation;
            car.Velocity = f.Velocity;
            car.LocalRotationVelocity = ToLocal(car, f.Spin);
        }

        ReplayFrame Sample(float t) => Sample(take, t, ref index);

        /// <summary>
        /// A take at time t, between its frames: place and rotation blended, inputs from the earlier frame. index is where the
        /// last search ended; set it to 0 to go back in time.
        /// </summary>
        internal static ReplayFrame Sample(List<ReplayFrame> take, float t, ref int index)
        {
            while (index < take.Count - 2 && take[index + 1].Time <= t)
            {
                index++;
            }
            ReplayFrame a = take[index], b = take[index + 1];
            float span = b.Time - a.Time;
            float s = span > 1e-5f ? Clamp((t - a.Time) / span, 0f, 1f) : 0f;
            ReplayFrame f = a;
            f.Time = t;
            f.Position = Vector3.Lerp(a.Position, b.Position, s);
            f.Velocity = Vector3.Lerp(a.Velocity, b.Velocity, s);
            f.Rotation = Quaternion.Slerp(a.Rotation, b.Rotation, s);
            f.Spin = Vector3.Lerp(a.Spin, b.Spin, s);
            f.SteerAngle = a.SteerAngle + (b.SteerAngle - a.SteerAngle) * s;
            return f;
        }

        bool StillPlayable()
        {
            Ped player = Game.Player.Character;
            return car != null && car.Exists() && !car.IsDead && player.IsInVehicle(car) && !player.IsDead
                && !Function.Call<bool>(Hash.IS_CUTSCENE_PLAYING);
        }

        void HoldWorld()
        {
            if (Traffic == ReplayTraffic.Normal)
            {
                return;
            }
            float density = Traffic == ReplayTraffic.Thinned ? 0.3f : 0f;
            Function.Call(Hash.SET_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME, density);
            Function.Call(Hash.SET_RANDOM_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME, density);
            Function.Call(Hash.SET_PARKED_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME, Traffic == ReplayTraffic.Parked ? 1f : density);
            Function.Call(Hash.SET_PED_DENSITY_MULTIPLIER_THIS_FRAME, density);
            Function.Call(Hash.SET_SCENARIO_PED_DENSITY_MULTIPLIER_THIS_FRAME, density, density);
        }

        /// <summary>
        /// Removes traffic and peds near a take's path, but the player's car, own, and no mission or kept vehicles and peds,
        /// replay cars among them; with keepParked, empty cars standing still stay.
        /// </summary>
        static void ClearAlong(List<ReplayFrame> frames, Vehicle own, bool keepParked)
        {
            Vector3 last = new Vector3(float.MaxValue, 0f, 0f);
            Ped player = Game.Player.Character;
            foreach (ReplayFrame f in frames)
            {
                if ((f.Position - last).Length() < ClearSpacing)
                {
                    continue;
                }
                last = f.Position;
                foreach (Vehicle v in World.GetNearbyVehicles(f.Position, ClearRadius))
                {
                    if (v.Handle == own.Handle || v.IsPersistent || (keepParked && v.Occupants.Length == 0 && v.Speed < ParkedSpeed))
                    {
                        continue;
                    }
                    bool keep = false;
                    foreach (Ped p in v.Occupants)
                    {
                        keep |= p == player || p.IsPersistent;
                    }
                    if (keep)
                    {
                        continue;
                    }
                    foreach (Ped p in v.Occupants)
                    {
                        p.Delete();
                    }
                    v.Delete();
                }
                foreach (Ped p in World.GetNearbyPeds(f.Position, ClearRadius))
                {
                    if (p != player && !p.IsPersistent && !p.IsInVehicle())
                    {
                        p.Delete();
                    }
                }
            }
        }

        /// <summary>Notes when the clock's minute last changed, to tell whether something else paused it.</summary>
        void WatchClock()
        {
            int minute = Function.Call<int>(Hash.GET_CLOCK_MINUTES);
            if (minute != clockMinute)
            {
                clockMinute = minute;
                clockChanged = Game.GameTime;
            }
        }

        bool ClockPaused() => clockMinute >= 0 && Game.GameTime - clockChanged > ClockPausedAfter;

        /// <summary>Frames with times from 0, the first frame's.</summary>
        static List<ReplayFrame> Rebase(List<ReplayFrame> frames)
        {
            float start = frames[0].Time;
            var rebased = new List<ReplayFrame>(frames.Count);
            foreach (ReplayFrame f in frames)
            {
                ReplayFrame g = f;
                g.Time -= start;
                rebased.Add(g);
            }
            return rebased;
        }

        internal static Vector3 ToLocal(Vehicle v, Vector3 world)
        {
            return new Vector3(Vector3.Dot(world, v.RightVector), Vector3.Dot(world, v.ForwardVector), Vector3.Dot(world, v.UpVector));
        }

        static T Parse<T>(string text, T fallback) where T : struct
        {
            return Enum.TryParse(text.Trim(), true, out T value) && Enum.IsDefined(typeof(T), value) ? value : fallback;
        }

        static float Clamp(float value, float min, float max) => Math.Max(min, Math.Min(max, value));
    }
}
