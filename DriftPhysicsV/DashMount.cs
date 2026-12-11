// Dash cam's Mount motion, without game calls: camera fixed to the car's body on a mount that wobbles, with the body's
// motion on a rough road from RoadModel. Plan: references/dashcam-realism-plan.md.

using System;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>
    /// Dash cam and rear bumper cam motion. Spring follows the car's turn and tilt through springs; Road and Track are fixed
    /// to the body on a mount, with their own mount and suspension.
    /// </summary>
    enum DashMotion { Spring, Road, Track }

    /// <summary>A mount's numbers, pitch and roll, and the car's suspension.</summary>
    sealed class MountPreset
    {
        /// <summary>Natural frequency, Hz; damping ratio; and gain on the body's angular acceleration; pitch and roll.</summary>
        public float[] Frequency, Damping, Gain;
        public BodyPreset Body;

        /// <summary>A road car's suspension, on a stiff, well-damped mount.</summary>
        public static readonly MountPreset Road = new MountPreset
        {
            Frequency = new[] { 12f, 12f },
            Damping = new[] { 0.7f, 0.7f },
            Gain = new[] { 1f, 1f },
            Body = BodyPreset.Road,
        };

        /// <summary>A stiffer suspension, on a softer mount.</summary>
        public static readonly MountPreset Track = new MountPreset
        {
            Frequency = new[] { 8f, 8f },
            Damping = new[] { 0.3f, 0.3f },
            Gain = new[] { 1f, 1f },
            Body = BodyPreset.Track,
        };

        /// <summary>The preset in section, with fallback's numbers for what is missing or can't be read.</summary>
        public static MountPreset Load(IniFile ini, string section, MountPreset fallback)
        {
            return new MountPreset
            {
                Frequency = List(ini, section, "MountFrequency", fallback.Frequency, 0.5f, 30f),
                Damping = List(ini, section, "MountDamping", fallback.Damping, 0.05f, 3f),
                Gain = List(ini, section, "MountGain", fallback.Gain, 0f, 3f),
                Body = BodyPreset.Load(ini, section, fallback.Body),
            };
        }

        /// <summary>Numbers joined with commas, as many as fallback has; fallback when one is missing or can't be read.</summary>
        public static float[] List(IniFile ini, string section, string name, float[] fallback, float min, float max)
        {
            string[] parts = ini.GetValue(section, name, "").Split(',');
            if (parts.Length != fallback.Length)
            {
                return fallback;
            }
            var values = new float[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!float.TryParse(parts[i].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v))
                {
                    return fallback;
                }
                values[i] = CarShots.Clamp(v, min, max);
            }
            return values;
        }
    }

    /// <summary>
    /// Camera fixed to the car's body. The mount is a spring between body and camera in pitch and roll, driven by the body's
    /// angular acceleration, its linear acceleration through Lever, and kicks on hard bumps. The body's motion on a rough
    /// road, from Road, is added to the game's.
    /// </summary>
    sealed class DashMount
    {
        const float Gravity = 9.81f;
        /// <summary>Longest integration step for the mount spring, s.</summary>
        const float SubStep = 1f / 480f;
        /// <summary>Rate of the low-pass on the body's angular acceleration, 1/s.</summary>
        const float AlphaFilter = 75f;
        /// <summary>A frame's turn or speed change above these is a cut or teleport, and starts the mount over: rad/s, m/s².</summary>
        const float MaxSpin = 20f, MaxAccel = 300f;
        /// <summary>Largest specific force on the mount, m/s², and bump excess for a kick.</summary>
        const float MaxForce = 50f, MaxKickExcess = 50f;
        /// <summary>Kick for each m/s² of bump above ImpactThreshold, rad/s.</summary>
        const float KickPerAccel = 0.02f;

        public MountPreset Preset = MountPreset.Road;
        public readonly RoadModel Road;
        /// <summary>Scale on the mount's wobble.</summary>
        public float WobbleScale = 1f;
        /// <summary>Mount's swing for each m/s² of the car's acceleration, rad/s² per m/s².</summary>
        public float Lever = 1f;
        /// <summary>Vertical acceleration change for a kick, m/s², and the kick's scale.</summary>
        public float ImpactThreshold = 20f, ImpactKick = 1f;

        readonly Random random;
        bool started;
        Rot3 lastBody;
        Vector3 lastVelocity, lastSpin, alpha;
        float upForce;
        /// <summary>Mount's angles against the body and their rates: pitch and roll, rad.</summary>
        float pitch, pitchRate, roll, rollRate;

        public DashMount(Random random = null)
        {
            this.random = random ?? new Random();
            Road = new RoadModel(this.random);
        }

        /// <summary>Body's rise on the road, m, along the car's up.</summary>
        public float Rise => Road.Rise;

        /// <summary>Next frame starts the mount at rest, on a new stretch of road.</summary>
        public void Restart()
        {
            started = false;
            pitch = pitchRate = roll = rollRate = 0f;
            Road.Restart();
        }

        /// <summary>
        /// Camera's rotation, deg, rotation order 2, for a view turned viewYaw and tilted viewPitch from the car's front, deg.
        /// rough and contact: share of wheels on rough ground, and touching the ground.
        /// </summary>
        public void Pose(CarPose car, float viewYaw, float viewPitch, float rough, float contact, float dt, out float heading, out float pitchOut, out float rollOut)
        {
            Rot3 body = Rot3.FromEuler(car.Heading, car.Pitch, car.Roll);
            if (dt > 0f)
            {
                Road.Body = Preset.Body;
                if (car.Wheelbase > 0f)
                {
                    Road.Wheelbase = car.Wheelbase;
                    Road.TrackWidth = car.TrackWidth;
                }
                Road.Step(car.Velocity.Length(), rough, contact, dt);
                Step(car, body, contact, dt);
            }
            Rot3 road = Rot3.FromEuler(Deg(Road.Yaw), Deg(Road.Pitch), Deg(Road.Roll));
            Rot3 camera = body * road * Rot3.FromEuler(0f, Deg(pitch), Deg(roll)) * Rot3.FromEuler(viewYaw, viewPitch, 0f);
            camera.ToEuler(out heading, out pitchOut, out rollOut);
        }

        void Step(CarPose car, Rot3 body, float contact, float dt)
        {
            // Spin and acceleration in the body's frame: X right, Y forward, Z up.
            Vector3 spin = started ? (lastBody.Transposed() * body).Spin() / dt : Vector3.Zero;
            Vector3 accel = started ? (car.Velocity - lastVelocity) / dt : Vector3.Zero;
            if (!started || spin.Length() > MaxSpin || accel.Length() > MaxAccel)
            {
                started = true;
                pitch = pitchRate = roll = rollRate = 0f;
                alpha = Vector3.Zero;
                lastSpin = spin.Length() > MaxSpin ? Vector3.Zero : spin;
                upForce = Gravity;
                lastBody = body;
                lastVelocity = car.Velocity;
                return;
            }
            lastBody = body;
            lastVelocity = car.Velocity;

            alpha += ((spin - lastSpin) / dt - alpha) * (1f - (float)Math.Exp(-AlphaFilter * dt));
            lastSpin = spin;
            // Specific force the mount feels, as an accelerometer: level and at rest, straight up at g.
            Vector3 force = body.TransposedTimes(accel + new Vector3(0f, 0f, Gravity));
            force = new Vector3(CarShots.Clamp(force.X, -MaxForce, MaxForce), CarShots.Clamp(force.Y, -MaxForce, MaxForce), CarShots.Clamp(force.Z - Gravity, -MaxForce, MaxForce));

            // Kick on a sudden vertical jolt, as on a hard bump or landing.
            upForce += (force.Z - upForce) * (1f - (float)Math.Exp(-2f * dt));
            float jolt = Math.Abs(force.Z - upForce) - ImpactThreshold;
            if (jolt > 0f && contact > 0f)
            {
                float kick = Math.Min(jolt, MaxKickExcess) * KickPerAccel * ImpactKick * WobbleScale;
                pitchRate -= kick * Math.Sign(force.Z - upForce);
                rollRate += kick * ((float)random.NextDouble() - 0.5f);
            }

            float wobble = WobbleScale;
            float wp = 2f * (float)Math.PI * Preset.Frequency[0], wr = 2f * (float)Math.PI * Preset.Frequency[1];
            float drivePitch = -Preset.Gain[0] * wobble * alpha.X - Lever * wobble * force.Y;
            float driveRoll = -Preset.Gain[1] * wobble * alpha.Y + Lever * wobble * force.X;
            int steps = Math.Max(1, (int)Math.Ceiling(dt / SubStep));
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                pitchRate += (drivePitch - wp * wp * pitch - 2f * Preset.Damping[0] * wp * pitchRate) * h;
                pitch += pitchRate * h;
                rollRate += (driveRoll - wr * wr * roll - 2f * Preset.Damping[1] * wr * rollRate) * h;
                roll += rollRate * h;
            }
        }

        static float Deg(float radians) => radians * (float)(180.0 / Math.PI);
    }

    /// <summary>Rotation matrix; columns are the rotated frame's right, forward, and up.</summary>
    struct Rot3
    {
        public float M00, M01, M02, M10, M11, M12, M20, M21, M22;

        /// <summary>From heading, pitch, and roll, deg, as the game's rotation order 2: Rz(heading) Rx(pitch) Ry(roll).</summary>
        public static Rot3 FromEuler(float heading, float pitch, float roll)
        {
            double h = heading * Math.PI / 180.0, p = pitch * Math.PI / 180.0, r = roll * Math.PI / 180.0;
            float ch = (float)Math.Cos(h), sh = (float)Math.Sin(h), cp = (float)Math.Cos(p), sp = (float)Math.Sin(p), cr = (float)Math.Cos(r), sr = (float)Math.Sin(r);
            return new Rot3
            {
                M00 = ch * cr - sh * sp * sr, M01 = -sh * cp, M02 = ch * sr + sh * sp * cr,
                M10 = sh * cr + ch * sp * sr, M11 = ch * cp, M12 = sh * sr - ch * sp * cr,
                M20 = -cp * sr, M21 = sp, M22 = cp * cr,
            };
        }

        /// <summary>Heading, pitch, and roll, deg, as the game's rotation order 2.</summary>
        public void ToEuler(out float heading, out float pitch, out float roll)
        {
            pitch = (float)(Math.Asin(CarShots.Clamp(M21, -1f, 1f)) * 180.0 / Math.PI);
            heading = (float)(Math.Atan2(-M01, M11) * 180.0 / Math.PI);
            roll = (float)(Math.Atan2(-M20, M22) * 180.0 / Math.PI);
        }

        public static Rot3 operator *(Rot3 a, Rot3 b) => new Rot3
        {
            M00 = a.M00 * b.M00 + a.M01 * b.M10 + a.M02 * b.M20,
            M01 = a.M00 * b.M01 + a.M01 * b.M11 + a.M02 * b.M21,
            M02 = a.M00 * b.M02 + a.M01 * b.M12 + a.M02 * b.M22,
            M10 = a.M10 * b.M00 + a.M11 * b.M10 + a.M12 * b.M20,
            M11 = a.M10 * b.M01 + a.M11 * b.M11 + a.M12 * b.M21,
            M12 = a.M10 * b.M02 + a.M11 * b.M12 + a.M12 * b.M22,
            M20 = a.M20 * b.M00 + a.M21 * b.M10 + a.M22 * b.M20,
            M21 = a.M20 * b.M01 + a.M21 * b.M11 + a.M22 * b.M21,
            M22 = a.M20 * b.M02 + a.M21 * b.M12 + a.M22 * b.M22,
        };

        public Rot3 Transposed() => new Rot3
        {
            M00 = M00, M01 = M10, M02 = M20,
            M10 = M01, M11 = M11, M12 = M21,
            M20 = M02, M21 = M12, M22 = M22,
        };

        /// <summary>A vector in the rotated frame, in the world.</summary>
        public Vector3 Times(Vector3 v) => new Vector3(
            M00 * v.X + M01 * v.Y + M02 * v.Z,
            M10 * v.X + M11 * v.Y + M12 * v.Z,
            M20 * v.X + M21 * v.Y + M22 * v.Z);

        /// <summary>A world vector in the rotated frame.</summary>
        public Vector3 TransposedTimes(Vector3 v) => new Vector3(
            M00 * v.X + M10 * v.Y + M20 * v.Z,
            M01 * v.X + M11 * v.Y + M21 * v.Z,
            M02 * v.X + M12 * v.Y + M22 * v.Z);

        /// <summary>Rotation vector of a small rotation, rad, from its skew-symmetric part.</summary>
        public Vector3 Spin() => new Vector3((M21 - M12) * 0.5f, (M02 - M20) * 0.5f, (M10 - M01) * 0.5f);
    }
}
