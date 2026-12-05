// Car Camera: a script camera for car shots, on the game's cinematic buttons. Plan: references/car-camera-plan.md.

using System;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;
using Control = GTA.Control;

namespace DriftPhysics
{
    /// <summary>What shows while the camera is on: Hidden hides the game's HUD and radar and DriftPhysicsV's overlay.</summary>
    enum CarCameraHud { Hidden, OverlayOnly, Shown }

    /// <summary>
    /// Takes over the game's cinematic buttons while on: a tap turns the camera on or off. The free view orbits the car with
    /// the mouse or right stick and holds its angle and distance; moves and zoom are kept until reset or a script reload.
    /// The fix key holds the camera still in the world, turning to follow the car, until pressed again or the next shot.
    /// </summary>
    sealed class CarCamera
    {
        const int BlendMs = 300;
        const float Fov = 50f;
        const float MinPitch = -70f, MaxPitch = 20f, MinZoom = 0.35f, MaxZoom = 3f;
        /// <summary>Zoom factor for each step of the mouse wheel.</summary>
        const float WheelStep = 1.1f;
        /// <summary>Gap kept between the camera and what the collision ray hits, m, and the closest the camera comes.</summary>
        const float CollisionGap = 0.3f, MinDistance = 0.8f;
        /// <summary>Radius of the camera against walls and vehicles, m: rays at this distance around the center one.</summary>
        const float CameraRadius = 0.35f;
        const IntersectFlags Solid = IntersectFlags.Map | IntersectFlags.Objects | IntersectFlags.Vehicles;
        /// <summary>Rate the camera moves back out after a collision pulled it in, 1/s.</summary>
        const float CollisionRelease = 4f;
        const float StickDeadZone = 0.1f;
        /// <summary>Free view's angle above the car at the start and after a reset, deg; negative looks down.</summary>
        const float DefaultPitch = -8f;
        /// <summary>Rate a world-fixed camera turns toward the car, 1/s; and its FOV limits, deg.</summary>
        const float FixedFollow = 5f, MinFov = 8f, MaxFov = 90f;

        static readonly Control[] Disabled =
        {
            Control.VehicleCinCam, Control.VehicleLookBehind, Control.LookLeftRight, Control.LookUpDown,
            Control.VehicleCinematicUpDown, Control.VehicleCinematicLeftRight,
            Control.WeaponWheelNext, Control.WeaponWheelPrev, Control.SelectNextWeapon, Control.SelectPrevWeapon,
            Control.VehicleSelectNextWeapon, Control.VehicleSelectPrevWeapon,
        };

        /// <summary>Module on in the menu: the cinematic buttons are taken over in a car.</summary>
        public bool On { get; private set; }
        public bool FreeTurnsWithCar { get; private set; } = true;
        public CarCameraHud Hud = CarCameraHud.Hidden;
        /// <summary>Degrees per unit of mouse movement, and per second at full stick.</summary>
        float mouseSpeed, stickSpeed;
        /// <summary>Zoom keys' rate, as the factor per second.</summary>
        float zoomSpeed;
        public Keys ZoomInKey, ZoomOutKey;

        int cam, fadingCam, fadingEnd;
        bool buttonTaken;
        int dimsHandle;
        Vector3 carMin, carMax;

        // Free view: yaw from the car's heading when it turns with the car, else a world heading; pitch; zoom on the
        // distance; and the distance the collision ray allows, eased back out.
        float yaw, pitch = DefaultPitch, zoom = 1f, distance = -1f;
        /// <summary>Where the camera was last placed, and the way it looked.</summary>
        Vector3 lastPosition;
        float lastHeading, lastPitch;

        // World-fixed: position, the aim that follows the car, the player's turn of the aim away from the car, and zoom on
        // the FOV.
        bool isFixed;
        Vector3 fixedPosition;
        float fixedHeading, fixedPitch, fixedYawOffset, fixedPitchOffset, fixedZoom = 1f;

        /// <summary>The camera shows this frame.</summary>
        public bool Active => cam != 0;
        public bool HidesHud => Active && Hud != CarCameraHud.Shown;
        public bool HidesOverlay => Active && Hud == CarCameraHud.Hidden;

        public void Load(IniFile ini)
        {
            FreeTurnsWithCar = ini.GetValue("CarCamera", "FreeTurnsWithCar", true);
            string hud = ini.GetValue("CarCamera", "Hud", "Hidden").Trim();
            Hud = Enum.TryParse(hud, true, out CarCameraHud h) && Enum.IsDefined(typeof(CarCameraHud), h) ? h : CarCameraHud.Hidden;
            mouseSpeed = Clamp(ini.GetValue("CarCamera", "MouseSpeed", 1f), 0.1f, 5f) * 8f;
            stickSpeed = Clamp(ini.GetValue("CarCamera", "StickSpeed", 1f), 0.1f, 5f) * 120f;
            zoomSpeed = Clamp(ini.GetValue("CarCamera", "ZoomSpeed", 1f), 0.1f, 5f) * 1.5f;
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

        /// <summary>Keeps the free view where it is on screen, in the new frame of reference.</summary>
        public void SetFreeTurnsWithCar(bool turns, Vehicle car)
        {
            if (turns != FreeTurnsWithCar && car != null && car.Exists())
            {
                yaw = Wrap(turns ? yaw - car.Heading : yaw + car.Heading);
            }
            FreeTurnsWithCar = turns;
        }

        /// <summary>Holds the camera where it is in the world, or lets it go back to the shot.</summary>
        public void ToggleFixed()
        {
            if (!Active)
            {
                return;
            }
            isFixed = !isFixed;
            if (isFixed)
            {
                fixedPosition = lastPosition;
                fixedHeading = lastHeading;
                fixedPitch = lastPitch;
                fixedYawOffset = fixedPitchOffset = 0f;
                fixedZoom = 1f;
            }
        }

        /// <summary>Puts the free view back behind the car, at its own distance; or the world-fixed camera's aim on the car.</summary>
        public void Reset(Vehicle car)
        {
            if (isFixed)
            {
                fixedYawOffset = fixedPitchOffset = 0f;
                fixedZoom = 1f;
                return;
            }
            yaw = FreeTurnsWithCar || car == null || !car.Exists() ? 0f : car.Heading;
            pitch = DefaultPitch;
            zoom = 1f;
        }

        /// <summary>Call every frame; with a menu open, the camera takes no input, so menu presses stay the menu's.</summary>
        public void Update(Vehicle car, bool menuOpen)
        {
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
            if (!menuOpen && JustPressed(Control.VehicleLookBehind))
            {
                // Milestone 1 check of the next shot control; shots come in milestone 2.
                GameApi.Notify("~b~DriftPhysicsV~w~ Car Camera: next shot.");
                isFixed = false;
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
            if (isFixed)
            {
                fixedYawOffset = Wrap(fixedYawOffset + turn);
                fixedPitchOffset = Clamp(fixedPitchOffset + tilt, -60f, 60f);
                fixedZoom = Clamp(fixedZoom * scale, MinFov / Fov, MaxFov / Fov);
                PlaceFixed(car, dt);
            }
            else
            {
                yaw = Wrap(yaw + turn);
                pitch = Clamp(pitch + tilt, MinPitch, MaxPitch);
                zoom = Clamp(zoom * scale, MinZoom, MaxZoom);
                Place(car, dt, false);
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
            cam = Function.Call<int>(Hash.CREATE_CAM_WITH_PARAMS, "DEFAULT_SCRIPTED_CAMERA", 0f, 0f, 0f, 0f, 0f, 0f, Fov, false, 2);
            if (cam == -1)
            {
                cam = 0;
                return;
            }
            Place(car, 0f, true);
            Function.Call(Hash.SET_CAM_ACTIVE, cam, true);
            Function.Call(Hash.RENDER_SCRIPT_CAMS, true, true, BlendMs, true, false, 0);
        }

        /// <summary>Back to the game's camera, blended or at once; the camera is destroyed after the blend.</summary>
        void Stop(bool blend)
        {
            isFixed = false;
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
            if (IsKeyHeld(ZoomInKey))
            {
                scale /= (float)Math.Exp(zoomSpeed * dt);
            }
            if (IsKeyHeld(ZoomOutKey))
            {
                scale *= (float)Math.Exp(zoomSpeed * dt);
            }
        }

        /// <summary>Puts the camera at the free view's angle and distance from the car, in front of what is in the way.</summary>
        void Place(Vehicle car, float dt, bool snap)
        {
            Vector3 pivot = Pivot(car);
            float length = carMax.Y - carMin.Y;
            float heading = FreeTurnsWithCar ? car.Heading + yaw : yaw;
            Vector3 forward = Forward(heading, pitch);
            float full = (length * 0.9f + 2f) * zoom;

            float allowed = Math.Max(MinDistance, Clearance(pivot, -forward, full, car));
            distance = snap || distance < 0f || allowed < distance
                ? allowed
                : distance + (allowed - distance) * (1f - (float)Math.Exp(-CollisionRelease * dt));

            Set(pivot - forward * distance, heading, pitch, Fov);
        }

        /// <summary>
        /// How far the camera can go from the pivot along back, up to full: a center ray and four around it at CameraRadius,
        /// less CollisionGap. Hits the map, objects, and vehicles other than the car.
        /// </summary>
        static float Clearance(Vector3 pivot, Vector3 back, float full, Vehicle car)
        {
            Vector3 right = Vector3.Cross(back, Vector3.WorldUp);
            right = right.Length() < 0.01f ? Vector3.WorldEast : Vector3.Normalize(right);
            Vector3 up = Vector3.Cross(right, back);
            float clear = full;
            for (int i = 0; i < 5; i++)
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

        /// <summary>Keeps the camera at its world position, turning smoothly toward the car.</summary>
        void PlaceFixed(Vehicle car, float dt)
        {
            Vector3 to = Pivot(car) - fixedPosition;
            float length = to.Length();
            if (length > 0.01f)
            {
                float k = 1f - (float)Math.Exp(-FixedFollow * dt);
                float heading = (float)(Math.Atan2(-to.X, to.Y) * 180.0 / Math.PI);
                float pitchTo = (float)(Math.Asin(Clamp(to.Z / length, -1f, 1f)) * 180.0 / Math.PI);
                fixedHeading = Wrap(fixedHeading + Wrap(heading - fixedHeading) * k);
                fixedPitch += (pitchTo - fixedPitch) * k;
            }
            Set(fixedPosition, fixedHeading + fixedYawOffset, Clamp(fixedPitch + fixedPitchOffset, -89f, 89f), Fov * fixedZoom);
        }

        /// <summary>Point above the car's roof that the camera orbits and aims at.</summary>
        Vector3 Pivot(Vehicle car)
        {
            if (car.Handle != dimsHandle)
            {
                car.Model.GetDimensions(out carMin, out carMax);
                dimsHandle = car.Handle;
            }
            return car.Position + new Vector3(0f, 0f, carMax.Z + 0.2f);
        }

        void Set(Vector3 position, float heading, float pitchDeg, float fov)
        {
            lastPosition = position;
            lastHeading = Wrap(heading);
            lastPitch = pitchDeg;
            Function.Call(Hash.SET_CAM_COORD, cam, position.X, position.Y, position.Z);
            Function.Call(Hash.SET_CAM_ROT, cam, pitchDeg, 0f, lastHeading, 2);
            Function.Call(Hash.SET_CAM_FOV, cam, fov);
        }

        /// <summary>Direction the camera looks, for a heading and pitch in degrees, as the game's rotation order 2.</summary>
        static Vector3 Forward(float heading, float pitch)
        {
            double h = heading * Math.PI / 180.0, p = pitch * Math.PI / 180.0;
            return new Vector3((float)(-Math.Sin(h) * Math.Cos(p)), (float)(Math.Cos(h) * Math.Cos(p)), (float)Math.Sin(p));
        }

        static bool JustPressed(Control control) => Function.Call<bool>(Hash.IS_DISABLED_CONTROL_JUST_PRESSED, 0, (int)control);

        static bool IsKeyHeld(Keys key) => key != Keys.None && Game.IsKeyPressed(key & Keys.KeyCode);

        static float Wrap(float degrees)
        {
            degrees %= 360f;
            return degrees > 180f ? degrees - 360f : degrees < -180f ? degrees + 360f : degrees;
        }

        static float Clamp(float value, float min, float max) => Math.Max(min, Math.Min(max, value));
    }
}
