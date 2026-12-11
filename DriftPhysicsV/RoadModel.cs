// Dash cam's road model, without game calls: the body's small motion on a rough road, which the game's road surfaces
// lack. Calibrated against comma2k19's gyro by tools/dashcam_motion/check.py. Plan: references/dashcam-realism-plan.md.

using System;

namespace DriftPhysics
{
    /// <summary>A car's suspension, for the road model: bounce, pitch, and roll, then the wheels' hop.</summary>
    sealed class BodyPreset
    {
        /// <summary>Natural frequency, Hz, and damping ratio; bounce, pitch, and roll.</summary>
        public float[] Frequency, Damping;
        /// <summary>Wheel hop's natural frequency, Hz, and damping ratio.</summary>
        public float HopFrequency, HopDamping;

        /// <summary>Pitch and roll frequencies from the peaks of comma2k19's gyro.</summary>
        public static readonly BodyPreset Road = new BodyPreset
        {
            Frequency = new[] { 1.2f, 1.8f, 1.3f },
            Damping = new[] { 0.3f, 0.3f, 0.3f },
            HopFrequency = 11f,
            HopDamping = 0.3f,
        };

        /// <summary>Stiffer in roll, with less damping; pitch and roll fit to a track car's onboard video at 104 to 121 km/h.</summary>
        public static readonly BodyPreset Track = new BodyPreset
        {
            Frequency = new[] { 1.8f, 1.8f, 1.9f },
            Damping = new[] { 0.2f, 0.25f, 0.3f },
            HopFrequency = 13f,
            HopDamping = 0.25f,
        };

        /// <summary>The preset in section, with fallback's numbers for what is missing or can't be read.</summary>
        public static BodyPreset Load(IniFile ini, string section, BodyPreset fallback)
        {
            float[] hop = MountPreset.List(ini, section, "WheelHop", new[] { fallback.HopFrequency, fallback.HopDamping }, 0.05f, 30f);
            return new BodyPreset
            {
                Frequency = MountPreset.List(ini, section, "BodyFrequency", fallback.Frequency, 0.3f, 5f),
                Damping = MountPreset.List(ini, section, "BodyDamping", fallback.Damping, 0.05f, 2f),
                HopFrequency = CarShots.Clamp(hop[0], 3f, 30f),
                HopDamping = CarShots.Clamp(hop[1], 0.05f, 2f),
            };
        }
    }

    /// <summary>
    /// Body's pitch, roll, yaw, and rise from a road's roughness. The road is a profile over distance traveled, left and
    /// right, with the ISO 8608 spectrum G(n) = G(n0) (n / n0)^-2; front wheels read it where they are, and rear wheels a
    /// wheelbase later. Each wheel follows it through its hop, and the body follows the wheels on its springs, damped
    /// against the world.
    /// </summary>
    sealed class RoadModel
    {
        /// <summary>Spatial frequency the roughness is given at, cycles/m.</summary>
        const double N0 = 0.1;
        /// <summary>Profile's sample spacing, m; it holds Samples of them.</summary>
        const float Spacing = 0.05f;
        const int Samples = 256;
        /// <summary>
        /// Longest waves, cycles/m: of the road, as the game's own hills cover longer ones; and of the difference between
        /// left and right.
        /// </summary>
        const double LongWave = 0.05, CrossWave = 0.25;
        /// <summary>Shortest waves the tires feel, cycles/m.</summary>
        const double ShortWave = 3.0;
        /// <summary>Step of the profile's random walks for G(n0) of 1 m³; above their longest wave they have the n^-2 spectrum.</summary>
        static readonly double WalkStep = Math.Sqrt(2.0 * Math.PI * Math.PI * N0 * N0 * Spacing);
        /// <summary>Longest integration step, s, and farthest move in one, m.</summary>
        const float SubStep = 1f / 480f, MaxMove = 0.1f;
        /// <summary>Longest wheelbase and track width read, m.</summary>
        public const float MaxWheelbase = 8f, MaxTrackWidth = 3f;
        /// <summary>Rate the wheels' contact eases in and out, 1/s.</summary>
        const float ContactRate = 10f;
        /// <summary>Damping ratio of the output's low-pass.</summary>
        const float OutputDamping = 0.7f;
        /// <summary>Speed the roughness is given at, m/s, and the largest factor on it.</summary>
        const float ReferenceSpeed = 60f / 3.6f, MaxSpeedFactor = 3f;

        public BodyPreset Body = BodyPreset.Road;
        /// <summary>G(n0), 10^-6 m³; factor on it for rough ground; and scale on the profile's height.</summary>
        public float Roughness = 21f, RoughGround = 8f, Scale = 1f;
        /// <summary>Height of the part of the profile that differs between left and right, against the part they share.</summary>
        public float CrossShare = 3.2f;
        /// <summary>Body's yaw, as a share of its roll from the same wheels.</summary>
        public float YawShare = 0.23f;
        /// <summary>
        /// Road's height grows with speed to this power, from ReferenceSpeed; on comma2k19's roads, rates grew this much
        /// faster with speed than ISO 8608 alone gives.
        /// </summary>
        public float SpeedExponent = 0.4f;
        /// <summary>Motion above this frequency is left out, Hz.</summary>
        public float FrequencyLimit = 8f;
        public float Wheelbase = 2.7f, TrackWidth = 1.55f;

        /// <summary>Body's rotation, rad, as the game's: pitch nose up, and roll right side down; and its rise, m.</summary>
        public float Pitch { get; private set; }
        public float Roll { get; private set; }
        public float Yaw { get; private set; }
        public float Rise { get; private set; }

        readonly Random random;
        readonly float[] left = new float[Samples], right = new float[Samples];
        long head;
        double common, crossLeft, crossRight, smoothLeft, smoothRight, distance;
        float contact;
        /// <summary>Wheels' height and rate: front left, front right, rear left, rear right.</summary>
        readonly float[] wheel = new float[4], wheelRate = new float[4];
        /// <summary>Bounce, pitch, roll, and yaw: height or angle, its rate, and the output filter's value and rate.</summary>
        readonly float[] mode = new float[4], modeRate = new float[4], output = new float[4], outputRate = new float[4];
        readonly float[] input = new float[4];

        public RoadModel(Random random = null)
        {
            this.random = random ?? new Random();
            Restart();
        }

        /// <summary>Body at rest on a new stretch of road.</summary>
        public void Restart()
        {
            double c = Math.Exp(-2.0 * Math.PI * LongWave * Spacing), x = Math.Exp(-2.0 * Math.PI * CrossWave * Spacing);
            // Each walk starts from its steady spread, so the profile doesn't drift in from flat.
            common = Gaussian() * WalkStep / Math.Sqrt(1.0 - c * c);
            crossLeft = Gaussian() * WalkStep / Math.Sqrt(1.0 - x * x);
            crossRight = Gaussian() * WalkStep / Math.Sqrt(1.0 - x * x);
            smoothLeft = common + CrossShare * crossLeft;
            smoothRight = common + CrossShare * crossRight;
            head = 0;
            for (int i = 0; i < Samples; i++)
            {
                Generate(ProfileHeight(0f));
            }
            distance = (head - 1) * Spacing;
            contact = 1f;
            for (int i = 0; i < 4; i++)
            {
                wheel[i] = Height(i);
                wheelRate[i] = 0f;
            }
            Inputs();
            for (int m = 0; m < 4; m++)
            {
                mode[m] = output[m] = input[m];
                modeRate[m] = outputRate[m] = 0f;
            }
            Publish();
        }

        /// <summary>
        /// Moves the car on by dt at speed, m/s. rough and touching: share of wheels on rough ground, and touching the
        /// ground, 0 to 1.
        /// </summary>
        public void Step(float speed, float rough, float touching, float dt)
        {
            if (dt <= 0f)
            {
                return;
            }
            speed = Math.Abs(speed);
            float height = ProfileHeight(rough) * Math.Min((float)Math.Pow(speed / ReferenceSpeed, SpeedExponent), MaxSpeedFactor);
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(dt / SubStep, speed * dt / MaxMove)));
            float h = dt / steps;
            float wh = 2f * (float)Math.PI * Body.HopFrequency;
            float wo = 2f * (float)Math.PI * FrequencyLimit;
            float target = CarShots.Clamp(touching, 0f, 1f), ease = 1f - (float)Math.Exp(-ContactRate * h);
            for (int s = 0; s < steps; s++)
            {
                distance += speed * h;
                while (head * Spacing < distance + Spacing)
                {
                    Generate(height);
                }
                contact += (target - contact) * ease;
                for (int i = 0; i < 4; i++)
                {
                    wheelRate[i] += (wh * wh * (Height(i) * contact - wheel[i]) - 2f * Body.HopDamping * wh * wheelRate[i]) * h;
                    wheel[i] += wheelRate[i] * h;
                }
                Inputs();
                for (int m = 0; m < 4; m++)
                {
                    // Yaw uses roll's spring.
                    int k = Math.Min(m, 2);
                    float w = 2f * (float)Math.PI * Body.Frequency[k];
                    modeRate[m] += (w * w * (input[m] - mode[m]) - 2f * Body.Damping[k] * w * modeRate[m]) * h;
                    mode[m] += modeRate[m] * h;
                    outputRate[m] += (wo * wo * (mode[m] - output[m]) - 2f * OutputDamping * wo * outputRate[m]) * h;
                    output[m] += outputRate[m] * h;
                }
            }
            Publish();
        }

        void Publish()
        {
            Rise = output[0];
            Pitch = output[1];
            Roll = output[2];
            Yaw = output[3];
        }

        /// <summary>sqrt(G(n0)), m^1.5, scaled, for a share rough of the wheels on rough ground.</summary>
        float ProfileHeight(float rough) =>
            (float)Math.Sqrt(Math.Max(0f, Roughness * (1f + (RoughGround - 1f) * CarShots.Clamp(rough, 0f, 1f))) * 1e-6) * Scale;

        /// <summary>Each mode's input from the wheels: bounce, m; pitch, roll, and yaw, rad.</summary>
        void Inputs()
        {
            float wb = CarShots.Clamp(Wheelbase, 0.5f, MaxWheelbase), tw = CarShots.Clamp(TrackWidth, 0.5f, MaxTrackWidth);
            input[0] = (wheel[0] + wheel[1] + wheel[2] + wheel[3]) / 4f;
            input[1] = (wheel[0] + wheel[1] - wheel[2] - wheel[3]) / 2f / wb;
            input[2] = (wheel[0] - wheel[1] + wheel[2] - wheel[3]) / 2f / tw;
            input[3] = (wheel[0] - wheel[1] - wheel[2] + wheel[3]) / 2f / tw * YawShare;
        }

        /// <summary>Road's height under wheel i, m.</summary>
        float Height(int i)
        {
            double at = distance - (i >= 2 ? CarShots.Clamp(Wheelbase, 0.5f, MaxWheelbase) : 0f);
            float[] track = i % 2 == 0 ? left : right;
            double index = Math.Min(Math.Max(at / Spacing, head - Samples + 1), head - 1);
            long k = (long)Math.Floor(index);
            float frac = (float)(index - k);
            float a = track[(int)(k % Samples)], b = track[(int)(Math.Min(k + 1, head - 1) % Samples)];
            return a + (b - a) * frac;
        }

        /// <summary>Next sample of the profile, for a road with height sqrt(G(n0)), m^1.5.</summary>
        void Generate(float height)
        {
            double c = Math.Exp(-2.0 * Math.PI * LongWave * Spacing), x = Math.Exp(-2.0 * Math.PI * CrossWave * Spacing);
            double tire = Math.Exp(-2.0 * Math.PI * ShortWave * Spacing);
            common = c * common + WalkStep * Gaussian();
            crossLeft = x * crossLeft + WalkStep * Gaussian();
            crossRight = x * crossRight + WalkStep * Gaussian();
            smoothLeft = tire * smoothLeft + (1.0 - tire) * (common + CrossShare * crossLeft);
            smoothRight = tire * smoothRight + (1.0 - tire) * (common + CrossShare * crossRight);
            int i = (int)(head % Samples);
            left[i] = (float)(smoothLeft * height);
            right[i] = (float)(smoothRight * height);
            head++;
        }

        double Gaussian()
        {
            double u = 1.0 - random.NextDouble(), v = random.NextDouble();
            return Math.Sqrt(-2.0 * Math.Log(u)) * Math.Cos(2.0 * Math.PI * v);
        }
    }
}
