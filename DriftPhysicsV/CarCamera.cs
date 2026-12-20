// Car Camera: a script camera for car shots, on the game's cinematic buttons. Plan: references/car-camera-plan.md.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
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
        /// <summary>How long after the camera stops the game's push-in flash is stopped, ms.</summary>
        const int PushInStopMs = 1500;
        const Hash AnimPostFxIsRunning = (Hash)0x36AD3E690DA5ACEB;
        /// <summary>
        /// Screen effects the game plays on a cut into first person, as when the view goes back to a first-person game camera;
        /// DISABLE_FIRST_PERSON_FLASH_EFFECT_THIS_UPDATE doesn't hold them off there.
        /// </summary>
        static readonly string[] PushInEffects = { "CamPushInNeutral", "CamPushInMichael", "CamPushInFranklin", "CamPushInTrevor" };
        /// <summary>How long the shot's name shows after a change, ms.</summary>
        const int LabelMs = 1500;
        const float MinOffsetPitch = -70f, MaxOffsetPitch = 60f, MinZoom = 0.25f, MaxZoom = 3f;
        /// <summary>Replays: camera sideways and up and down, m/s at full input, and the most, m.</summary>
        const float SlideSpeed = 3f, MaxSlide = 10f;
        /// <summary>
        /// Manual drone: how fast it reaches the speed it's given, 1/s; turn rate, deg/s; height for each unit of the log of
        /// the distance input, m; and climbing speed, as a share of the top speed.
        /// </summary>
        const float ManualResponse = 2f, ManualTurn = 90f, ManualLift = 4f, ManualClimbShare = 0.4f;
        /// <summary>Manual drone: the triggers' camera tilt, deg/s; and how fast its turn and tilt follow the player's, 1/s.</summary>
        const float ManualTiltSpeed = 45f, ManualAimRate = 6f;
        /// <summary>Manual drone holding its speed: how fast full stick speeds it up or slows it down, m/s².</summary>
        const float ManualHoldAccel = 15f;
        /// <summary>
        /// Manual drone's catch-up: its place, this far behind the car's length, m, and at this angle above it, deg, negative;
        /// the rate it closes the gap, 1/s, and the most it closes at, m/s; how fast it turns to the car, 1/s; how close counts
        /// as there, m; and the longest it flies before it's put there, s.
        /// </summary>
        const float CatchDistance = 6f, CatchPitch = -18f, CatchRate = 3f, CatchMaxSpeed = 150f, CatchAimRate = 8f, CatchDone = 2f, CatchMaxTime = 4f;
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
        /// <summary>Rate the camera follows a change of the shot's distance, 1/s.</summary>
        const float DistanceRate = 4f;
        const float StickDeadZone = 0.1f;
        /// <summary>Rate a world-fixed camera turns toward the car, 1/s.</summary>
        const float FixedFollow = 5f;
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

        public static readonly string[] ShotNames = { "Free", "Locked", "Chase", "Low chase", "Front", "Side", "Orbit", "High", "Dash cam", "Rear bumper cam", "Pole cam", "Door cam", "Drone", "Front drone", "Manual drone", "Automatic" };
        static readonly CarShot[] AutomaticShots = { CarShot.Chase, CarShot.LowChase, CarShot.Front, CarShot.Side, CarShot.Orbit, CarShot.High, CarShot.DashCam, CarShot.RearCam, CarShot.Drone, CarShot.FrontDrone };
        /// <summary>1.7.0's shot list, with every shot; PoleCam is added to it after RearCam.</summary>
        static readonly CarShot[] ShotsBeforePoleCam =
        {
            CarShot.Free, CarShot.Locked, CarShot.Chase, CarShot.LowChase, CarShot.Front, CarShot.Side, CarShot.Orbit, CarShot.High,
            CarShot.DashCam, CarShot.RearCam, CarShot.Drone, CarShot.FrontDrone, CarShot.ManualDrone, CarShot.Automatic,
        };

        /// <summary>Shot list with every shot before DoorCam; DoorCam is added to it after PoleCam.</summary>
        static readonly CarShot[] ShotsBeforeDoorCam =
        {
            CarShot.Free, CarShot.Locked, CarShot.Chase, CarShot.LowChase, CarShot.Front, CarShot.Side, CarShot.Orbit, CarShot.High,
            CarShot.DashCam, CarShot.RearCam, CarShot.PoleCam, CarShot.Drone, CarShot.FrontDrone, CarShot.ManualDrone, CarShot.Automatic,
        };

        static readonly Control[] Disabled =
        {
            Control.VehicleCinCam, Control.VehicleLookBehind, Control.NextCamera, Control.LookLeftRight, Control.LookUpDown,
            Control.VehicleCinematicUpDown, Control.VehicleCinematicLeftRight,
            Control.WeaponWheelNext, Control.WeaponWheelPrev, Control.SelectNextWeapon, Control.SelectPrevWeapon,
            Control.VehicleSelectNextWeapon, Control.VehicleSelectPrevWeapon,
            // The number keys, which pick shots.
            Control.SelectWeaponUnarmed, Control.SelectWeaponMelee, Control.SelectWeaponHandgun, Control.SelectWeaponShotgun,
            Control.SelectWeaponSmg, Control.SelectWeaponAutoRifle, Control.SelectWeaponSniper, Control.SelectWeaponHeavy,
            Control.SelectWeaponSpecial,
        };

        /// <summary>With a gamepad, d-pad up and down are taken from the phone and character wheel for closer and farther.</summary>
        static readonly Control[] PadDistanceDisabled = { Control.Phone, Control.CharacterWheel, Control.HUDSpecial, Control.PhoneUp, Control.PhoneDown };

        /// <summary>Module on in the menu: the cinematic buttons are taken over in a car.</summary>
        public bool On { get; private set; }
        /// <summary>On for a replay with the module off in the menu: a replay of the replay cars alone.</summary>
        bool forced;
        public CarCameraHud Hud = CarCameraHud.Hidden;
        /// <summary>The shot's name shows briefly when it changes, and when the camera turns on.</summary>
        public bool ShotNamesShown = true;
        /// <summary>D-pad up and down bring the camera closer and farther, with a gamepad.</summary>
        public bool PadDistance = true;
        /// <summary>D-pad up or down has another binding, which leaves the distance to the keys; set by the script each frame.</summary>
        public bool PadTaken;
        /// <summary>The game's recording, the Rockstar Editor's, is off at all times, with its prompts.</summary>
        public bool BlockGameRecording;
        /// <summary>The camera turns back on after the game or another script's camera turns it off; only the button turns it off.</summary>
        public bool StayOn;
        /// <summary>Turned on with the button and not off since; with StayOn, the camera starts again while it's allowed.</summary>
        bool keptOn;
        /// <summary>Degrees per unit of mouse movement, and per second at full stick.</summary>
        float mouseSpeed, stickSpeed;
        /// <summary>Closer and farther keys' rate, as the factor per second.</summary>
        float zoomSpeed;
        public Keys CloserKey, FartherKey;
        /// <summary>Key and gamepad buttons that turn the camera on or off in place of the game's cinematic button; None and empty for that button.</summary>
        public Keys ToggleKey;
        public Control[] TogglePad = Array.Empty<Control>();
        bool toggleKeyHeld, togglePadHeld;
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

        int cam, fadingCam, fadingEnd, labelEnd, pushInStopEnd;
        /// <summary>Motion blur was put on the camera, and goes back to 0 when it ends.</summary>
        bool blurSet;
        bool buttonTaken;
        int dimsHandle;
        Vector3 carMin, carMax;
        float wheelbase, trackWidth;
        /// <summary>Camera's near clip when made, m, and whether TestNearClip has changed it.</summary>
        float defaultNearClip;
        bool nearClipSet;
        /// <summary>
        /// Dash cam's place in the car's frame: up the windshield from its middle, and back along its slope, or near the top of
        /// the box ahead of its middle.
        /// </summary>
        Vector3 dashMount;
        /// <summary>How far above the windshield's middle the dash cam is, and behind it, m; DashUp and DashBack.</summary>
        float dashUp = 0.15f, dashBack = 0.08f;
        /// <summary>
        /// Rear bumper cam's place in the car's frame: above the rear bumper, and ahead of its back; RearUp and
        /// RearForward, m.
        /// </summary>
        Vector3 rearMount;
        float rearUp = 0.25f, rearForward = 0.1f;
        /// <summary>
        /// Door cam's place in the car's frame, and the way out from its door, -1 left, 1 right; its door, and how far
        /// behind the door's hinge, out from it, and above the window's middle it is, m; Side, Back, Out, and Up.
        /// </summary>
        Vector3 doorMount;
        float doorOut = -1f;
        DoorSide doorSide = DoorSide.Driver;
        float doorBack = 0.9f, doorOutward = 0.15f, doorUp;
        /// <summary>Door cam's near clip, m, so the door and glass at the frame's edge aren't cut.</summary>
        const float DoorNearClip = 0.05f;
        readonly TextElement label = new TextElement("", new PointF(640f, 640f), 0.5f, Color.White, GTA.UI.Font.ChaletLondon, Alignment.Center) { Shadow = true, Outline = true };

        /// <summary>Distance the collision rays allow, eased back out; negative to take it at once.</summary>
        float distance = -1f;
        /// <summary>The shot's distance, eased both ways.</summary>
        float wanted;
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
                motion.Style = motion.DroneFly ? flyingStyle : cameraStyle;
            }
        }
        public DroneStyle CameraStyle
        {
            get => cameraStyle;
            set
            {
                cameraStyle = value == DroneStyle.Gimbal || value == DroneStyle.Height ? value : DroneStyle.Orbit;
                motion.Style = motion.DroneFly ? flyingStyle : cameraStyle;
            }
        }
        /// <summary>Debug tests on the dash cam and rear bumper cam: field of view, deg, and near clip, m; 0 for off.</summary>
        public float TestFov
        {
            get => motion.TestFov;
            set => motion.TestFov = value;
        }
        public float TestNearClip;
        /// <summary>Debug test on the dash cam and rear bumper cam: tilt, deg, up positive; NaN for off.</summary>
        public float TestTilt
        {
            get => motion.TestTilt;
            set => motion.TestTilt = value;
        }
        /// <summary>Dash cam renders for DashCam.fx's fisheye.</summary>
        public bool Fisheye
        {
            get => motion.Fisheye;
            set => motion.Fisheye = value;
        }
        /// <summary>Fisheye's field of view across the screen, deg.</summary>
        public float FisheyeFov
        {
            get => motion.FisheyeFov;
            set => motion.FisheyeFov = value;
        }
        /// <summary>Fisheye across the screen of the shot showing, deg: the dash cam's or the door cam's; 0 for none.</summary>
        public float ShownFisheyeFov => !Active || !Fisheye ? 0f
            : ShownShot == CarShot.DashCam ? motion.FisheyeFov : ShownShot == CarShot.DoorCam ? motion.DoorFisheyeFov : 0f;
        /// <summary>Door the door cam is on; the mount is found again for it.</summary>
        public DoorSide DoorSide
        {
            get => doorSide;
            set
            {
                doorSide = value;
                dimsHandle = 0;
            }
        }
        /// <summary>Debug test on every shot: the camera's motion blur, 0 to 1; NaN for off.</summary>
        public float TestMotionBlur = float.NaN;
        /// <summary>Camera's motion blur by day and at night, 0 to 1, as a longer exposure at night.</summary>
        public float MotionBlur, MotionBlurNight;
        /// <summary>Night's share at the game hour, 0 to 1, for the motion blur.</summary>
        public float Darkness;
        public DashMotion DashMotion
        {
            get => motion.DashMotion;
            set
            {
                motion.DashMotion = value;
                motion.Mount.Restart();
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
        /// <summary>Shot the camera shows; Automatic's pick in Automatic.</summary>
        public CarShot ShownShot => Shot == CarShot.Automatic ? autoShot : Shot;
        public bool HidesHud => Active && Hud != CarCameraHud.Shown;
        public bool HidesOverlay => Active && Hud == CarCameraHud.Hidden;

        public void Load(IniFile ini)
        {
            Hud = Parse(ini.GetValue("CarCamera", "Hud", "Hidden"), CarCameraHud.Hidden);
            ShotNamesShown = ini.GetValue("CarCamera", "ShotNames", true);
            PadDistance = ini.GetValue("CarCamera", "PadDistance", true);
            BlockGameRecording = ini.GetValue("CarCamera", "BlockGameRecording", false);
            StayOn = ini.GetValue("CarCamera", "StayOn", false);
            mouseSpeed = Clamp(ini.GetValue("CarCamera", "MouseSpeed", 1f), 0.1f, 5f) * 8f;
            stickSpeed = Clamp(ini.GetValue("CarCamera", "StickSpeed", 1f), 0.1f, 5f) * 120f;
            zoomSpeed = Clamp(ini.GetValue("CarCamera", "DistanceSpeed", 1f), 0.1f, 5f) * 1.5f;
            wideLens = Clamp(ini.GetValue("CarCamera", "WideLens", 1.5f), 1f, 2f);
            narrowLens = Clamp(ini.GetValue("CarCamera", "NarrowLens", 0.6f), 0.2f, 1f);
            motion.KeepFraming = ini.GetValue("CarCamera", "LensKeepsFraming", true);
            Lens = Parse(ini.GetValue("CarCamera", "Lens", "Normal"), CameraLens.Normal);
            MotionBlur = Clamp(ini.GetValue("CarCamera", "MotionBlur", 0f), 0f, 1f);
            MotionBlurNight = Clamp(ini.GetValue("CarCamera", "MotionBlurNight", 0f), 0f, 1f);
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
            manualTop = Clamp(ini.GetValue("CarCamera", "ManualDroneSpeed", 45f), 5f, 100f);
            manualInvert = ini.GetValue("CarCamera", "ManualDroneInvert", false);
            dashUp = Clamp(ini.GetValue("CarCamera", "DashUp", 0.15f), -1f, 1f);
            dashBack = Clamp(ini.GetValue("CarCamera", "DashBack", 0.08f), -1f, 1.5f);
            motion.DashFov = Clamp(ini.GetValue("CarCamera", "DashFov", 62f), 30f, 120f);
            motion.DashTilt = Clamp(ini.GetValue("CarCamera", "DashTilt", -4f), -30f, 30f);
            motion.FisheyeRenderFov = Clamp(ini.GetValue("DashCam", "FisheyeRenderFov", 95f), 60f, 120f);
            motion.FisheyeTilt = Clamp(ini.GetValue("DashCam", "FisheyeTilt", 7f), -30f, 30f);
            rearUp = Clamp(ini.GetValue("CarCamera", "RearUp", 0.25f), -1f, 1.5f);
            rearForward = Clamp(ini.GetValue("CarCamera", "RearForward", 0.1f), -1f, 1.5f);
            doorSide = Parse(ini.GetValue("DoorCam", "Side", "Driver"), DoorSide.Driver);
            doorBack = Clamp(ini.GetValue("DoorCam", "Back", 0.9f), -1f, 3f);
            doorOutward = Clamp(ini.GetValue("DoorCam", "Out", 0.15f), -0.5f, 1f);
            doorUp = Clamp(ini.GetValue("DoorCam", "Up", 0f), -1f, 1f);
            motion.DoorYaw = Clamp(ini.GetValue("DoorCam", "Yaw", 5f), -45f, 45f);
            motion.DoorTilt = Clamp(ini.GetValue("DoorCam", "Tilt", -5f), -30f, 30f);
            motion.DoorFov = Clamp(ini.GetValue("DoorCam", "Fov", 75f), 30f, 120f);
            motion.DoorFisheyeFov = Clamp(ini.GetValue("DoorCam", "FisheyeFov", 120f), 60f, 170f);
            // The mount is found again for the new numbers.
            dimsHandle = 0;
            motion.DroneBank = Clamp(ini.GetValue("CarCamera", "DroneBank", 1f), 0f, 3f) * 0.6f;
            motion.DashMotion = Parse(ini.GetValue("DashCam", "Motion", "Road"), DashMotion.Road);
            DashMount mount = motion.Mount;
            PoleFlex pole = motion.Pole;
            // Pole cam's road is the dash cam's.
            foreach (RoadModel road in new[] { mount.Road, pole.Road })
            {
                road.Scale = Clamp(ini.GetValue("DashCam", "Vibration", 1f), 0f, 3f);
                road.Roughness = Clamp(ini.GetValue("DashCam", "Roughness", 21f), 0f, 1000f);
                road.RoughGround = Clamp(ini.GetValue("DashCam", "RoughGround", 8f), 1f, 100f);
                road.CrossShare = Clamp(ini.GetValue("DashCam", "CrossShare", 3.2f), 0f, 10f);
                road.YawShare = Clamp(ini.GetValue("DashCam", "YawShare", 0.23f), 0f, 2f);
                road.SpeedExponent = Clamp(ini.GetValue("DashCam", "SpeedExponent", 0.4f), 0f, 2f);
                road.FrequencyLimit = Clamp(ini.GetValue("DashCam", "FrequencyLimit", 8f), 2f, 30f);
            }
            mount.WobbleScale = Clamp(ini.GetValue("DashCam", "Wobble", 1f), 0f, 3f);
            mount.Lever = Clamp(ini.GetValue("DashCam", "Lever", 1f), 0f, 10f);
            mount.ImpactThreshold = Clamp(ini.GetValue("DashCam", "ImpactThreshold", 20f), 1f, 200f);
            mount.ImpactKick = Clamp(ini.GetValue("DashCam", "ImpactKick", 1f), 0f, 5f);
            motion.RoadPreset = MountPreset.Load(ini, "DashCam.Road", MountPreset.Road);
            motion.TrackPreset = MountPreset.Load(ini, "DashCam.Track", MountPreset.Track);
            mount.Restart();
            motion.PoleBack = Clamp(ini.GetValue("PoleCam", "Back", 1.9f), 0.5f, 10f);
            motion.PoleUp = Clamp(ini.GetValue("PoleCam", "Up", 0.25f), -1f, 3f);
            motion.PoleTilt = Clamp(ini.GetValue("PoleCam", "Tilt", 15f), -30f, 60f);
            motion.PoleFov = Clamp(ini.GetValue("PoleCam", "Fov", 90f), CarShots.MinFov, CarShots.MaxFov);
            pole.Frequency = MountPreset.List(ini, "PoleCam", "FlexFrequency", new[] { 4.25f, 4.25f }, 0.5f, 20f);
            pole.Damping = MountPreset.List(ini, "PoleCam", "FlexDamping", new[] { 0.08f, 0.08f }, 0.02f, 3f);
            pole.Scale = Clamp(ini.GetValue("PoleCam", "Flex", 1f), 0f, 3f);
            pole.RoadScale = Clamp(ini.GetValue("PoleCam", "RoadFlex", 0.7f), 0f, 10f);
            motion.PoleFollow = Clamp(ini.GetValue("PoleCam", "ViewFollow", 2f), 0f, 20f);
            motion.PoleLevel = Clamp(ini.GetValue("PoleCam", "ViewLevel", 0.25f), 0f, 1f);
            pole.Restart();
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
            else if (SameShots(shots, ShotsBeforePoleCam))
            {
                shots.Insert(shots.IndexOf(CarShot.RearCam) + 1, CarShot.PoleCam);
            }
            if (SameShots(shots, ShotsBeforeDoorCam))
            {
                shots.Insert(shots.IndexOf(CarShot.PoleCam) + 1, CarShot.DoorCam);
            }
            CarShot shot = Parse(ini.GetValue("CarCamera", "Shot", shots[0].ToString()), shots[0]);
            SetShot(shots.Contains(shot) ? shot : shots[0], false);
            SetOn(ini.GetValue("CarCamera", "Enabled", false));
        }

        static bool SameShots(List<CarShot> list, CarShot[] other)
        {
            if (list.Count != other.Length)
            {
                return false;
            }
            for (int i = 0; i < other.Length; i++)
            {
                if (list[i] != other[i])
                {
                    return false;
                }
            }
            return true;
        }

        public void SetOn(bool on)
        {
            On = on;
            keptOn &= on;
            if (on || forced)
            {
                return;
            }
            if (held && Active)
            {
                // Stays on until the replay ends.
                forced = true;
                startedByReplay = true;
                return;
            }
            Stop(true);
            GiveButtonBack();
        }

        /// <summary>Changes the shot, starting it at its own place; a change by the player is passed to ShotChanged.</summary>
        public void SetShot(CarShot shot, bool byPlayer)
        {
            Shot = shot;
            manualFresh = true;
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
            for (int n = 0; n < shots.Count; n++)
            {
                i = ((i + step) % shots.Count + shots.Count) % shots.Count;
                if (shots[i] != CarShot.ManualDrone || InReplay)
                {
                    SetShot(shots[i], true);
                    return;
                }
            }
        }

        /// <summary>Goes to the shot at a place in the shot list, from 0; none for a place past its end, or the manual drone outside a replay.</summary>
        public void PickShot(int place)
        {
            if (place < 0 || place >= shots.Count || (shots[place] == CarShot.ManualDrone && !InReplay))
            {
                return;
            }
            SetShot(shots[place], true);
        }

        /// <summary>The car the camera films in place of the player's, while it exists, such as a replay car.</summary>
        public Vehicle Subject;

        Vehicle Target(Vehicle car) => Subject != null && Subject.Exists() ? Subject : car;

        // Replay: set by the script each frame while a replay plays, from the car's controls, which the replay frees.
        public bool InReplay { get; private set; }
        /// <summary>The cinematic button can't turn the camera off: the game's camera would show the player's car, waiting, or not the car watched.</summary>
        bool held;
        float driveForward, driveSteer, driveVertical;
        bool driveHorn;

        /// <summary>
        /// This frame's replay controls for the camera: forward and back, -1 to 1; steering, positive right; up and down,
        /// positive up; and a horn press.
        /// </summary>
        public void SetReplayInput(bool inReplay, float forward, float steer, float vertical, bool horn, bool hold)
        {
            InReplay = inReplay;
            held = inReplay && hold;
            driveForward = inReplay ? forward : 0f;
            driveSteer = inReplay ? steer : 0f;
            driveVertical = inReplay ? vertical : 0f;
            driveHorn = inReplay && horn;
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

        /// <summary>A world-fixed camera, or the manual drone locked on the car, turns to it at once this frame.</summary>
        bool cutAim;

        /// <summary>
        /// Cuts to the car at once, as after a replay's skip, rather than moving to it: the shot at its own place, with its
        /// moves kept; a world-fixed camera, or the manual drone, stays where it is.
        /// </summary>
        public void Cut()
        {
            if (!Active)
            {
                return;
            }
            motion.Cut();
            distance = -1f;
            reattachEnd = 0;
            cutAim = true;
        }

        /// <summary>Puts the shot back at its own angle and distance; or the world-fixed camera's aim on the car.</summary>
        public void Reset(Vehicle car)
        {
            if (Shot == CarShot.ManualDrone && Active)
            {
                StartCatchUp();
                return;
            }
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
                // A wide lens can put a zoom of 1 out of range; the nearest zoom in range stands in for it.
                float home = motion.ClampZoom(Shot, 1f, MinZoom, MaxZoom);
                o.Yaw = CarShots.Wrap(o.Yaw + CarShots.Wrap(yaw - o.Yaw) * k);
                o.Pitch -= o.Pitch * k;
                o.Zoom = home * (float)Math.Exp(Math.Log(o.Zoom / home) * (1f - k));
                o.Height -= o.Height * k;
                o.Side -= o.Side * k;
                o.Up -= o.Up * k;
                done = Math.Abs(CarShots.Wrap(yaw - o.Yaw)) < 0.1f && Math.Abs(o.Pitch) < 0.1f && Math.Abs(o.Zoom - home) < 0.002f
                    && Math.Abs(o.Height) < 0.02f && Math.Abs(o.Side) < 0.02f && Math.Abs(o.Up) < 0.02f;
                offsets[Shot] = done ? new ShotOffsets { Yaw = yaw, Zoom = home } : o;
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
            StopPushIn();
            if (!On && !forced)
            {
                return;
            }
            motion.Aspect = GTA.UI.Screen.AspectRatio;
            Ped player = Game.Player.Character;
            // Playing, not active: a mission's trigger loads its cutscene while the player is near, well before it plays.
            bool allowed = car != null && car.Exists() && !car.IsDead && player.IsInVehicle(car) && !player.IsDead
                && !Function.Call<bool>(Hash.IS_CUTSCENE_PLAYING) && !Function.Call<bool>(Hash.IS_PLAYER_SWITCH_IN_PROGRESS);
            CameraStopTrace.Check(null, cam, fadingCam, car);
            if (!allowed)
            {
                if (Active)
                {
                    CameraStopTrace.Check("stop: not allowed", cam, fadingCam, car);
                }
                keptOn &= StayOn;
                Stop(true);
                GiveButtonBack();
                return;
            }
            car = Target(car);
            Function.Call(Hash.SET_CINEMATIC_BUTTON_ACTIVE, false);
            buttonTaken = true;
            Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, (int)Control.VehicleCinCam, true);
            if (TogglePressed() && !menuOpen)
            {
                if (Active)
                {
                    if (!held)
                    {
                        CameraStopTrace.Check("stop: button", cam, fadingCam, car);
                        Stop(true);
                        keptOn = false;
                    }
                }
                else
                {
                    Start(car);
                    keptOn = Active;
                    CameraStopTrace.Check("start", cam, fadingCam, car);
                }
            }
            else if (!Active && StayOn && keptOn && !OtherCameraShows())
            {
                Start(car);
                CameraStopTrace.Check("start: stay on", cam, fadingCam, car);
            }
            if (!Active)
            {
                return;
            }
            // Another script's camera, such as a mission's, takes over.
            if (OtherCameraShows())
            {
                CameraStopTrace.Check("stop: other camera", cam, fadingCam, car);
                keptOn &= StayOn;
                Stop(false);
                return;
            }
            foreach (Control control in Disabled)
            {
                Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, (int)control, true);
            }
            // The manual drone takes Up and Down, and the d-pad's, from the phone too.
            if ((PadDistance && Game.LastInputMethod == InputMethod.GamePad) || (Shot == CarShot.ManualDrone && InReplay))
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
                fixedZoom = Clamp(fixedZoom * scale, CarShots.MinFov / fixedFov, CarShots.MaxFov / fixedFov);
                // Automatic holds its shot while fixed, and cuts a second after.
                autoEnd = Math.Max(autoEnd, Game.GameTime + 1000);
                PlaceFixed(car, dt);
            }
            else
            {
                if (Shot == CarShot.ManualDrone && !InReplay)
                {
                    // A replay ended on the manual drone.
                    NextShot();
                }
                if (Shot == CarShot.ManualDrone)
                {
                    FlyManual(car, dt, turn, tilt, scale);
                    if ((ShotNamesShown || noticeShown) && Game.GameTime < labelEnd)
                    {
                        label.Draw();
                    }
                    return;
                }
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
                    o.Side = Clamp(o.Side + driveSteer * SlideSpeed * dt, -MaxSlide, MaxSlide);
                    o.Up = Clamp(o.Up + driveVertical * SlideSpeed * dt, -MaxSlide, MaxSlide);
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
                    o.Zoom = motion.ClampZoom(Shot, o.Zoom * scale, MinZoom, MaxZoom);
                    offsets[Shot] = o;
                }
                Place(car, dt);
                // Tilt stops where the view does. A drone's tilt moves the drone.
                if (Shot != CarShot.Automatic && Shot != CarShot.Drone && Shot != CarShot.FrontDrone && motion.PitchExcess != 0f
                    && offsets.TryGetValue(Shot, out ShotOffsets held))
                {
                    held.Pitch -= motion.PitchExcess;
                    offsets[Shot] = held;
                }
            }
            if ((ShotNamesShown || noticeShown) && Game.GameTime < labelEnd)
            {
                label.Draw();
            }
        }

        bool startedByReplay;

        /// <summary>A replay starting: the camera turns on, with its current shot, while the module is on, or always with force.</summary>
        public void StartForReplay(Vehicle car, bool force)
        {
            if ((On || force) && !Active && car != null && car.Exists())
            {
                forced = !On;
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
            if (forced)
            {
                forced = false;
                GiveButtonBack();
            }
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
            car = Target(car);
            cam = Function.Call<int>(Hash.CREATE_CAM_WITH_PARAMS, "DEFAULT_SCRIPTED_CAMERA", 0f, 0f, 0f, 0f, 0f, 0f, CarShots.Fov, false, 2);
            if (cam == -1)
            {
                cam = 0;
                return;
            }
            defaultNearClip = Function.Call<float>(Hash.GET_CAM_NEAR_CLIP, cam);
            nearClipSet = false;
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
            pushInStopEnd = Game.GameTime + PushInStopMs;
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

        /// <summary>Stops the game's push-in flash, for a while after the camera stops.</summary>
        void StopPushIn()
        {
            PushInStopped = false;
            if (Game.GameTime >= pushInStopEnd)
            {
                return;
            }
            foreach (string effect in PushInEffects)
            {
                if (Function.Call<bool>(AnimPostFxIsRunning, effect))
                {
                    Function.Call(Hash.ANIMPOSTFX_STOP, effect);
                    PushInStopped = true;
                }
            }
        }

        /// <summary>For the camera switch trace: the push-in flash was stopped this frame.</summary>
        public bool PushInStopped { get; private set; }
        public int CamHandle => cam;
        public int FadingCamHandle => fadingCam;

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
            noticeShown = false;
        }

        /// <summary>The label shows a notice, such as the manual drone holding its speed, even with shot names off.</summary>
        bool noticeShown;

        void ShowNotice(string text)
        {
            label.Caption = text;
            labelEnd = Game.GameTime + LabelMs;
            noticeShown = true;
        }

        bool OtherCameraShows()
        {
            int rendering = Function.Call<int>(Hash.GET_RENDERING_CAM);
            return rendering != cam && rendering != fadingCam && rendering != -1 && Function.Call<bool>(Hash.DOES_CAM_EXIST, rendering);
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
                bool padDistance = PadDistance && !PadTaken;
                if (padDistance && GameApi.IsControlHeld(Control.ScriptPadUp))
                {
                    scale /= (float)Math.Exp(zoomSpeed * dt);
                }
                if (padDistance && GameApi.IsControlHeld(Control.ScriptPadDown))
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
                motion.Mount.Restart();
                motion.Pole.Restart();
                dashMount = DashMountPoint(car, carMax, out _, out _);
                WheelSpacing(car, out wheelbase, out trackWidth);
                EntityBone bumper = car.Bones["bumper_r"];
                rearMount = bumper.IsValid
                    ? new Vector3(0f, carMin.Y, car.GetPositionOffset(bumper.Position).Z) + new Vector3(0f, rearForward, rearUp)
                    : new Vector3(0f, carMin.Y + rearForward, carMin.Z + 0.5f + rearUp);
                doorMount = DoorMountPoint(car, out doorOut, out _);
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
                Mount = car.GetOffsetPosition(dashMount),
                RearMount = car.GetOffsetPosition(rearMount),
                DoorMount = car.GetOffsetPosition(doorMount),
                DoorOut = doorOut,
                Wheelbase = wheelbase,
                TrackWidth = trackWidth,
            };
            if (Shot == CarShot.Free && !offsets.ContainsKey(CarShot.Free))
            {
                // Free starts behind the car, then holds that direction in the world.
                offsets[CarShot.Free] = new ShotOffsets { Yaw = rotation.Z, Zoom = 1f };
            }
            bool automatic = Shot == CarShot.Automatic;
            CarShot current = automatic ? autoShot : Shot;
            if (current == CarShot.PoleCam
                || (current == CarShot.DashCam || current == CarShot.RearCam || current == CarShot.DoorCam) && motion.DashMotion != DashMotion.Spring)
            {
                WheelContact(car, out pose.Contact, out pose.Rough);
            }
            ShotOffsets offset = automatic ? ShotOffsets.None : OffsetsOf(Shot);
            ShotPose shot = motion.Compute(current, pose, offset, dt);
            if (offset.Side != 0f || offset.Up != 0f)
            {
                // Camera and aim point together, so the car moves off center.
                Vector3 slide = Vector3.Cross(CarShots.Forward(shot.Heading, 0f), Vector3.WorldUp) * offset.Side + Vector3.WorldUp * offset.Up;
                shot.Pivot += slide;
                shot.Position += slide;
            }
            NearClip(!shot.Inside ? 0f : TestNearClip > 0f ? TestNearClip : current == CarShot.DoorCam ? DoorNearClip : 0f);
            if (shot.Inside)
            {
                distance = -1f;
                Set(shot.Position, shot.Heading, shot.Pitch, shot.Roll, shot.Fov);
                return;
            }
            // Collision pulls the camera in toward the pivot, along the view or from where the shot placed it.
            Vector3 back = shot.Placed || shot.Attached ? shot.Position - shot.Pivot : -CarShots.Forward(shot.Heading, shot.Pitch);
            back = back.Length() < 0.01f ? -CarShots.Forward(shot.Heading, shot.Pitch) : Vector3.Normalize(back);
            if (shot.Placed && distance >= 0f)
            {
                PlaceFlying(shot, car);
                return;
            }
            // Never closer than the car's own body, when the pivot is inside it.
            float least = Math.Max(Math.Min(MinDistance, shot.Distance), OutOfCar(car, shot.Pivot, back));
            // Only a pull-in by collision eases back out; zoom eases in and out by wanted.
            bool pulledIn = distance >= 0f && distance < wanted - 0.01f;
            wanted = distance < 0f ? shot.Distance : wanted + (shot.Distance - wanted) * (1f - (float)Math.Exp(-DistanceRate * dt));
            float allowed = Math.Max(least, Clearance(shot.Pivot, back, wanted, car, shot.Low));
            distance = distance < 0f || allowed < distance || !pulledIn
                ? allowed
                : distance + (allowed - distance) * (1f - (float)Math.Exp(-CollisionRelease * dt));
            Vector3 placed = shot.Pivot + back * distance;
            Vector3 position = AboveGround(placed, shot.Pivot, car);
            if (CameraTrace.On)
            {
                PoleFlex pole = motion.Pole;
                CameraTrace.Write(dt, current, rotation.X, rotation.Y, car.Velocity.Z, pole.Bend.Z, pole.Bend.X, pole.Load.Z, pole.Load.X,
                    pole.LoadLimited, pole.BendLimited, shot.Distance, allowed, distance, least, shot.Position.Z, placed.Z, position.Z,
                    position.Z - placed.Z, shot.Pitch, shot.Roll);
            }
            if (shot.Placed)
            {
                // A drone's first frame: in the clear toward the car, and from there on it flies.
                motion.BlockDrone(position, Vector3.Zero);
            }
            Set(position, shot.Heading, shot.Pitch, shot.Roll, shot.Fov);
        }

        /// <summary>Dash cam's place in the car's frame, below the roof; its height before the roof's limit, and the limit, m.</summary>
        Vector3 DashMountPoint(Vehicle car, Vector3 max, out float unclamped, out float roof)
        {
            EntityBone screen = car.Bones["windscreen"];
            Vector3 mount = screen.IsValid
                ? car.GetPositionOffset(screen.Position) + new Vector3(0f, -dashBack, dashUp)
                : new Vector3(0f, max.Y * 0.2f - dashBack, max.Z - 0.35f + dashUp);
            mount.X = 0f;
            unclamped = mount.Z;
            roof = max.Z - 0.12f;
            mount.Z = Math.Min(mount.Z, roof);
            return mount;
        }

        /// <summary>Door cam's place in the car's frame, the way out, -1 left, 1 right, and what it was found from.</summary>
        Vector3 DoorMountPoint(Vehicle car, out float side, out string from)
        {
            bool passenger = doorSide == DoorSide.Passenger;
            EntityBone hinge = car.Bones[passenger ? "door_pside_f" : "door_dside_f"];
            Vector3? door = hinge.IsValid ? car.GetPositionOffset(hinge.Position) : (Vector3?)null;
            // The window on the door's side, by where the door is.
            bool left = door.HasValue ? door.Value.X < 0f : !passenger;
            EntityBone glass = car.Bones[left ? "window_lf" : "window_rf"];
            Vector3? window = glass.IsValid ? car.GetPositionOffset(glass.Position) : (Vector3?)null;
            from = (door.HasValue ? "door" : "box") + (window.HasValue ? " and window" : "");
            return CarShots.DoorMountPoint(door, window, carMin, carMax, passenger, doorBack, doorOutward, doorUp, out side);
        }

        /// <summary>Debug: the door cam's place in the car, m, from its origin, and what it was found from.</summary>
        public string DoorMountReport(Vehicle car)
        {
            car.Model.GetDimensions(out carMin, out carMax);
            dimsHandle = 0;
            Vector3 mount = DoorMountPoint(car, out float side, out string from);
            return string.Format(CultureInfo.InvariantCulture,
                "door cam from the {0}, {1} side: {2:0.00} m across, {3:0.00} ahead, {4:0.00} up; box {5:0.00} to {6:0.00} across",
                from, side < 0f ? "left" : "right", mount.X, mount.Y, mount.Z, carMin.X, carMax.X);
        }

        /// <summary>Debug: the dash cam's height in the car, m, against the roof's limit, and above the ground.</summary>
        public string DashMountReport(Vehicle car)
        {
            car.Model.GetDimensions(out _, out Vector3 max);
            Vector3 mount = DashMountPoint(car, max, out float unclamped, out float roof);
            float origin = Function.Call<float>(Hash.GET_ENTITY_HEIGHT_ABOVE_GROUND, car);
            string from = car.Bones["windscreen"].IsValid ? "windshield" : "box";
            return string.Format(CultureInfo.InvariantCulture,
                "dash cam from the {0}, above the car's origin: {1:0.00} m with DashUp, roof limit {2:0.00}, at {3:0.00}; {4:0.00} m above the ground",
                from, unclamped, roof, mount.Z, origin + mount.Z);
        }

        /// <summary>Camera's near clip, m; the camera's own for 0.</summary>
        void NearClip(float clip)
        {
            if (clip > 0f)
            {
                Function.Call(Hash.SET_CAM_NEAR_CLIP, cam, clip);
                nearClipSet = true;
            }
            else if (nearClipSet)
            {
                Function.Call(Hash.SET_CAM_NEAR_CLIP, cam, defaultNearClip);
                nearClipSet = false;
            }
        }

        /// <summary>Between the front and rear wheels' middles, and the front wheels, m; 0 for a car without the four wheels.</summary>
        static void WheelSpacing(Vehicle car, out float wheelbase, out float trackWidth)
        {
            var at = new Vector3[4];
            for (int i = 0; i < 4; i++)
            {
                if (!car.Bones.Contains(VehicleState.WheelBones[i]))
                {
                    wheelbase = trackWidth = 0f;
                    return;
                }
                at[i] = car.GetPositionOffset(car.Bones[VehicleState.WheelBones[i]].Position);
            }
            wheelbase = (at[0].Y + at[1].Y - at[2].Y - at[3].Y) / 2f;
            trackWidth = Math.Abs(at[1].X - at[0].X);
        }

        /// <summary>Share of the car's wheels touching the ground, and on rough ground, such as dirt, gravel, or grass.</summary>
        static void WheelContact(Vehicle car, out float contact, out float rough)
        {
            int wheels = 0, touching = 0, onRough = 0;
            for (int i = 0; i < 4; i++)
            {
                if (!car.Bones.Contains(VehicleState.WheelBones[i]))
                {
                    continue;
                }
                wheels++;
                VehicleWheel wheel = car.Wheels[VehicleState.WheelIds[i]];
                if (wheel.IsTouchingSurface)
                {
                    touching++;
                    onRough += IsRough(GameApi.GetSurfaceName(wheel)) ? 1 : 0;
                }
            }
            contact = wheels == 0 ? 1f : (float)touching / wheels;
            rough = wheels == 0 ? 0f : (float)onRough / wheels;
        }

        static readonly string[] RoughMaterials = { "Gravel", "Dirt", "Mud", "Sand", "Soil", "Clay", "Grass", "Rock", "Stone", "Cobble", "Snow", "Hay", "Bushes", "Twigs", "Leaves", "Woodchips", "Marsh", "Pothole", "Rumble" };

        /// <summary>Surface name is loose or bumpy ground; empty, as on Enhanced, is not.</summary>
        static bool IsRough(string material)
        {
            foreach (string name in RoughMaterials)
            {
                if (material.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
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

        /// <summary>Manual drone's top speed, m/s.</summary>
        float manualTop = 45f;
        /// <summary>Up on the left stick, and Up, descend, as a flight game.</summary>
        bool manualInvert;

        // Manual drone: where it is, its speed, and the way it faces and its camera's tilt, which ease toward the aim the
        // player gives; whether its aim is locked on the car; and a catch-up flight to the car, and how long it has taken.
        Vector3 manualPosition, manualVelocity;
        float manualHeading, manualPitch, manualAimHeading, manualAimPitch, manualCatchTime;
        bool manualLocked, manualFresh = true, manualCatching;
        // Manual drone holding its speed: whether it does, and the speed, forward and right as it faces, m/s.
        bool manualHold;
        float manualHoldForward, manualHoldSide;

        /// <summary>Manual drone's catch-up: flies back to the car, then the player has it again.</summary>
        void StartCatchUp()
        {
            manualCatching = true;
            manualCatchTime = 0f;
        }

        /// <summary>
        /// Flies the manual drone to a place behind and above the car, through what is in the way, aimed at the car; the
        /// player has it again once it's there, or after CatchMaxTime, when it is put there.
        /// </summary>
        void CatchUp(Vehicle car, float dt)
        {
            manualCatchTime += dt;
            Vector3 carVelocity = car.Velocity;
            float heading = carVelocity.Length() > 2f ? (float)(Math.Atan2(-carVelocity.X, carVelocity.Y) * 180.0 / Math.PI) : car.Heading;
            Vector3 roof = car.Position + new Vector3(0f, 0f, carMax.Z + 0.2f);
            Vector3 target = roof - CarShots.Forward(heading, CatchPitch) * ((carMax.Y - carMin.Y) * 0.9f + CatchDistance);
            Vector3 gap = target - manualPosition;
            if (manualCatchTime > CatchMaxTime)
            {
                manualPosition = target;
                gap = Vector3.Zero;
            }
            // Closes the gap at CatchRate, on top of the car's speed, and no faster than CatchMaxSpeed.
            Vector3 closing = gap * CatchRate;
            if (closing.Length() > CatchMaxSpeed)
            {
                closing = Vector3.Normalize(closing) * CatchMaxSpeed;
            }
            manualVelocity = carVelocity + closing;
            Vector3 next = manualPosition + manualVelocity * dt;
            manualPosition = AboveGround(next, next, car);
            Vector3 to = roof - manualPosition;
            float length = to.Length();
            if (length > 0.01f)
            {
                float k = 1f - (float)Math.Exp(-CatchAimRate * dt);
                float aimHeading = (float)(Math.Atan2(-to.X, to.Y) * 180.0 / Math.PI);
                float aimPitch = (float)(Math.Asin(Clamp(to.Z / length, -1f, 1f)) * 180.0 / Math.PI);
                manualHeading = CarShots.Wrap(manualHeading + CarShots.Wrap(aimHeading - manualHeading) * k);
                manualPitch += (aimPitch - manualPitch) * k;
            }
            manualAimHeading = manualHeading;
            manualAimPitch = manualPitch;
            if ((target - manualPosition).Length() < CatchDone)
            {
                manualCatching = false;
                // Holding speed, it keeps pace with the car.
                KeepSpeed();
            }
        }

        /// <summary>
        /// Flies the manual drone by hand, as a real drone in Mode 2, with up on the left stick climbing, or descending with
        /// ManualDroneInvert; distance input flies it up and down too, and the horn locks its aim on the car.
        /// </summary>
        void FlyManual(Vehicle car, float dt, float turn, float tilt, float scale)
        {
            if (manualFresh)
            {
                manualFresh = false;
                manualCatching = manualHold = false;
                manualPosition = lastPosition;
                manualHeading = manualAimHeading = lastHeading;
                manualPitch = manualAimPitch = lastPitch;
                manualVelocity = Vector3.Zero;
            }
            // Y, the exit button, which replays take from the game.
            if (Game.LastInputMethod == InputMethod.GamePad && JustPressed(Control.ScriptRUp))
            {
                StartCatchUp();
            }
            // Duck, X or A, holds the speed or lets it go.
            Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, (int)Control.VehicleDuck, true);
            if (JustPressed(Control.VehicleDuck))
            {
                manualHold = !manualHold;
                KeepSpeed();
                ShowNotice(manualHold ? "Holding speed" : "Speed let go");
            }
            if (manualCatching)
            {
                CatchUp(car, dt);
                Set(manualPosition, manualHeading, manualPitch, 0f, Clamp(CarShots.Fov * motion.Lens, CarShots.MinFov, CarShots.MaxFov));
                return;
            }
            if (driveHorn)
            {
                manualLocked = !manualLocked;
            }
            // Inputs, -1 to 1: forward, right, and up.
            float ahead, sideways, climb;
            if (Game.LastInputMethod == InputMethod.GamePad)
            {
                // Left stick turns and climbs, right stick flies, triggers tilt the camera.
                float x = GameApi.GetControlValue(Control.ScriptRightAxisX), y = GameApi.GetControlValue(Control.ScriptRightAxisY);
                ahead = Math.Abs(y) < StickDeadZone ? 0f : -y;
                sideways = Math.Abs(x) < StickDeadZone ? 0f : x;
                turn = -driveSteer * ManualTurn * dt;
                tilt = -driveForward * ManualTiltSpeed * dt;
            }
            else
            {
                // W, A, S, and D fly; the mouse turns and tilts; Up climbs.
                ahead = driveForward;
                sideways = driveSteer;
            }
            climb = manualInvert ? -driveVertical : driveVertical;
            if (manualLocked)
            {
                Vector3 to = car.Position + new Vector3(0f, 0f, carMax.Z + 0.2f) - manualPosition;
                float length = to.Length();
                if (length > 0.01f)
                {
                    float k = cutAim ? 1f : 1f - (float)Math.Exp(-FixedFollow * dt);
                    float heading = (float)(Math.Atan2(-to.X, to.Y) * 180.0 / Math.PI);
                    float pitchTo = (float)(Math.Asin(Clamp(to.Z / length, -1f, 1f)) * 180.0 / Math.PI);
                    manualHeading = CarShots.Wrap(manualHeading + CarShots.Wrap(heading - manualHeading) * k);
                    manualPitch += (pitchTo - manualPitch) * k;
                }
                manualAimHeading = manualHeading;
                manualAimPitch = manualPitch;
            }
            else
            {
                manualAimHeading = CarShots.Wrap(manualAimHeading + turn);
                manualAimPitch = Clamp(manualAimPitch + tilt, -89f, 89f);
                float k = 1f - (float)Math.Exp(-ManualAimRate * dt);
                manualHeading = CarShots.Wrap(manualHeading + CarShots.Wrap(manualAimHeading - manualHeading) * k);
                manualPitch += (manualAimPitch - manualPitch) * k;
            }
            float rise = dt > 0f ? (float)-Math.Log(scale) * ManualLift / dt : 0f;
            rise = Clamp(rise + climb * manualTop * ManualClimbShare, -manualTop, manualTop);
            Vector3 forward = CarShots.Forward(manualHeading, 0f);
            Vector3 right = Vector3.Cross(forward, Vector3.WorldUp);
            Vector3 want;
            if (manualHold)
            {
                // The stick speeds it up and slows it down, and it keeps the speed when let go, turning with the drone.
                manualHoldForward = Clamp(manualHoldForward + ahead * ManualHoldAccel * dt, -manualTop, manualTop);
                manualHoldSide = Clamp(manualHoldSide + sideways * ManualHoldAccel * dt, -manualTop, manualTop);
                want = forward * manualHoldForward + right * manualHoldSide + Vector3.WorldUp * rise;
            }
            else
            {
                want = (forward * ahead + right * sideways) * manualTop + Vector3.WorldUp * rise;
            }
            manualVelocity += (want - manualVelocity) * (1f - (float)Math.Exp(-ManualResponse * dt));
            Vector3 next = manualPosition + manualVelocity * dt;
            Vector3 move = next - manualPosition;
            if (move.Length() > 0.001f)
            {
                Vector3 dir = Vector3.Normalize(move);
                if (World.Raycast(manualPosition, next + dir * CameraRadius, Solid, null).DidHit)
                {
                    next = manualPosition;
                    manualVelocity = Vector3.Zero;
                    manualHoldForward = manualHoldSide = 0f;
                }
            }
            manualPosition = AboveGround(next, next, car);
            Set(manualPosition, manualHeading, manualPitch, 0f, Clamp(CarShots.Fov * motion.Lens, CarShots.MinFov, CarShots.MaxFov));
        }

        /// <summary>The speed to hold: the manual drone's own, forward and sideways as it faces.</summary>
        void KeepSpeed()
        {
            Vector3 forward = CarShots.Forward(manualHeading, 0f);
            manualHoldForward = Vector3.Dot(manualVelocity, forward);
            manualHoldSide = Vector3.Dot(manualVelocity, Vector3.Cross(forward, Vector3.WorldUp));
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
                float k = cutAim ? 1f : 1f - (float)Math.Exp(-FixedFollow * dt);
                float heading = (float)(Math.Atan2(-to.X, to.Y) * 180.0 / Math.PI);
                float pitchTo = (float)(Math.Asin(Clamp(to.Z / length, -1f, 1f)) * 180.0 / Math.PI);
                fixedHeading = CarShots.Wrap(fixedHeading + CarShots.Wrap(heading - fixedHeading) * k);
                fixedPitch += (pitchTo - fixedPitch) * k;
            }
            // Tilt stops where the view does.
            fixedPitchOffset = Clamp(fixedPitchOffset, -89f - fixedPitch, 89f - fixedPitch);
            Set(fixedPosition, fixedHeading + fixedYawOffset, fixedPitch + fixedPitchOffset, fixedRoll, fixedFov * fixedZoom);
        }

        void Set(Vector3 position, float heading, float pitch, float roll, float fov)
        {
            // Every place the camera is put ends here, so a cut lasts the one frame.
            cutAim = false;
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
            float blur = float.IsNaN(TestMotionBlur) ? MotionBlur + (MotionBlurNight - MotionBlur) * Darkness : TestMotionBlur;
            if (blur > 0f || blurSet)
            {
                Function.Call(Hash.SET_CAM_MOTION_BLUR_STRENGTH, cam, blur);
                blurSet = blur > 0f;
            }
        }

        static T Parse<T>(string text, T fallback) where T : struct
        {
            return Enum.TryParse(text.Trim().Replace(" ", ""), true, out T value) && Enum.IsDefined(typeof(T), value) ? value : fallback;
        }

        static bool JustPressed(Control control) => Function.Call<bool>(Hash.IS_DISABLED_CONTROL_JUST_PRESSED, 0, (int)control);

        /// <summary>
        /// A press that turns the camera on or off: ToggleKey, TogglePad with a gamepad as last input, or the game's
        /// cinematic button for an input with neither.
        /// </summary>
        bool TogglePressed()
        {
            bool pad = Game.LastInputMethod == InputMethod.GamePad;
            bool key = ToggleKey != Keys.None && Nitro.IsKeyHeld(ToggleKey);
            bool buttons = PadInput.Counts(TogglePad);
            bool pressed = (key && !toggleKeyHeld) || (pad && buttons && !togglePadHeld);
            toggleKeyHeld = key;
            togglePadHeld = buttons;
            bool gameButton = pad ? TogglePad.Length == 0 : ToggleKey == Keys.None;
            return pressed || (gameButton && JustPressed(Control.VehicleCinCam));
        }

        static bool IsKeyHeld(Keys key) => key != Keys.None && Game.IsKeyPressed(key & Keys.KeyCode);

        static float Clamp(float value, float min, float max) => CarShots.Clamp(value, min, max);
    }
}
