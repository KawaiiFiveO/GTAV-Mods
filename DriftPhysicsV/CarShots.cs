// Car Camera's shots: where each puts the camera around the car, without game calls. Plan: references/car-camera-plan.md.

using System;
using GTA.Math;

namespace DriftPhysics
{
    enum CarShot { Free, Locked, Chase, LowChase, Front, Side, Orbit, High, DashCam, RearCam, PoleCam, DoorCam, Drone, FrontDrone, ManualDrone, Automatic }

    /// <summary>Locked shot: Level keeps the horizon level; Fixed tilts with the car; Damped tilts through a spring.</summary>
    enum LockedTilt { Level, Fixed, Damped }

    enum ShotSide { Left, Right }

    /// <summary>Door the door cam is on: the driver's, or the passenger's.</summary>
    enum DoorSide { Driver, Passenger }

    /// <summary>Lens on every shot: Wide and Narrow scale its field of view by the INI's factors.</summary>
    enum CameraLens { Normal, Wide, Narrow }
    /// <summary>
    /// How the drone stays on the car. With flying control: Locked aims at the car; Partial tilts the view only part of the
    /// way. With camera control: Orbit swings the drone around the car, aimed at it; Gimbal tilts the view alone, with the
    /// drone at its own height. Height, with either: up and down raise and lower the drone straight, aimed at the car.
    /// </summary>
    enum DroneStyle { Locked, Partial, Orbit, Gimbal, Height }

    /// <summary>The car this frame, as the shots need it.</summary>
    struct CarPose
    {
        public Vector3 Position, Velocity, Up;
        /// <summary>Rotation in degrees, as the game's rotation order 2.</summary>
        public float Heading, Pitch, Roll;
        /// <summary>Model's bounding box, from its origin.</summary>
        public Vector3 Min, Max;
        /// <summary>Dash cam's place on the car, near the top of the windshield, and the rear bumper cam's and door cam's, in the world.</summary>
        public Vector3 Mount, RearMount, DoorMount;
        /// <summary>Way out from the door cam's door, across the car: -1 to its left, 1 to its right.</summary>
        public float DoorOut;
        /// <summary>Share of wheels touching the ground, and on rough ground, 0 to 1; for the dash cam's Mount motion.</summary>
        public float Contact, Rough;
        /// <summary>Between front and rear wheels, and left and right, m; 0 when unknown.</summary>
        public float Wheelbase, TrackWidth;
    }

    /// <summary>
    /// A shot's camera: it looks along Heading and Pitch at Pivot, from Distance behind it, before collision. Zoom is on
    /// Distance, or on Fov for long-lens shots.
    /// </summary>
    struct ShotPose
    {
        public Vector3 Pivot;
        public float Heading, Pitch, Roll, Distance, Fov;
        /// <summary>Near the ground: the collision rays leave out the one below the camera, which the ground would stop.</summary>
        public bool Low;
        /// <summary>Camera at Position, toward which collision pulls it to Pivot, instead of Distance back along the view.</summary>
        public bool Placed;
        public Vector3 Position;
        /// <summary>On the car itself, as the dash cam: at Position, with no collision.</summary>
        public bool Inside;
        /// <summary>Fixed to the car outside it, as the pole cam: at Position, which collision pulls in toward Pivot.</summary>
        public bool Attached;
    }

    /// <summary>The player's moves and zoom on a shot.</summary>
    struct ShotOffsets
    {
        public float Yaw, Pitch, Zoom;
        /// <summary>Drones: height added to where they fly, m.</summary>
        public float Height;
        /// <summary>During replays: the camera and its aim point moved sideways, m, positive right, and up, m.</summary>
        public float Side, Up;
        public static readonly ShotOffsets None = new ShotOffsets { Zoom = 1f };
    }

    /// <summary>Motion of each shot: springs for lag, the orbit's angle, and the drone's flight.</summary>
    sealed class CarShots
    {
        public const float Fov = 50f;
        const float MinPitch = -80f, MaxPitch = 30f;
        /// <summary>Largest step for the springs, s, so a long frame doesn't throw them.</summary>
        const float MaxStep = 0.1f;

        public LockedTilt Tilt = LockedTilt.Damped;
        /// <summary>
        /// Factor on each shot's field of view, from the lens; with KeepFraming, the camera moves closer with a wider lens and
        /// farther with a narrower one, so the car stays about the same size.
        /// </summary>
        public float Lens = 1f;
        public bool KeepFraming = true;
        /// <summary>
        /// Field of view limits of every Car Camera view, deg; and the widest frame a fisheye renders from, the game camera's
        /// limit, deg.
        /// </summary>
        public const float MinFov = 8f, MaxFov = 100f, MaxFisheyeRender = 130f;
        public ShotSide Side = ShotSide.Left;
        /// <summary>Orbit's turn rate, deg/s; Damped's rate toward the car's tilt, 1/s; and the drone's spring rate, 1/s.</summary>
        public float OrbitSpeed = 12f, DampRate = 3f, DroneRate = 3.5f;
        /// <summary>Drone's bank in turns: degrees per m/s² of sideways acceleration, and the most, deg.</summary>
        public float DroneBank = 0.6f, DroneMaxBank = 6f;
        /// <summary>
        /// Drone's control. Flying, as a flight game: right flies it right, and up dives. Camera, as the other shots: right
        /// turns the view right, and up as the game's camera.
        /// </summary>
        public bool DroneFly = true;
        /// <summary>Locked or Partial with flying control; Orbit or Gimbal with camera control.</summary>
        public DroneStyle Style = DroneStyle.Locked;
        /// <summary>Partial: share of the drone's move up or down that the view tilts with, 0 to 1.</summary>
        public float DroneAimLock = 0.5f;
        /// <summary>
        /// Dash cam and rear bumper cam: rates their view follows the car's pitch and roll, and its heading, 1/s; slow enough
        /// that the car's body moves in frame as it squats, dives, and rolls.
        /// </summary>
        public float DashRate = 8f, DashTurnRate = 14f;
        /// <summary>Dash cam and rear bumper cam's field of view, deg, and tilt, deg, up positive; DashFov and DashTilt.</summary>
        public float DashFov = 62f, DashTilt = -4f;
        const float HighFov = 32f;
        /// <summary>Debug test: dash cam and rear bumper cam's field of view in place of DashFov, deg; 0 for off.</summary>
        public float TestFov;
        /// <summary>Debug test: dash cam and rear bumper cam's tilt in place of DashTilt, deg, up positive; NaN for off.</summary>
        public float TestTilt = float.NaN;
        /// <summary>
        /// Dash cam renders for DashCam.fx's fisheye, of FisheyeFov across the screen, deg, at Aspect, width over height: at
        /// FisheyeRenderFov, deg, or wider where the fisheye would reach past its corners; tilted FisheyeTilt, deg, up positive.
        /// </summary>
        public bool Fisheye;
        public float FisheyeRenderFov = 95f, FisheyeTilt = 7f, FisheyeFov = 115f, Aspect = 16f / 9f;
        /// <summary>
        /// Door cam: field of view, deg; with the fisheye, the fisheye's across the screen, deg, rendered at its fit; aim out
        /// from the car's heading, deg; and tilt, deg, up positive.
        /// </summary>
        public float DoorFov = 75f, DoorFisheyeFov = 120f, DoorYaw = 5f, DoorTilt = -5f;
        /// <summary>Field of view added to the fisheye's fit, deg; more than the bridge's rounding to hundredths.</summary>
        const float FillMargin = 0.05f;

        float DashFovFor(bool rear) => TestFov > 0f ? TestFov
            : Fisheye && !rear ? Math.Max(FisheyeRenderFov, FisheyeFill(FisheyeFov, Aspect)) : DashFov;

        /// <summary>
        /// Smallest vertical field of view, deg, of a frame that DashCam.fx's equidistant fisheye, fisheyeFov across the
        /// screen, deg, fills to the corners at aspect, width over height; with FillMargin, at most MaxFisheyeRender.
        /// </summary>
        public static float FisheyeFill(float fisheyeFov, float aspect)
        {
            // Half the diagonal, in screen heights, and the angle the fisheye puts at the corner.
            double corner = Math.Sqrt(aspect * aspect + 1.0) / 2.0;
            double theta = corner / aspect * fisheyeFov * Math.PI / 180.0;
            // The shader shows black past 89 deg.
            if (theta >= 89.0 * Math.PI / 180.0)
            {
                return MaxFisheyeRender;
            }
            double half = Math.Atan(0.5 * Math.Tan(theta) / corner);
            return (float)Math.Min(MaxFisheyeRender, half * 360.0 / Math.PI + FillMargin);
        }

        /// <summary>The shot renders a frame for DashCam.fx's fisheye, which can be wider than MaxFov.</summary>
        bool RendersFisheye(CarShot shot) => Fisheye && (shot == CarShot.DoorCam || (shot == CarShot.DashCam && TestFov <= 0f));

        /// <summary>Widest field of view of the shot, deg.</summary>
        float MostFov(CarShot shot) => RendersFisheye(shot) ? MaxFisheyeRender : MaxFov;

        float DoorFovFor() => Fisheye ? FisheyeFill(DoorFisheyeFov, Aspect) : DoorFov;

        /// <summary>
        /// Door cam's place in the car's frame: Back behind its door's hinge, Out outward, and Up above its window's middle,
        /// m; from the car's box where it has no door bone, with the driver on the left; and the way out, -1 left, 1 right.
        /// </summary>
        public static Vector3 DoorMountPoint(Vector3? hinge, Vector3? window, Vector3 min, Vector3 max, bool passenger,
            float back, float outward, float up, out float side)
        {
            if (hinge is Vector3 door)
            {
                side = door.X < 0f ? -1f : 1f;
                float height = window is Vector3 w ? w.Z : door.Z + 0.45f;
                return new Vector3(door.X + side * outward, door.Y - back, height + up);
            }
            side = passenger ? 1f : -1f;
            float across = side < 0f ? min.X : max.X;
            return new Vector3(across, max.Y * 0.25f - back, (window?.Z ?? max.Z - 0.35f) + up);
        }

        float DashTiltFor(bool rear) => !float.IsNaN(TestTilt) ? TestTilt : Fisheye && !rear ? FisheyeTilt : DashTilt;
        /// <summary>Dash cam and rear bumper cam: Spring, or fixed to the body on Mount with a preset.</summary>
        public DashMotion DashMotion = DashMotion.Road;
        public readonly DashMount Mount = new DashMount();
        public MountPreset RoadPreset = MountPreset.Road, TrackPreset = MountPreset.Track;
        /// <summary>
        /// Pole cam: behind the car's back, m, for a 4.5 m car, scaled by length; above the roof, m; view's tilt down, deg;
        /// and field of view, deg.
        /// </summary>
        public float PoleBack = 1.9f, PoleUp = 0.25f, PoleTilt = 15f, PoleFov = 90f;
        /// <summary>
        /// Pole cam's view, as a 360 camera's reframing: rate it follows the car's heading, 1/s, 0 for fixed to the car; and
        /// share of the car's pitch and roll it levels out, 0 for fixed to the car and 1 for level.
        /// </summary>
        public float PoleFollow = 2f, PoleLevel = 0.25f;
        public readonly PoleFlex Pole = new PoleFlex();
        /// <summary>Gimbal: tilt for each degree the player moves, and the rate the view follows, 1/s.</summary>
        const float GimbalScale = 0.5f, GimbalRate = 3f;
        /// <summary>Drone's angle above the car with no moves, deg; negative looks down.</summary>
        const float DroneBasePitch = -18f;

        bool fresh = true;
        ShotSide side;
        float chaseHeading, lowHeading, frontHeading, sideHeading, highHeading, droneHeading, speedPull, orbitAngle,
            dampPitch, dampRoll, droneRoll, droneTilt, gimbalPitch, dashHeading, dashPitch, dashRoll, poleHeading;
        Vector3 dronePosition, droneVelocity;

        /// <summary>Next frame starts the shot over, at its own place. Varied: a random side and orbit angle, for cuts.</summary>
        public void Restart(Random random = null)
        {
            fresh = true;
            Mount.Restart();
            Pole.Restart();
            side = random == null ? Side : random.Next(2) == 0 ? ShotSide.Left : ShotSide.Right;
            orbitAngle = random == null ? 180f : (float)random.NextDouble() * 360f;
        }

        /// <summary>Next frame puts the shot at its own place, at once, keeping its side and orbit angle.</summary>
        public void Cut()
        {
            fresh = true;
            Mount.Restart();
            Pole.Restart();
        }

        /// <summary>Last Compute's pitch past the limits, deg, which the player's tilt is held back by.</summary>
        public float PitchExcess { get; private set; }

        public ShotPose Compute(CarShot shot, CarPose car, ShotOffsets o, float dt)
        {
            dt = Math.Min(dt, MaxStep);
            float length = car.Max.Y - car.Min.Y, width = car.Max.X - car.Min.X;
            float baseDistance = length * 0.9f + 2f;
            Vector3 up = Vector3.WorldUp;
            Vector3 roof = car.Position + up * (car.Max.Z + 0.2f);
            Vector3 ahead = Forward(car.Heading, 0f);
            float speed = car.Velocity.Length();
            float pathHeading = speed > 2f ? (float)(Math.Atan2(-car.Velocity.X, car.Velocity.Y) * 180.0 / Math.PI) : car.Heading;

            speedPull = Approach(speedPull, Math.Min(1f, speed / 50f), 1.5f, dt);
            var pose = new ShotPose { Pivot = roof, Fov = Fov, Distance = baseDistance * o.Zoom };
            switch (shot)
            {
                case CarShot.Free:
                    // Yaw is a world heading: Free doesn't turn with the car.
                    pose.Heading = o.Yaw;
                    pose.Pitch = -8f + o.Pitch;
                    break;
                case CarShot.Locked:
                    pose.Heading = car.Heading + o.Yaw;
                    pose.Pitch = -6f + o.Pitch;
                    if (Tilt == LockedTilt.Fixed)
                    {
                        pose.Pivot = car.Position + car.Up * (car.Max.Z + 0.2f);
                        pose.Pitch += car.Pitch;
                        pose.Roll = car.Roll;
                    }
                    else if (Tilt == LockedTilt.Damped)
                    {
                        dampPitch = fresh ? car.Pitch : ApproachAngle(dampPitch, car.Pitch, DampRate, dt);
                        dampRoll = fresh ? car.Roll : ApproachAngle(dampRoll, car.Roll, DampRate, dt);
                        pose.Pitch += dampPitch;
                        pose.Roll = dampRoll;
                    }
                    break;
                case CarShot.Chase:
                    chaseHeading = fresh ? car.Heading : ApproachAngle(chaseHeading, car.Heading, 3.5f, dt);
                    pose.Pivot = roof - up * 0.1f + ahead * (length * 0.25f);
                    pose.Heading = chaseHeading + o.Yaw;
                    pose.Pitch = -5f + o.Pitch;
                    pose.Distance = (baseDistance + 0.5f + speedPull * 2.5f) * o.Zoom;
                    pose.Fov = Fov + speedPull * 8f;
                    break;
                case CarShot.LowChase:
                    lowHeading = fresh ? car.Heading : ApproachAngle(lowHeading, car.Heading, 9f, dt);
                    pose.Pivot = car.Position + up * (car.Min.Z + 0.75f);
                    pose.Heading = lowHeading + o.Yaw;
                    pose.Pitch = o.Pitch;
                    pose.Distance = (length * 0.5f + 2.2f) * o.Zoom;
                    pose.Fov = 70f;
                    pose.Low = true;
                    break;
                case CarShot.Front:
                    frontHeading = fresh ? car.Heading + 180f : ApproachAngle(frontHeading, car.Heading + 180f, 5f, dt);
                    pose.Pivot = roof - up * 0.1f;
                    pose.Heading = frontHeading + o.Yaw;
                    pose.Pitch = -6f + o.Pitch;
                    pose.Distance = (baseDistance + speedPull * 3f) * o.Zoom;
                    break;
                case CarShot.Side:
                    float across = car.Heading + (side == ShotSide.Left ? -90f : 90f);
                    sideHeading = fresh ? across : ApproachAngle(sideHeading, across, 12f, dt);
                    // Slightly ahead of the middle of the car, so the whole side is in frame.
                    pose.Pivot = car.Position + ahead * (car.Max.Y * 0.15f) + up * (car.Min.Z + 0.6f);
                    pose.Heading = sideHeading + o.Yaw;
                    pose.Pitch = -2f + o.Pitch;
                    pose.Distance = (width * 0.5f + 4.2f) * o.Zoom;
                    pose.Fov = 60f;
                    pose.Low = true;
                    break;
                case CarShot.Orbit:
                    orbitAngle = Wrap(orbitAngle + OrbitSpeed * dt);
                    pose.Pivot = roof - up * 0.2f;
                    pose.Heading = car.Heading + orbitAngle + o.Yaw;
                    pose.Pitch = -12f + o.Pitch;
                    pose.Distance = (baseDistance + 1f) * o.Zoom;
                    break;
                case CarShot.High:
                    highHeading = fresh ? pathHeading : ApproachAngle(highHeading, pathHeading, 1.2f, dt);
                    pose.Pivot = car.Position + up * 0.5f;
                    pose.Heading = highHeading + o.Yaw;
                    pose.Pitch = -25f + o.Pitch;
                    pose.Distance = length * 2f + 16f;
                    pose.Fov = HighFov * o.Zoom;
                    break;
                case CarShot.DashCam:
                case CarShot.RearCam:
                case CarShot.DoorCam:
                    bool rear = shot == CarShot.RearCam, door = shot == CarShot.DoorCam;
                    // Heading turns left with positive degrees; the door cam aims out from its side.
                    float turn = rear ? 180f : door ? (car.DoorOut < 0f ? DoorYaw : -DoorYaw) : 0f;
                    float tilt = door ? DoorTilt : DashTiltFor(rear);
                    pose.Inside = true;
                    pose.Position = rear ? car.RearMount : door ? car.DoorMount : car.Mount;
                    if (DashMotion == DashMotion.Spring)
                    {
                        // Fixed to the car, with its view following the car's turn and tilt through springs. Looking back,
                        // the car's pitch and roll show reversed.
                        float facing = car.Heading + turn, sign = rear ? -1f : 1f;
                        dashHeading = fresh ? facing : ApproachAngle(dashHeading, facing, DashTurnRate, dt);
                        dashPitch = fresh ? car.Pitch * sign : ApproachAngle(dashPitch, car.Pitch * sign, DashRate, dt);
                        dashRoll = fresh ? car.Roll * sign : ApproachAngle(dashRoll, car.Roll * sign, DashRate, dt);
                        pose.Heading = dashHeading + o.Yaw;
                        pose.Pitch = dashPitch + tilt + o.Pitch;
                        pose.Roll = dashRoll;
                    }
                    else
                    {
                        Mount.Preset = DashMotion == DashMotion.Track ? TrackPreset : RoadPreset;
                        Mount.Pose(car, turn + o.Yaw, tilt + o.Pitch, car.Rough, car.Contact, dt,
                            out pose.Heading, out pose.Pitch, out pose.Roll);
                        pose.Position += car.Up * Mount.Rise;
                    }
                    pose.Pivot = pose.Position + Forward(pose.Heading, pose.Pitch);
                    pose.Fov = (door ? DoorFovFor() : DashFovFor(rear)) * o.Zoom;
                    break;
                case CarShot.PoleCam:
                    pose = PoleCam(car, length, o, dt);
                    break;
                case CarShot.Drone:
                case CarShot.FrontDrone:
                    pose = Drone(car, roof, pathHeading, baseDistance, o, dt, shot == CarShot.FrontDrone);
                    break;
            }
            fresh = false;
            if (!pose.Placed && !pose.Inside && !pose.Attached)
            {
                pose.Distance *= Framing(pose.Fov);
            }
            pose.Fov = Clamp(pose.Fov * Lens, MinFov, MostFov(shot));
            pose.Heading = Wrap(pose.Heading);
            float pitch = Clamp(pose.Pitch, MinPitch, MaxPitch);
            PitchExcess = pose.Pitch - pitch;
            pose.Pitch = pitch;
            return pose;
        }

        /// <summary>
        /// Zoom held within min and max; on shots that zoom by field of view, also within the zooms the field of view's
        /// limits show, so every zoom in range changes the view.
        /// </summary>
        public float ClampZoom(CarShot shot, float zoom, float min, float max)
        {
            float fov = shot == CarShot.DashCam || shot == CarShot.RearCam ? DashFovFor(shot == CarShot.RearCam) : shot == CarShot.High ? HighFov
                : shot == CarShot.PoleCam ? PoleFov : shot == CarShot.DoorCam ? DoorFovFor() : 0f;
            if (fov > 0f)
            {
                min = Math.Max(min, MinFov / (fov * Lens));
                max = Math.Max(min, Math.Min(max, MostFov(shot) / (fov * Lens)));
            }
            return Clamp(zoom, min, max);
        }

        /// <summary>
        /// On a pole fixed to the car, behind it and above the roof, looking forward at it; the player's moves turn the view
        /// in place.
        /// </summary>
        ShotPose PoleCam(CarPose car, float length, ShotOffsets o, float dt)
        {
            Rot3 body = Rot3.FromEuler(car.Heading, car.Pitch, car.Roll);
            float back = PoleBack * length / 4.5f;
            var tip = new Vector3(0f, car.Min.Y - back, car.Max.Z + PoleUp);
            // Pole's base is on the roof, at the collision pivot.
            float baseY = car.Min.Y * 0.5f;
            Pole.Road.Body = (DashMotion == DashMotion.Track ? TrackPreset : RoadPreset).Body;
            Pole.Step(car, body, tip, dt);
            Pole.Slope(baseY - tip.Y, out float bendHeading, out float bendPitch);
            poleHeading = fresh || PoleFollow <= 0f ? car.Heading : ApproachAngle(poleHeading, car.Heading, PoleFollow, dt);
            float tilt = 1f - Clamp(PoleLevel, 0f, 1f);
            Rot3 frame = Rot3.FromEuler(poleHeading, car.Pitch * tilt, car.Roll * tilt);
            Rot3 view = frame * Rot3.FromEuler(bendHeading, bendPitch, 0f) * Rot3.FromEuler(o.Yaw, o.Pitch - PoleTilt, 0f);
            var pose = new ShotPose { Attached = true, Fov = PoleFov * o.Zoom };
            view.ToEuler(out pose.Heading, out pose.Pitch, out pose.Roll);
            pose.Position = car.Position + body.Times(tip + Pole.Bend);
            pose.Pivot = car.Position + body.Times(new Vector3(0f, baseY, car.Max.Z));
            pose.Distance = (pose.Position - pose.Pivot).Length();
            return pose;
        }

        /// <summary>
        /// Flies toward a point behind and above the car's path on a spring, so it lags, and looks at the car.
        /// With ahead, it flies ahead of the car and looks back at it, matching the car's speed so it stays ahead.
        /// </summary>
        ShotPose Drone(CarPose car, Vector3 pivot, float pathHeading, float baseDistance, ShotOffsets o, float dt, bool ahead)
        {
            float facing = ahead ? pathHeading + 180f : pathHeading;
            droneHeading = fresh ? facing : ApproachAngle(droneHeading, facing, 3f, dt);
            // Flying turns and climbs the other way from the orbiting shots: right flies the drone right, and up dives. Camera
            // swings it around the car as they do, or with Gimbal, keeps its height.
            bool gimbal = !DroneFly && Style == DroneStyle.Gimbal;
            // Height: the player's up and down go to the offsets' Height instead, by Car Camera.
            float height = gimbal || Style == DroneStyle.Height ? 0f : DroneFly ? -o.Pitch : o.Pitch;
            gimbalPitch = fresh ? o.Pitch * GimbalScale : Approach(gimbalPitch, o.Pitch * GimbalScale, GimbalRate, dt);
            DroneTarget = pivot - Forward(droneHeading + (DroneFly ? -o.Yaw : o.Yaw), Clamp(DroneBasePitch + height, MinPitch, MaxPitch)) * ((baseDistance + 4f) * o.Zoom * Framing(Fov))
                + Vector3.WorldUp * o.Height;
            Vector3 target = DroneTarget;
            Vector3 accel = Vector3.Zero;
            if (fresh)
            {
                dronePosition = target;
                droneVelocity = car.Velocity;
                droneRoll = droneTilt = 0f;
            }
            else
            {
                // Critically damped spring.
                float w = DroneRate;
                // Ahead, the spring holds the car's speed too; without it, the drone would fall back behind the car at speed.
                Vector3 speed = ahead ? car.Velocity : Vector3.Zero;
                accel = (target - dronePosition) * (w * w) + (speed - droneVelocity) * (2f * w);
                droneVelocity += accel * dt;
                dronePosition += droneVelocity * dt;
            }
            Vector3 look = pivot - dronePosition;
            float distance = Math.Max(0.5f, look.Length());
            float heading = (float)(Math.Atan2(-look.X, look.Y) * 180.0 / Math.PI);
            Vector3 right = Vector3.Cross(Forward(heading, 0f), Vector3.WorldUp);
            // Banks into its turns a little, as a drone does. Ahead, it faces back along its flight, and swings wide around the
            // car's turns: banked the same way on screen as the drone behind, and by half as much.
            float bank = Vector3.Dot(accel, right) * DroneBank * (ahead ? -0.5f : 1f);
            droneRoll = Approach(droneRoll, Clamp(bank, -DroneMaxBank, DroneMaxBank), 3f, dt);
            // Tips toward the way it speeds up, as a drone's propellers push it, and the camera tips with it: down when it
            // speeds up the way the camera faces, up when it speeds up away from it, as the drone ahead does with the car.
            float tip = -Vector3.Dot(accel, Forward(heading, 0f)) * DroneBank;
            droneTilt = Approach(droneTilt, Clamp(tip, -DroneMaxBank, DroneMaxBank), 3f, dt);
            float pitch = (float)(Math.Asin(Clamp(look.Z / distance, -1f, 1f)) * 180.0 / Math.PI) + droneTilt;
            // Aimed at the car, the view tilts by the whole move up or down; Partial gives back part of it, and Gimbal tilts
            // by the player's move alone.
            if (gimbal)
            {
                pitch += gimbalPitch;
            }
            else if (DroneFly && Style == DroneStyle.Partial)
            {
                // Tilts by part of where the drone is, not where it's going, so the view moves as smoothly as the drone.
                pitch = DroneBasePitch + DroneAimLock * (pitch - DroneBasePitch);
            }
            return new ShotPose
            {
                Pivot = pivot,
                Heading = heading,
                Pitch = pitch,
                Roll = droneRoll,
                Distance = distance,
                Fov = Fov,
                Placed = true,
                Position = dronePosition,
            };
        }

        /// <summary>Where the drone is flying to this frame.</summary>
        public Vector3 DroneTarget { get; private set; }

        /// <summary>
        /// Puts the drone where collision stopped it, with its speed into the surface removed, so it slides along and comes
        /// out where its place clears.
        /// </summary>
        public void BlockDrone(Vector3 position, Vector3 normal)
        {
            dronePosition = position;
            float into = Vector3.Dot(droneVelocity, normal);
            if (into < 0f)
            {
                droneVelocity -= normal * into;
            }
        }

        /// <summary>Factor on the distance that keeps the car's size on screen with the lens, for a shot's own field of view.</summary>
        float Framing(float fov)
        {
            if (!KeepFraming || Lens == 1f)
            {
                return 1f;
            }
            double half = fov * Math.PI / 360.0, lensHalf = Clamp(fov * Lens, MinFov, MaxFov) * Math.PI / 360.0;
            return (float)(Math.Tan(half) / Math.Tan(lensHalf));
        }

        /// <summary>Direction the camera looks, for a heading and pitch in degrees, as the game's rotation order 2.</summary>
        public static Vector3 Forward(float heading, float pitch)
        {
            double h = heading * Math.PI / 180.0, p = pitch * Math.PI / 180.0;
            return new Vector3((float)(-Math.Sin(h) * Math.Cos(p)), (float)(Math.Cos(h) * Math.Cos(p)), (float)Math.Sin(p));
        }

        static float Approach(float current, float target, float rate, float dt) => current + (target - current) * (1f - (float)Math.Exp(-rate * dt));

        static float ApproachAngle(float current, float target, float rate, float dt) => Wrap(current + Wrap(target - current) * (1f - (float)Math.Exp(-rate * dt)));

        public static float Wrap(float degrees)
        {
            degrees %= 360f;
            return degrees > 180f ? degrees - 360f : degrees < -180f ? degrees + 360f : degrees;
        }

        public static float Clamp(float value, float min, float max) => Math.Max(min, Math.Min(max, value));
    }
}
