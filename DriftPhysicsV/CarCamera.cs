// Car Camera: a script camera for car shots, on the game's cinematic buttons. Plan: references/car-camera-plan.md.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using Control = GTA.Control;

namespace DriftPhysics
{
    /// <summary>What shows while the camera is on: Hidden hides the game's HUD and radar and DriftPhysicsV's overlay.</summary>
    enum CarCameraHud { Hidden, OverlayOnly, Shown }

    /// <summary>
    /// Takes over the game's cinematic buttons while on: a tap turns the camera on or off, and the look-behind button goes to
    /// the next shot in the shot list. The mouse or right stick moves each shot around the car and zoom changes its distance;
    /// moves and zoom are kept for each shot until reset or a script reload. The fix key holds the camera still in the world,
    /// turning to follow the car, until pressed again or the next shot.
    /// </summary>
    sealed class CarCamera
    {
        const int BlendMs = 300;
        /// <summary>How long the shot's name shows after a change, ms.</summary>
        const int LabelMs = 1500;
        const float MinOffsetPitch = -70f, MaxOffsetPitch = 60f, MinZoom = 0.25f, MaxZoom = 3f;
        /// <summary>Drones' Height style: meters for each degree the player moves up or down, and limits, m.</summary>
        const float HeightPerDegree = 0.08f, MinHeight = -10f, MaxHeight = 40f;
        /// <summary>Zoom factor for each step of the mouse wheel.</summary>
        const float WheelStep = 1.1f;
        /// <summary>Gap kept between the camera and what the collision ray hits, m, and the closest the camera comes.</summary>
        const float CollisionGap = 0.3f, MinDistance = 0.8f;
        /// <summary>Radius of the camera against walls and vehicles, m: rays at this distance around the center one.</summary>
        const float CameraRadius = 0.35f;
        /// <summary>Space kept around the car's bounding box, and the least height above the ground under the camera, m.</summary>
        const float CarMargin = 0.15f, GroundClearance = 0.3f;
        const IntersectFlags Solid = IntersectFlags.Map | IntersectFlags.Objects | IntersectFlags.Vehicles;
        /// <summary>Rate the camera moves back out after a collision pulled it in, 1/s.</summary>
        const float CollisionRelease = 4f;
        const float StickDeadZone = 0.1f;
        /// <summary>Rate a world-fixed camera turns toward the car, 1/s; and its FOV limits, deg.</summary>
        const float FixedFollow = 5f, MinFov = 8f, MaxFov = 90f;
        /// <summary>
        /// World-fixed camera glides to a stop from the speed it had, at this rate, 1/s; its roll levels at FixedLevel, 1/s;
        /// and on release it eases back into the shot over ReattachMs.
        /// </summary>
        const float FixedBrake = 2.5f, FixedLevel = 3f;
        const int ReattachMs = 700;
        /// <summary>
        /// A drone held more than StuckGap m from where it's flying to, for StuckTime s, passes through obstacles until it is
        /// within CaughtUpGap m of it, or for MaxPassThroughMs at most.
        /// </summary>
        const float StuckGap = 3f, StuckTime = 1f, CaughtUpGap = 1f;
        const int MaxPassThroughMs = 5000;
        /// <summary>Rate a reset eases the moves and zoom back, 1/s.</summary>
        const float ResetRate = 5f;

        public static readonly string[] ShotNames = { "Free", "Locked", "Chase", "Low chase", "Front", "Side", "Orbit", "High", "Drone", "Front drone", "Automatic" };
        /// <summary>Shots that Automatic cuts between.</summary>
        static readonly CarShot[] AutomaticShots = { CarShot.Chase, CarShot.LowChase, CarShot.Front, CarShot.Side, CarShot.Orbit, CarShot.High, CarShot.Drone, CarShot.FrontDrone };

        static readonly Control[] Disabled =
        {
            Control.VehicleCinCam, Control.VehicleLookBehind, Control.NextCamera, Control.LookLeftRight, Control.LookUpDown,
            Control.VehicleCinematicUpDown, Control.VehicleCinematicLeftRight,
            Control.WeaponWheelNext, Control.WeaponWheelPrev, Control.SelectNextWeapon, Control.SelectPrevWeapon,
            Control.VehicleSelectNextWeapon, Control.VehicleSelectPrevWeapon,
        };

        /// <summary>With a gamepad, d-pad up and down are taken from the phone and character wheel for closer and farther.</summary>
        static readonly Control[] PadDistanceDisabled = { Control.Phone, Control.CharacterWheel, Control.HUDSpecial, Control.PhoneUp, Control.PhoneDown };

        /// <summary>Module on in the menu: the cinematic buttons are taken over in a car.</summary>
        public bool On { get; private set; }
        public CarCameraHud Hud = CarCameraHud.Hidden;
        /// <summary>The shot's name shows briefly when it changes, and when the camera turns on.</summary>
        public bool ShotNamesShown = true;
        /// <summary>D-pad up and down bring the camera closer and farther, with a gamepad.</summary>
        public bool PadDistance = true;
        /// <summary>The game's recording, the Rockstar Editor's, is off at all times, with its prompts.</summary>
        public bool BlockGameRecording;
        /// <summary>Degrees per unit of mouse movement, and per second at full stick.</summary>
        float mouseSpeed, stickSpeed;
        /// <summary>Closer and farther keys' rate, as the factor per second.</summary>
        float zoomSpeed;
        public Keys CloserKey, FartherKey;
        /// <summary>Called when the player changes the shot, to save it.</summary>
        public Action<CarShot> ShotChanged;

        readonly CarShots motion = new CarShots();
        readonly Random random = new Random();
        readonly Dictionary<CarShot, ShotOffsets> offsets = new Dictionary<CarShot, ShotOffsets>();
        /// <summary>Shots that the next shot button goes through, in order.</summary>
        List<CarShot> shots = new List<CarShot>();
        float autoMinTime, autoMaxTime;
        CarShot autoShot = CarShot.Chase;
        int autoEnd;

        int cam, fadingCam, fadingEnd, labelEnd;
        bool buttonTaken;
        int dimsHandle;
        Vector3 carMin, carMax;
        readonly TextElement label = new TextElement("", new PointF(640f, 640f), 0.5f, Color.White, GTA.UI.Font.ChaletLondon, Alignment.Center) { Shadow = true, Outline = true };

        /// <summary>Distance the collision rays allow, eased back out; negative to take it at once.</summary>
        float distance = -1f;
        /// <summary>Where the camera was last placed, and the way it looked.</summary>
        Vector3 lastPosition;
        float lastHeading, lastPitch, lastRoll, lastFov = CarShots.Fov;
        /// <summary>The camera's speed, m/s, from its last two places.</summary>
        Vector3 cameraVelocity;
        // Easing back into the shot after world-fixed: where the camera was, and when the ease ends.
        Vector3 reattachPosition;
        float reattachHeading, reattachPitch, reattachRoll, reattachFov;
        int reattachStart, reattachEnd;

        // World-fixed: position, the aim that follows the car, the player's turn of the aim away from the car, and zoom on
        // the FOV.
        bool isFixed, resetting;
        float stuckTime;
        int passThroughEnd;
        Vector3 fixedPosition;
        float fixedHeading, fixedPitch, fixedYawOffset, fixedPitchOffset, fixedZoom = 1f, fixedRoll, fixedFov = CarShots.Fov;
        Vector3 fixedVelocity;

        public CarShot Shot { get; private set; }
        public IReadOnlyList<CarShot> Shots => shots;
        public LockedTilt Tilt { get => motion.Tilt; set => motion.Tilt = value; }
        /// <summary>Orbit shot's turn rate, deg/s: positive turns counterclockwise seen from above.</summary>
        public float OrbitSpeed { get => motion.OrbitSpeed; set => motion.OrbitSpeed = value; }
        CameraLens lens;
        float wideLens, narrowLens;
        public CameraLens Lens
        {
            get => lens;
            set
            {
                lens = value;
                motion.Lens = value == CameraLens.Wide ? wideLens : value == CameraLens.Narrow ? narrowLens : 1f;
            }
        }
        public bool DroneFly
        {
            get => motion.DroneFly;
            set
            {
                motion.DroneFly = value;
                motion.Style = value ? FlyingStyle : CameraStyle;
            }
        }
        /// <summary>Drone's style with each control, kept apart so each keeps its own.</summary>
        DroneStyle flyingStyle = DroneStyle.Locked, cameraStyle = DroneStyle.Orbit;
        public DroneStyle FlyingStyle
        {
            get => flyingStyle;
            set
            {
                flyingStyle = value == DroneStyle.Partial || value == DroneStyle.Height ? value : DroneStyle.Locked;
                DroneFly = DroneFly;
            }
        }
        public DroneStyle CameraStyle
        {
            get => cameraStyle;
            set
            {
                cameraStyle = value == DroneStyle.Gimbal || value == DroneStyle.Height ? value : DroneStyle.Orbit;
                DroneFly = DroneFly;
            }
        }
        public ShotSide Side
        {
            get => motion.Side;
            set
            {
                motion.Side = value;
                if (Shot == CarShot.Side)
                {
                    motion.Restart();
                }
            }
        }

        /// <summary>The camera shows this frame.</summary>
        public bool Active => cam != 0;
        public bool HidesHud => Active && Hud != CarCameraHud.Shown;
        public bool HidesOverlay => Active && Hud == CarCameraHud.Hidden;

        public void Load(IniFile ini)
        {
            Hud = Parse(ini.GetValue("CarCamera", "Hud", "Hidden"), CarCameraHud.Hidden);
            ShotNamesShown = ini.GetValue("CarCamera", "ShotNames", true);
            PadDistance = ini.GetValue("CarCamera", "PadDistance", true);
            BlockGameRecording = ini.GetValue("CarCamera", "BlockGameRecording", false);
            mouseSpeed = Clamp(ini.GetValue("CarCamera", "MouseSpeed", 1f), 0.1f, 5f) * 8f;
            stickSpeed = Clamp(ini.GetValue("CarCamera", "StickSpeed", 1f), 0.1f, 5f) * 120f;
            zoomSpeed = Clamp(ini.GetValue("CarCamera", "DistanceSpeed", 1f), 0.1f, 5f) * 1.5f;
            wideLens = Clamp(ini.GetValue("CarCamera", "WideLens", 1.5f), 1f, 2f);
            narrowLens = Clamp(ini.GetValue("CarCamera", "NarrowLens", 0.6f), 0.2f, 1f);
            motion.KeepFraming = ini.GetValue("CarCamera", "LensKeepsFraming", true);
            Lens = Parse(ini.GetValue("CarCamera", "Lens", "Normal"), CameraLens.Normal);
            motion.Tilt = Parse(ini.GetValue("CarCamera", "LockedTilt", "Damped"), LockedTilt.Damped);
            motion.DampRate = Clamp(ini.GetValue("CarCamera", "LockedDamping", 1f), 0.1f, 10f) * 3f;
            motion.Side = Parse(ini.GetValue("CarCamera", "Side", "Left"), ShotSide.Left);
            motion.OrbitSpeed = Clamp(ini.GetValue("CarCamera", "OrbitSpeed", 12f), -90f, 90f);
            motion.DroneRate = Clamp(ini.GetValue("CarCamera", "DroneResponse", 1.5f), 0.2f, 5f) * 3.5f;
            FlyingStyle = Parse(ini.GetValue("CarCamera", "DroneFlyingStyle", "Locked"), DroneStyle.Locked);
            CameraStyle = Parse(ini.GetValue("CarCamera", "DroneCameraStyle", "Orbit"), DroneStyle.Orbit);
            string control = ini.GetValue("CarCamera", "DroneControl", "Flying").Trim();
            DroneFly = !control.Equals("Camera", StringComparison.OrdinalIgnoreCase) && !control.Equals("Orbit", StringComparison.OrdinalIgnoreCase);
            motion.DroneAimLock = Clamp(ini.GetValue("CarCamera", "DroneAimLock", 0.5f), 0f, 1f);
            motion.DroneBank = Clamp(ini.GetValue("CarCamera", "DroneBank", 1f), 0f, 3f) * 0.6f;
            autoMinTime = Clamp(ini.GetValue("CarCamera", "AutoMinTime", 4f), 1f, 60f);
            autoMaxTime = Math.Max(autoMinTime, Clamp(ini.GetValue("CarCamera", "AutoMaxTime", 8f), 1f, 60f));

            shots = new List<CarShot>();
            foreach (string name in ini.GetValue("CarCamera", "Shots", "").Split(','))
            {
                if (Enum.TryParse(name.Trim(), true, out CarShot s) && Enum.IsDefined(typeof(CarShot), s) && !shots.Contains(s))
                {
                    shots.Add(s);
                }
            }
            if (shots.Count == 0)
            {
                shots.AddRange((CarShot[])Enum.GetValues(typeof(CarShot)));
            }
            CarShot shot = Parse(ini.GetValue("CarCamera", "Shot", shots[0].ToString()), shots[0]);
            SetShot(shots.Contains(shot) ? shot : shots[0], false);
            SetOn(ini.GetValue("CarCamera", "Enabled", false));
        }

        public void SetOn(bool on)
        {
            On = on;
            if (!on)
            {
                Stop(true);
                GiveButtonBack();
            }
        }

        /// <summary>Changes the shot, starting it at its own place; a change by the player is passed to ShotChanged.</summary>
        public void SetShot(CarShot shot, bool byPlayer)
        {
            Shot = shot;
            isFixed = false;
            resetting = false;
            distance = -1f;
            if (shot == CarShot.Automatic)
            {
                PickAutomatic();
            }
            else
            {
                motion.Restart();
            }
            if (byPlayer)
            {
                ShowLabel();
                ShotChanged?.Invoke(shot);
            }
        }

        /// <summary>Goes to the next shot in the shot list, or the previous one, wrapping around.</summary>
        public void NextShot(int step = 1)
        {
            int i = shots.IndexOf(Shot);
            SetShot(shots[((i + step) % shots.Count + shots.Count) % shots.Count], true);
        }

        /// <summary>Holds the camera where it is in the world, or lets it go back to the shot.</summary>
        public void ToggleFixed()
        {
            if (!Active)
            {
                return;
            }
            isFixed = !isFixed;
            resetting = false;
            if (isFixed)
            {
                fixedPosition = lastPosition;
                fixedVelocity = cameraVelocity;
                fixedHeading = lastHeading;
                fixedPitch = lastPitch;
                fixedRoll = lastRoll;
                fixedFov = lastFov;
                fixedYawOffset = fixedPitchOffset = 0f;
                fixedZoom = 1f;
            }
            else
            {
                reattachPosition = lastPosition;
                reattachHeading = lastHeading;
                reattachPitch = lastPitch;
                reattachRoll = lastRoll;
                reattachFov = lastFov;
                reattachStart = Game.GameTime;
                reattachEnd = reattachStart + ReattachMs;
            }
        }

        /// <summary>Puts the shot back at its own angle and distance; or the world-fixed camera's aim on the car.</summary>
        public void Reset(Vehicle car)
        {
            // Eased in Update; the player's next move stops it.
            resetting = true;
        }

        /// <summary>Moves the offsets a step toward none, while resetting; done when they get there.</summary>
        void EaseReset(Vehicle car, float dt)
        {
            float k = 1f - (float)Math.Exp(-ResetRate * dt);
            bool done;
            if (isFixed)
            {
                fixedYawOffset -= CarShots.Wrap(fixedYawOffset) * k;
                fixedPitchOffset -= fixedPitchOffset * k;
                fixedZoom = (float)Math.Exp(Math.Log(fixedZoom) * (1f - k));
                done = Math.Abs(fixedYawOffset) < 0.1f && Math.Abs(fixedPitchOffset) < 0.1f && Math.Abs(fixedZoom - 1f) < 0.002f;
            }
            else
            {
                ShotOffsets o = OffsetsOf(Shot);
                // Free holds a world heading: back to behind the car as it is now.
                float yaw = Shot == CarShot.Free ? car.Heading : 0f;
                o.Yaw = CarShots.Wrap(o.Yaw + CarShots.Wrap(yaw - o.Yaw) * k);
                o.Pitch -= o.Pitch * k;
                o.Zoom = (float)Math.Exp(Math.Log(o.Zoom) * (1f - k));
                o.Height -= o.Height * k;
                done = Math.Abs(CarShots.Wrap(yaw - o.Yaw)) < 0.1f && Math.Abs(o.Pitch) < 0.1f && Math.Abs(o.Zoom - 1f) < 0.002f
                    && Math.Abs(o.Height) < 0.02f;
                offsets[Shot] = done ? new ShotOffsets { Yaw = yaw, Zoom = 1f } : o;
            }
            resetting = !done;
        }

        /// <summary>Call every frame; with a menu open, the camera takes no input, so menu presses stay the menu's.</summary>
        public void Update(Vehicle car, bool menuOpen)
        {
            if (BlockGameRecording)
            {
                Function.Call(Hash.REPLAY_PREVENT_RECORDING_THIS_FRAME);
            }
            if (fadingCam != 0 && Game.GameTime >= fadingEnd)
            {
                DestroyCam(ref fadingCam);
            }
            if (!On)
            {
                return;
            }
            Ped player = Game.Player.Character;
            bool allowed = car != null && car.Exists() && !car.IsDead && player.IsInVehicle(car) && !player.IsDead
                && !Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE) && !Function.Call<bool>(Hash.IS_PLAYER_SWITCH_IN_PROGRESS);
            if (!allowed)
            {
                Stop(true);
                GiveButtonBack();
                return;
            }
            Function.Call(Hash.SET_CINEMATIC_BUTTON_ACTIVE, false);
            buttonTaken = true;
            Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, (int)Control.VehicleCinCam, true);
            if (!menuOpen && JustPressed(Control.VehicleCinCam))
            {
                if (Active)
                {
                    Stop(true);
                }
                else
                {
                    Start(car);
                }
            }
            if (!Active)
            {
                return;
            }
            // Another script's camera, such as a mission's, takes over.
            int rendering = Function.Call<int>(Hash.GET_RENDERING_CAM);
            if (rendering != cam && rendering != fadingCam && rendering != -1 && Function.Call<bool>(Hash.DOES_CAM_EXIST, rendering))
            {
                Stop(false);
                return;
            }
            foreach (Control control in Disabled)
            {
                Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, (int)control, true);
            }
            if (PadDistance && Game.LastInputMethod == InputMethod.GamePad)
            {
                foreach (Control control in PadDistanceDisabled)
                {
                    Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, (int)control, true);
                }
            }
            if (!menuOpen && JustPressed(Control.VehicleLookBehind))
            {
                NextShot();
            }
            // The game's change of view, Select or V, goes back a shot.
            if (!menuOpen && JustPressed(Control.NextCamera))
            {
                NextShot(-1);
            }
            float dt = Game.LastFrameTime;
            float turn = 0f, tilt = 0f, scale = 1f;
            if (!menuOpen)
            {
                ReadInput(dt, out turn, out tilt, out scale);
            }
            if (HidesHud)
            {
                Function.Call(Hash.HIDE_HUD_AND_RADAR_THIS_FRAME);
            }
            if (resetting && (turn != 0f || tilt != 0f || scale != 1f))
            {
                resetting = false;
            }
            if (resetting && Shot != CarShot.Automatic)
            {
                EaseReset(car, dt);
            }
            if (isFixed)
            {
                fixedYawOffset = CarShots.Wrap(fixedYawOffset + turn);
                fixedPitchOffset = Clamp(fixedPitchOffset + tilt, -60f, 60f);
                fixedZoom = Clamp(fixedZoom * scale, MinFov / fixedFov, MaxFov / fixedFov);
                // Automatic holds its shot while fixed, and cuts a second after.
                autoEnd = Math.Max(autoEnd, Game.GameTime + 1000);
                PlaceFixed(car, dt);
            }
            else
            {
                if (Shot == CarShot.Automatic)
                {
                    if (Game.GameTime >= autoEnd)
                    {
                        PickAutomatic();
                    }
                }
                else
                {
                    ShotOffsets o = OffsetsOf(Shot);
                    o.Yaw = CarShots.Wrap(o.Yaw + turn);
                    if ((Shot == CarShot.Drone || Shot == CarShot.FrontDrone) && motion.Style == DroneStyle.Height)
                    {
                        // Straight up and down: with Flying, up dives, as the other flying styles; with Camera, as the
                        // orbiting shots.
                        o.Height = Clamp(o.Height + tilt * HeightPerDegree * (motion.DroneFly ? 1f : -1f), MinHeight, MaxHeight);
                    }
                    else
                    {
                        o.Pitch = Clamp(o.Pitch + tilt, MinOffsetPitch, MaxOffsetPitch);
                    }
                    o.Zoom = Clamp(o.Zoom * scale, MinZoom, MaxZoom);
                    offsets[Shot] = o;
                }
                Place(car, dt);
            }
            if (ShotNamesShown && Game.GameTime < labelEnd)
            {
                label.Draw();
            }
        }

        bool startedByReplay;

        /// <summary>A replay starting: the camera turns on, with its current shot, while the module is on.</summary>
        public void StartForReplay(Vehicle car)
        {
            if (On && !Active && car != null && car.Exists())
            {
                Start(car);
                startedByReplay = Active;
            }
        }

        /// <summary>A replay ending: the camera turns off if the replay turned it on.</summary>
        public void EndReplay()
        {
            if (startedByReplay)
            {
                Stop(true);
            }
            startedByReplay = false;
        }

        public void Dispose()
        {
            Stop(false);
            DestroyCam(ref fadingCam);
            GiveButtonBack();
        }

        void Start(Vehicle car)
        {
            if (fadingCam != 0)
            {
                DestroyCam(ref fadingCam);
            }
            cam = Function.Call<int>(Hash.CREATE_CAM_WITH_PARAMS, "DEFAULT_SCRIPTED_CAMERA", 0f, 0f, 0f, 0f, 0f, 0f, CarShots.Fov, false, 2);
            if (cam == -1)
            {
                cam = 0;
                return;
            }
            SetShot(Shot, false);
            Place(car, 0f);
            Function.Call(Hash.SET_CAM_ACTIVE, cam, true);
            Function.Call(Hash.RENDER_SCRIPT_CAMS, true, true, BlendMs, true, false, 0);
            ShowLabel();
        }

        /// <summary>Back to the game's camera, blended or at once; the camera is destroyed after the blend.</summary>
        void Stop(bool blend)
        {
            isFixed = false;
            labelEnd = 0;
            if (cam == 0)
            {
                return;
            }
            Function.Call(Hash.RENDER_SCRIPT_CAMS, false, blend, BlendMs, true, false, 0);
            if (blend)
            {
                DestroyCam(ref fadingCam);
                fadingCam = cam;
                fadingEnd = Game.GameTime + BlendMs;
                cam = 0;
            }
            else
            {
                DestroyCam(ref cam);
            }
        }

        /// <summary>Cuts to another of Automatic's shots from the shot list, for a random time.</summary>
        void PickAutomatic()
        {
            var pool = new List<CarShot>(Array.FindAll(AutomaticShots, s => shots.Contains(s)));
            if (pool.Count == 0)
            {
                pool.AddRange(AutomaticShots);
            }
            if (pool.Count > 1)
            {
                pool.Remove(autoShot);
            }
            autoShot = pool[random.Next(pool.Count)];
            motion.Restart(random);
            distance = -1f;
            autoEnd = Game.GameTime + (int)((autoMinTime + (float)random.NextDouble() * (autoMaxTime - autoMinTime)) * 1000f);
        }

        void ShowLabel()
        {
            label.Caption = ShotNames[(int)Shot];
            labelEnd = Game.GameTime + LabelMs;
        }

        void GiveButtonBack()
        {
            if (buttonTaken)
            {
                Function.Call(Hash.SET_CINEMATIC_BUTTON_ACTIVE, true);
                buttonTaken = false;
            }
        }

        static void DestroyCam(ref int handle)
        {
            if (handle != 0 && Function.Call<bool>(Hash.DOES_CAM_EXIST, handle))
            {
                Function.Call(Hash.SET_CAM_ACTIVE, handle, false);
                Function.Call(Hash.DESTROY_CAM, handle, false);
            }
            handle = 0;
        }

        ShotOffsets OffsetsOf(CarShot shot) => offsets.TryGetValue(shot, out ShotOffsets o) ? o : ShotOffsets.None;

        /// <summary>This frame's turn and tilt from the mouse or right stick, deg, and zoom from the wheel and keys, as a factor.</summary>
        void ReadInput(float dt, out float turn, out float tilt, out float scale)
        {
            float x = GameApi.GetControlValue(Control.LookLeftRight), y = GameApi.GetControlValue(Control.LookUpDown);
            scale = 1f;
            if (Game.LastInputMethod == InputMethod.GamePad)
            {
                x = Math.Abs(x) < StickDeadZone ? 0f : x;
                y = Math.Abs(y) < StickDeadZone ? 0f : y;
                turn = -x * stickSpeed * dt;
                tilt = -y * stickSpeed * dt;
                if (PadDistance && GameApi.IsControlHeld(Control.ScriptPadUp))
                {
                    scale /= (float)Math.Exp(zoomSpeed * dt);
                }
                if (PadDistance && GameApi.IsControlHeld(Control.ScriptPadDown))
                {
                    scale *= (float)Math.Exp(zoomSpeed * dt);
                }
            }
            else
            {
                turn = -x * mouseSpeed;
                tilt = -y * mouseSpeed;
                if (JustPressed(Control.CursorScrollUp))
                {
                    scale /= WheelStep;
                }
                if (JustPressed(Control.CursorScrollDown))
                {
                    scale *= WheelStep;
                }
            }
            if (IsKeyHeld(CloserKey))
            {
                scale /= (float)Math.Exp(zoomSpeed * dt);
            }
            if (IsKeyHeld(FartherKey))
            {
                scale *= (float)Math.Exp(zoomSpeed * dt);
            }
        }

        /// <summary>Puts the camera where the shot wants it, in front of what is in the way.</summary>
        void Place(Vehicle car, float dt)
        {
            if (car.Handle != dimsHandle)
            {
                car.Model.GetDimensions(out carMin, out carMax);
                dimsHandle = car.Handle;
            }
            Vector3 rotation = Function.Call<Vector3>(Hash.GET_ENTITY_ROTATION, car, 2);
            var pose = new CarPose
            {
                Position = car.Position,
                Velocity = car.Velocity,
                Up = car.UpVector,
                Heading = rotation.Z,
                Pitch = rotation.X,
                Roll = rotation.Y,
                Min = carMin,
                Max = carMax,
            };
            if (Shot == CarShot.Free && !offsets.ContainsKey(CarShot.Free))
            {
                // Free starts behind the car, then holds that direction in the world.
                offsets[CarShot.Free] = new ShotOffsets { Yaw = rotation.Z, Zoom = 1f };
            }
            bool automatic = Shot == CarShot.Automatic;
            ShotPose shot = motion.Compute(automatic ? autoShot : Shot, pose, automatic ? ShotOffsets.None : OffsetsOf(Shot), dt);
            // Collision pulls the camera in toward the pivot, along the view or from where the shot placed it.
            Vector3 back = shot.Placed ? shot.Position - shot.Pivot : -CarShots.Forward(shot.Heading, shot.Pitch);
            back = back.Length() < 0.01f ? -CarShots.Forward(shot.Heading, shot.Pitch) : Vector3.Normalize(back);
            if (shot.Placed && distance >= 0f)
            {
                PlaceFlying(shot, car);
                return;
            }
            // Never closer than the car's own body, when the pivot is inside it.
            float least = Math.Max(Math.Min(MinDistance, shot.Distance), OutOfCar(car, shot.Pivot, back));
            float allowed = Math.Max(least, Clearance(shot.Pivot, back, shot.Distance, car, shot.Low));
            distance = distance < 0f || allowed < distance
                ? allowed
                : distance + (allowed - distance) * (1f - (float)Math.Exp(-CollisionRelease * dt));
            Vector3 position = AboveGround(shot.Pivot + back * distance, shot.Pivot, car);
            if (shot.Placed)
            {
                // A drone's first frame: in the clear toward the car, and from there on it flies.
                motion.BlockDrone(position, Vector3.Zero);
            }
            Set(position, shot.Heading, shot.Pitch, shot.Roll, shot.Fov);
        }

        /// <summary>
        /// A drone collides only where it flies, as a real one: from its last place to its next, not with what is between it
        /// and the car, which can come into view in front of it.
        /// </summary>
        void PlaceFlying(ShotPose shot, Vehicle car)
        {
            Vector3 position = shot.Position;
            Vector3 move = position - lastPosition;
            float length = move.Length();
            int now = Game.GameTime;
            bool blocked = false;
            if (length > 0.001f && now >= passThroughEnd)
            {
                Vector3 dir = move / length;
                RaycastResult hit = World.Raycast(lastPosition, position + dir * CameraRadius, Solid, null);
                if (hit.DidHit)
                {
                    position = lastPosition + dir * Math.Max(0f, (hit.HitPosition - lastPosition).Length() - CameraRadius);
                    motion.BlockDrone(position, hit.SurfaceNormal);
                    blocked = true;
                }
            }
            // Stuck: held back from where it's flying to for a while, so it passes through what holds it until it catches up.
            float gap = (motion.DroneTarget - position).Length();
            stuckTime = blocked && gap > StuckGap ? stuckTime + Game.LastFrameTime : Math.Max(0f, stuckTime - Game.LastFrameTime);
            if (stuckTime > StuckTime)
            {
                stuckTime = 0f;
                passThroughEnd = now + MaxPassThroughMs;
            }
            else if (now < passThroughEnd && gap < CaughtUpGap)
            {
                passThroughEnd = 0;
            }
            Vector3 raised = AboveGround(position, shot.Pivot, car);
            if (raised.Z != position.Z)
            {
                motion.BlockDrone(raised, Vector3.WorldUp);
            }
            Set(raised, shot.Heading, shot.Pitch, shot.Roll, shot.Fov);
        }

        /// <summary>
        /// How far the camera can go from the pivot along back, up to full: a center ray and four around it at CameraRadius,
        /// less CollisionGap; with low, none below. Hits the map, objects, and vehicles other than the car.
        /// </summary>
        static float Clearance(Vector3 pivot, Vector3 back, float full, Vehicle car, bool low)
        {
            Vector3 right = Vector3.Cross(back, Vector3.WorldUp);
            right = right.Length() < 0.01f ? Vector3.WorldEast : Vector3.Normalize(right);
            Vector3 up = Vector3.Cross(right, back);
            float clear = full;
            for (int i = 0; i < (low ? 4 : 5); i++)
            {
                Vector3 start = pivot + (i == 1 ? right : i == 2 ? -right : i == 3 ? up : i == 4 ? -up : Vector3.Zero) * CameraRadius;
                RaycastResult hit = World.Raycast(start, start + back * full, Solid, car);
                if (hit.DidHit)
                {
                    clear = Math.Min(clear, (hit.HitPosition - start).Length() - CollisionGap);
                }
            }
            return clear;
        }

        /// <summary>
        /// Distance from a pivot inside the car's bounding box, along back, to just outside the box; 0 when the pivot is
        /// outside it.
        /// </summary>
        float OutOfCar(Vehicle car, Vector3 pivot, Vector3 back)
        {
            Vector3 right = car.RightVector, forward = car.ForwardVector, up = car.UpVector;
            Vector3 offset = pivot - car.Position;
            float[] p = { Vector3.Dot(offset, right), Vector3.Dot(offset, forward), Vector3.Dot(offset, up) };
            float[] d = { Vector3.Dot(back, right), Vector3.Dot(back, forward), Vector3.Dot(back, up) };
            float[] min = { carMin.X - CarMargin, carMin.Y - CarMargin, carMin.Z - CarMargin };
            float[] max = { carMax.X + CarMargin, carMax.Y + CarMargin, carMax.Z + CarMargin };
            float exit = float.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                if (p[i] < min[i] || p[i] > max[i])
                {
                    return 0f;
                }
                if (Math.Abs(d[i]) > 1e-4f)
                {
                    exit = Math.Min(exit, ((d[i] > 0f ? max[i] : min[i]) - p[i]) / d[i]);
                }
            }
            return exit == float.MaxValue ? 0f : exit + CollisionGap;
        }

        /// <summary>
        /// The position, raised to GroundClearance above the ground under it where it's lower. The ray starts no higher than
        /// just above the pivot, so a ceiling over the car, as in a tunnel, isn't taken for ground.
        /// </summary>
        static Vector3 AboveGround(Vector3 position, Vector3 pivot, Vehicle car)
        {
            Vector3 top = new Vector3(position.X, position.Y, Math.Max(position.Z, pivot.Z) + 0.5f);
            RaycastResult hit = World.Raycast(top, position - Vector3.WorldUp * 1f, IntersectFlags.Map, car);
            if (hit.DidHit && position.Z < hit.HitPosition.Z + GroundClearance)
            {
                position.Z = hit.HitPosition.Z + GroundClearance;
            }
            return position;
        }

        /// <summary>Keeps the camera at its world position, turning smoothly toward the car.</summary>
        void PlaceFixed(Vehicle car, float dt)
        {
            // Glides to a stop, as a drone braking, unless it would hit something.
            Vector3 step = fixedVelocity * dt;
            if (step.Length() > 0.001f)
            {
                if (World.Raycast(fixedPosition, fixedPosition + step + Vector3.Normalize(step) * CameraRadius, Solid, car).DidHit)
                {
                    fixedVelocity = Vector3.Zero;
                }
                else
                {
                    fixedPosition += step;
                    fixedVelocity *= (float)Math.Exp(-FixedBrake * dt);
                }
            }
            fixedRoll *= (float)Math.Exp(-FixedLevel * dt);
            Vector3 to = car.Position + new Vector3(0f, 0f, carMax.Z + 0.2f) - fixedPosition;
            float length = to.Length();
            if (length > 0.01f)
            {
                float k = 1f - (float)Math.Exp(-FixedFollow * dt);
                float heading = (float)(Math.Atan2(-to.X, to.Y) * 180.0 / Math.PI);
                float pitchTo = (float)(Math.Asin(Clamp(to.Z / length, -1f, 1f)) * 180.0 / Math.PI);
                fixedHeading = CarShots.Wrap(fixedHeading + CarShots.Wrap(heading - fixedHeading) * k);
                fixedPitch += (pitchTo - fixedPitch) * k;
            }
            Set(fixedPosition, fixedHeading + fixedYawOffset, Clamp(fixedPitch + fixedPitchOffset, -89f, 89f), fixedRoll, fixedFov * fixedZoom);
        }

        void Set(Vector3 position, float heading, float pitch, float roll, float fov)
        {
            int now = Game.GameTime;
            if (!isFixed && now < reattachEnd)
            {
                // Smoothstep from where world-fixed left the camera.
                float s = (float)(now - reattachStart) / (reattachEnd - reattachStart);
                s = s * s * (3f - 2f * s);
                position = reattachPosition + (position - reattachPosition) * s;
                heading = reattachHeading + CarShots.Wrap(heading - reattachHeading) * s;
                pitch = reattachPitch + (pitch - reattachPitch) * s;
                roll = reattachRoll + (roll - reattachRoll) * s;
                fov = reattachFov + (fov - reattachFov) * s;
            }
            float dt = Game.LastFrameTime;
            if (dt > 0f)
            {
                cameraVelocity = (position - lastPosition) / dt;
                // A cut or the first frame isn't a speed.
                if (cameraVelocity.Length() > 100f)
                {
                    cameraVelocity = Vector3.Zero;
                }
            }
            lastPosition = position;
            lastHeading = CarShots.Wrap(heading);
            lastPitch = pitch;
            lastRoll = roll;
            lastFov = fov;
            Function.Call(Hash.SET_CAM_COORD, cam, position.X, position.Y, position.Z);
            Function.Call(Hash.SET_CAM_ROT, cam, pitch, roll, lastHeading, 2);
            Function.Call(Hash.SET_CAM_FOV, cam, fov);
        }

        static T Parse<T>(string text, T fallback) where T : struct
        {
            return Enum.TryParse(text.Trim().Replace(" ", ""), true, out T value) && Enum.IsDefined(typeof(T), value) ? value : fallback;
        }

        static bool JustPressed(Control control) => Function.Call<bool>(Hash.IS_DISABLED_CONTROL_JUST_PRESSED, 0, (int)control);

        static bool IsKeyHeld(Keys key) => key != Keys.None && Game.IsKeyPressed(key & Keys.KeyCode);

        static float Clamp(float value, float min, float max) => CarShots.Clamp(value, min, max);
    }
}
