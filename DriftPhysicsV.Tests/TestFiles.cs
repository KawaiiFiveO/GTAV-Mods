using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using GTA.Math;

namespace DriftPhysics.Tests
{
    /// <summary>Empty folder in the temp folder, deleted with its files on Dispose.</summary>
    sealed class TempDir : IDisposable
    {
        public readonly string Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DriftPhysicsV.Tests", Guid.NewGuid().ToString("N"));

        public TempDir()
        {
            Directory.CreateDirectory(Path);
        }

        public string File(string name) => System.IO.Path.Combine(Path, name);

        public void Dispose()
        {
            Directory.Delete(Path, true);
        }
    }

    /// <summary>CHandlingData block outside the game, filled from handling.meta values; freed on Dispose.</summary>
    sealed class FakeHandling : IDisposable
    {
        public readonly IntPtr Address = Marshal.AllocHGlobal(HandlingFields.BlockSize);

        /// <param name="set">Fields other than those of a plain rear-wheel drive car.</param>
        public FakeHandling(params (string Name, float Value)[] set)
        {
            var block = new HandlingFields.Block(new byte[HandlingFields.BlockSize]);
            HandlingFields.Values values = HandlingFields.Read(block);
            foreach (var (name, value) in new[]
            {
                ("fMass", 1500f), ("fDownforceModifier", 1f), ("fDriveBiasFront", 0f), ("fInitialDriveForce", 0.3f),
                ("fClutchChangeRateScaleUpShift", 2f), ("fClutchChangeRateScaleDownShift", 3f), ("fBrakeForce", 1f), ("fBrakeBiasFront", 0.5f),
                ("fSteeringLock", 40f), ("fTractionCurveMax", 2.5f), ("fTractionCurveMin", 2f), ("fTractionCurveLateral", 20f),
                ("fTractionBiasFront", 0.5f),
            }.Concat(set))
            {
                values[name] = value;
            }
            foreach (string name in Written.Concat(set.Select(s => s.Name)))
            {
                HandlingFields.All[name].Write(block, values);
            }
            Marshal.Copy(block.Bytes, 0, Address, block.Bytes.Length);
        }

        static readonly string[] Written =
        {
            "fMass", "fDownforceModifier", "fDriveBiasFront", "fInitialDriveForce", "fClutchChangeRateScaleUpShift", "fClutchChangeRateScaleDownShift",
            "fBrakeForce", "fBrakeBiasFront", "fSteeringLock", "fTractionCurveMax", "fTractionCurveMin", "fTractionCurveLateral", "fTractionBiasFront",
        };

        /// <summary>The field in memory, in handling.meta units.</summary>
        public float this[string name] => HandlingFields.Read(new HandlingFields.Block(Bytes)).F(name);

        public byte[] Bytes
        {
            get
            {
                var bytes = new byte[HandlingFields.BlockSize];
                Marshal.Copy(Address, bytes, 0, bytes.Length);
                return bytes;
            }
        }

        public void Dispose()
        {
            Marshal.FreeHGlobal(Address);
        }
    }

    /// <summary>VehicleState of a car the player drives with a gamepad, as measured in the game: flat ground, every wheel down, in 3rd gear.</summary>
    static class DrivenCar
    {
        public const float Dt = 1f / 60f;

        /// <param name="slip">Angle from the nose to the direction of travel, degrees; positive when the car moves to its right.</param>
        public static VehicleState Moving(float speed, float slip = 0f, FakeHandling handling = null)
        {
            var state = new VehicleState
            {
                Handle = 1,
                HandlingName = "TEST",
                PlayerDrives = true,
                Gamepad = true,
                Dt = Dt,
                Time = 100000,
                Gear = 3,
                PeakSlipAngle = handling?["fTractionCurveLateral"] ?? 20f,
                DriveBiasFront = handling?["fDriveBiasFront"] ?? 0f,
                HandlingAddress = handling?.Address ?? IntPtr.Zero,
                Size = new Vector3(1.8f, 4.5f, 1.4f),
            };
            for (int i = 0; i < 4; i++)
            {
                state.Wheels[i] = new WheelState { Exists = true, Contact = true };
            }
            Move(state, speed, slip);
            return state;
        }

        /// <summary>Changes the car's motion, with its axes along the world's.</summary>
        public static void Move(VehicleState state, float speed, float slip)
        {
            float x = (float)Math.Sin(slip * MathUtil.Rad), y = (float)Math.Cos(slip * MathUtil.Rad);
            state.Speed = speed;
            state.SlipAngle = slip;
            state.LocalVelocity = state.Velocity = new Vector3(x, y, 0f) * speed;
        }

        public static void Spin(VehicleState state, float pitch, float roll, float yaw)
        {
            state.LocalSpin = state.WorldSpin = new Vector3(pitch, roll, yaw);
            state.YawRate = yaw / MathUtil.Rad;
        }

        public static void SlipWheels(VehicleState state, float front, float rear)
        {
            state.Wheels[VehicleState.LF].SlipAngle = state.Wheels[VehicleState.RF].SlipAngle = front;
            state.Wheels[VehicleState.LR].SlipAngle = state.Wheels[VehicleState.RR].SlipAngle = rear;
        }

        /// <summary>Goes to the next frame, with no spin asked for yet.</summary>
        public static void Next(VehicleState state)
        {
            state.Time += (int)(state.Dt * 1000f);
            state.SpinDelta = Vector3.Zero;
        }

        /// <summary>Runs frame for seconds of game time.</summary>
        public static void Run(VehicleState state, float seconds, Action frame)
        {
            for (float t = 0f; t < seconds; t += state.Dt)
            {
                Next(state);
                frame();
            }
        }

        /// <summary>A module with an INI's settings; the built-in ones without text.</summary>
        public static T Load<T>(T module, Action<T, IniFile> load, string ini = "")
        {
            IniFileTests.WithIni(ini, file => load(module, file));
            return module;
        }
    }

    static class Culture
    {
        /// <summary>Runs action with the thread's culture set to name, such as pt-BR, where "1.5" is not a decimal.</summary>
        public static void Run(string name, Action action)
        {
            CultureInfo old = Thread.CurrentThread.CurrentCulture;
            Thread.CurrentThread.CurrentCulture = new CultureInfo(name);
            try
            {
                action();
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = old;
            }
        }
    }
}
