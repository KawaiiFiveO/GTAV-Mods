using System;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    struct WheelState
    {
        public bool Exists;
        public bool Contact;
        /// <summary>Where it last touched the ground, in the world.</summary>
        public Vector3 ContactPosition;
        /// <summary>The game drives this wheel; set when the car spawns, from its handling's drive bias.</summary>
        public bool Driven;
        /// <summary>Angle between the wheel's heading and its hub's direction of travel, degrees; positive when the hub moves to the wheel's right.</summary>
        public float SlipAngle;
        /// <summary>Surface material under the wheel, as ScriptHookVDotNet names it.</summary>
        public string Surface;
    }

    /// <summary>
    /// The player's car, measured once per frame. Shared by telemetry and the physics modules, which take the frame's time and
    /// everything about the car from here, so tests can run them without the game.
    /// </summary>
    sealed class VehicleState
    {
        public const int LF = 0, RF = 1, LR = 2, RR = 3;
        public static readonly string[] WheelNames = { "LF", "RF", "LR", "RR" };
        public static readonly string[] WheelBones = { "wheel_lf", "wheel_rf", "wheel_lr", "wheel_rr" };
        public static readonly VehicleWheelBoneId[] WheelIds =
        {
            VehicleWheelBoneId.WheelLeftFront, VehicleWheelBoneId.WheelRightFront,
            VehicleWheelBoneId.WheelLeftRear, VehicleWheelBoneId.WheelRightRear,
        };

        public Vehicle Vehicle;
        public HandlingData Handling;
        public string ModelName = "", HandlingName = "";
        /// <summary>Car's handle, 0 for none, and its handling's place in memory.</summary>
        public int Handle;
        public IntPtr HandlingAddress;
        /// <summary>Handling's peak-grip slip angle, degrees, and share of drive to the front wheels, 0 to 1.</summary>
        public float PeakSlipAngle, DriveBiasFront;
        /// <summary>Model's width, length, and height, m.</summary>
        public Vector3 Size;
        /// <summary>Frame's length, s, and game time, ms.</summary>
        public float Dt;
        public int Time;
        /// <summary>The player drives the car, and used a gamepad last.</summary>
        public bool PlayerDrives, Gamepad;
        /// <summary>Drift blend, 0 grip settings to 1 drift settings, and whether it is past half; set by the script each frame.</summary>
        public float DriftBlend;
        public bool DriftMode;
        /// <summary>Handling layer policy of the car's handling; set by the script each frame.</summary>
        public HandlingPolicy Policy;
        /// <summary>The handling's class and diagnostics, set by the script.</summary>
        public HandlingLayer.Diagnosis Diagnosis;

        /// <summary>Car's axes in the world.</summary>
        public Vector3 Right = Vector3.UnitX, Forward = Vector3.UnitY, Up = Vector3.UnitZ;
        /// <summary>The car hit something this frame.</summary>
        public bool HasCollided;
        /// <summary>It hit another vehicle; only for a car the player drives.</summary>
        public bool HitVehicle;

        Vector3 velocity;
        /// <summary>
        /// Car's velocity in the world, m/s, read from the game each time, as engine braking changes it during the frame. Without
        /// a Vehicle, as in tests, the last one set.
        /// </summary>
        public Vector3 Velocity
        {
            get => Vehicle is null ? velocity : Vehicle.Velocity;
            set
            {
                if (Vehicle is null)
                {
                    velocity = value;
                }
                else
                {
                    Vehicle.Velocity = value;
                }
            }
        }

        /// <summary>Turns the direction of travel toward the nose by a sideways change of turn, m/s, then sets the speed, m/s.</summary>
        public void TurnTravel(float turn, float speed)
        {
            // Up × velocity points to the left of travel, toward the nose while slip > 0. Scaled to the speed, so turning adds
            // none.
            Vector3 v = Velocity;
            Vector3 turned = v + Vector3.Cross(Up, v) * (Math.Sign(SlipAngle) * turn / v.Length());
            Velocity = turned * (speed / turned.Length());
        }

        /// <summary>Velocity in the car's frame, m/s: X right, Y forward, Z up.</summary>
        public Vector3 LocalVelocity;
        public float Speed;
        /// <summary>Angle between heading and horizontal direction of travel, -180 to 180°; positive when travel is to the right of the nose.</summary>
        public float SlipAngle;
        /// <summary>Yaw rate, degrees per second; positive turning left.</summary>
        public float YawRate;
        /// <summary>
        /// Angular velocity in the car's frame, rad/s: X pitch, Y roll, Z yaw. ScriptHookVDotNet's LocalRotationVelocity:
        /// the physics' world angular velocity, rotated into the car's frame.
        /// </summary>
        public Vector3 LocalSpin;
        /// <summary>GET_ENTITY_ROTATION_VELOCITY, rad/s, logged for comparison; also in the car's frame.</summary>
        public Vector3 NativeSpin;
        /// <summary>Change to LocalSpin that modules ask for this frame; applied once by ApplySpin.</summary>
        public Vector3 SpinDelta;
        /// <summary>Yaw rate from the world angular velocity that ApplySpin read, deg/s; matches YawRate.</summary>
        public float WorldYawRate;
        /// <summary>Scale on the yaw assist's alignment; the air control limit's Yaw fraction while it acts, else 1.</summary>
        public float AirYawScale = 1f;
        /// <summary>World angular velocity this frame, rad/s, as the game left it.</summary>
        public Vector3 WorldSpin;
        /// <summary>World angular velocity after ApplySpin, rad/s; kept until the next ApplySpin.</summary>
        public Vector3 AppliedWorldSpin;

        /// <summary>Steering input, -1 to 1, positive left; throttle and brake inputs, 0 to 1.</summary>
        public float SteerInput, ThrottleInput, BrakeInput;
        public bool HandbrakeInput;
        /// <summary>Front wheel angle, degrees.</summary>
        public float SteeringAngle;
        public float Throttle, Brake;
        /// <summary>Gear the gearbox is in, and the one it's shifting to; 0 is reverse.</summary>
        public int Gear, NextGear;
        public float Rpm, Clutch;
        /// <summary>Turbo upgrade installed, and its current boost, 0 to 1.</summary>
        public bool TurboInstalled;
        public float Turbo;
        /// <summary>Speed of the driven wheels' rims, m/s.</summary>
        public float WheelSpeed;
        public bool InAir;
        /// <summary>
        /// Car's own top speed, m/s, as trainers set it: -1 when unset; NaN where its offset is unknown, as on Enhanced.
        /// </summary>
        public float TopSpeedLimit;
        /// <summary>Game's estimate of the car's top speed, m/s.</summary>
        public float EstimatedMaxSpeed;

        /// <summary>CVehicle offset of the car's own top speed, m/s, in Legacy build 3725.</summary>
        const int TopSpeedLimitOffset = 0x360;
        /// <summary>Read at the first use, in the game: ScriptHookVDotNet's version check scans the game's memory.</summary>
        static readonly Lazy<bool> Legacy = new Lazy<bool>(() => Game.FileVersion.Major == 1);

        public readonly WheelState[] Wheels = new WheelState[4];

        /// <summary>Measures vehicle; returns false when there is no car to measure.</summary>
        public bool Update(Vehicle vehicle, float minSlipSpeed)
        {
            Vehicle = null;
            Handling = null;
            if (vehicle == null || !vehicle.Exists() || !vehicle.Model.IsCar)
            {
                Handle = 0;
                return false;
            }
            HandlingData handling = vehicle.HandlingData;
            if (!handling.IsValid)
            {
                Handle = 0;
                return false;
            }
            Vehicle = vehicle;
            Handling = handling;
            if (vehicle.Handle != Handle || Handling.MemoryAddress != HandlingAddress)
            {
                Handle = vehicle.Handle;
                HandlingAddress = Handling.MemoryAddress;
                ModelName = HandlingInfo.ModelName(vehicle);
                HandlingName = HandlingInfo.Name(vehicle, Handling);
                var (min, max) = vehicle.Model.Dimensions;
                Size = max - min;
            }
            PeakSlipAngle = HandlingInfo.Degrees(Handling.TractionCurveLateral);
            DriveBiasFront = HandlingInfo.DriveBiasFront(Handling);
            Dt = Game.LastFrameTime;
            Time = Game.GameTime;
            PlayerDrives = vehicle.Driver == Game.Player.Character;
            Gamepad = Game.LastInputMethod == InputMethod.GamePad;
            Right = vehicle.RightVector;
            Forward = vehicle.ForwardVector;
            Up = vehicle.UpVector;
            HasCollided = vehicle.HasCollided;
            HitVehicle = PlayerDrives && HasCollided && TouchingCar(vehicle);

            LocalVelocity = Function.Call<Vector3>(Hash.GET_ENTITY_SPEED_VECTOR, vehicle, true);
            Speed = LocalVelocity.Length();
            float flat = (float)Math.Sqrt(LocalVelocity.X * LocalVelocity.X + LocalVelocity.Y * LocalVelocity.Y);
            SlipAngle = flat < minSlipSpeed ? 0f : Deg(Math.Atan2(LocalVelocity.X, LocalVelocity.Y));

            // GET_ENTITY_ROTATION_VELOCITY is already in the car's frame; LocalRotationVelocity reads the same from memory,
            // and its setter writes it back, so reads and writes use one frame.
            Vector3 spin = vehicle.LocalRotationVelocity;
            LocalSpin = spin;
            NativeSpin = Function.Call<Vector3>(Hash.GET_ENTITY_ROTATION_VELOCITY, vehicle);
            WorldSpin = ToWorld(vehicle, spin);
            SpinDelta = Vector3.Zero;
            AirYawScale = 1f;
            WorldYawRate = 0f;
            YawRate = Deg(spin.Z);

            // Disabled variants read the player's input even while another script disables the control.
            // The control is -1 for full left; negated so that left is positive, as for steering angle and yaw rate.
            SteerInput = -GameApi.GetControlValue(Control.VehicleMoveLeftRight);
            ThrottleInput = GameApi.GetControlValue(Control.VehicleAccelerate);
            BrakeInput = GameApi.GetControlValue(Control.VehicleBrake);
            HandbrakeInput = GameApi.IsControlHeld(Control.VehicleHandbrake);

            SteeringAngle = vehicle.SteeringAngle;
            Throttle = vehicle.ThrottlePower;
            Brake = vehicle.BrakePower;
            Gear = vehicle.CurrentGear;
            NextGear = vehicle.NextGear;
            Rpm = vehicle.CurrentRPM;
            Clutch = vehicle.Clutch;
            TurboInstalled = vehicle.Mods[VehicleToggleModType.Turbo].IsInstalled;
            Turbo = vehicle.Turbo;
            WheelSpeed = vehicle.WheelSpeed;
            InAir = vehicle.IsInAir;
            TopSpeedLimit = ReadTopSpeedLimit(vehicle);
            EstimatedMaxSpeed = Function.Call<float>(Hash.GET_VEHICLE_ESTIMATED_MAX_SPEED, vehicle);

            double steer = SteeringAngle * Math.PI / 180.0;
            for (int i = 0; i < 4; i++)
            {
                ref WheelState w = ref Wheels[i];
                w.Exists = vehicle.Bones.Contains(WheelBones[i]);
                if (!w.Exists)
                {
                    w.Contact = false;
                    w.Driven = false;
                    w.SlipAngle = 0f;
                    w.Surface = "";
                    continue;
                }
                VehicleWheel wheel = vehicle.Wheels[WheelIds[i]];
                w.Contact = wheel.IsTouchingSurface;
                w.ContactPosition = wheel.LastContactPosition;
                w.Driven = wheel.IsDrivingWheel;
                w.Surface = w.Contact ? GameApi.GetSurfaceName(wheel) : "";

                // Hub velocity in the car's frame: v + ω × r.
                Vector3 r = vehicle.GetPositionOffset(vehicle.Bones[WheelBones[i]].Position);
                Vector3 v = LocalVelocity + Vector3.Cross(spin, r);

                // Steered wheels point SteeringAngle to the left of the nose.
                double a = wheel.IsSteeringWheel ? steer : 0.0;
                double forward = -v.X * Math.Sin(a) + v.Y * Math.Cos(a);
                double right = v.X * Math.Cos(a) + v.Y * Math.Sin(a);
                double hub = Math.Sqrt(v.X * v.X + v.Y * v.Y);
                w.SlipAngle = hub < minSlipSpeed ? 0f : Deg(Math.Atan2(right, forward));
            }
            return true;
        }

        /// <summary>True when the car touches another vehicle.</summary>
        static bool TouchingCar(Vehicle v)
        {
            foreach (Vehicle other in World.GetNearbyVehicles(v.Position, 10f))
            {
                if (other != v && other.Exists() && v.IsTouching(other))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Adds SpinDelta to the car's angular velocity, in one call for all modules.</summary>
        public void ApplySpin()
        {
            if (Vehicle == null)
            {
                return;
            }
            WorldYawRate = Deg(Vector3.Dot(WorldSpin, Vehicle.UpVector));
            AppliedWorldSpin = WorldSpin;
            if (SpinDelta == Vector3.Zero)
            {
                return;
            }
            Vector3 next = LocalSpin + SpinDelta;
            Vehicle.LocalRotationVelocity = next;
            AppliedWorldSpin = ToWorld(Vehicle, next);
        }

        /// <summary>A vector in the car's frame, in world axes.</summary>
        static Vector3 ToWorld(Vehicle v, Vector3 local)
        {
            return v.RightVector * local.X + v.ForwardVector * local.Y + v.UpVector * local.Z;
        }

        static float Deg(double radians) => (float)(radians * 180.0 / Math.PI);

        public static float ReadTopSpeedLimit(Vehicle vehicle)
        {
            byte[] b = Legacy.Value ? Memory.TryRead(vehicle.MemoryAddress + TopSpeedLimitOffset, 4) : null;
            return b == null ? float.NaN : BitConverter.ToSingle(b, 0);
        }
    }
}
