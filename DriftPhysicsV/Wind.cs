using System;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>The car as the drift effects' motion needs it, measured once per frame.</summary>
    struct FxCar
    {
        public int Handle;
        public Vector3 Position, Right, Forward, Up, Velocity;
        /// <summary>Corners of the model's box, in the car's frame.</summary>
        public Vector3 Min, Max;
        /// <summary>Direction up from the road, which the body leans against, and the car's center's height over the road, m.</summary>
        public Vector3 GroundUp;
        public float Height;
        public float Speed;
        /// <summary>Angle between heading and travel, degrees; positive when travel is to the right of the nose.</summary>
        public float SlipAngle;
        /// <summary>Yaw rate, rad/s; positive turning left.</summary>
        public float Yaw;

        /// <summary>World position of a point in the car's frame.</summary>
        public Vector3 At(float x, float y, float z) => Position + Right * x + Forward * y + Up * z;

        /// <summary>World direction of a vector in the car's frame.</summary>
        public Vector3 Turn(Vector3 v) => Right * v.X + Forward * v.Y + Up * v.Z;
    }

    /// <summary>
    /// Air around the car, which carries the drift effects: air that follows the car, two swirls behind its rear corners,
    /// and slowly changing turbulence that moves neighbors together. When the car brakes, the air behind it keeps its speed
    /// and overtakes it; when the rear swings, it goes along. Uses no game calls, so tools/driftfx_preview runs it too.
    /// </summary>
    sealed class Wind
    {
        // Air that follows the car: its part of the car's speed, the distance over which it fades, m, plus seconds of travel.
        const float WakePart = 0.22f, WakeLength = 3f, WakeTime = 0.2f;
        /// <summary>Part of the rear's sideways speed, while the car turns about itself, that the air near it takes.</summary>
        const float SwingPart = 0.8f;
        // Swirls: speed as a part of the car's, its limit, m/s, radius, height and distance outside the car, and fading
        // distance, m.
        const float RollPart = 0.32f, RollMax = 6f, RollRadius = 0.9f, RollHeight = 0.9f, RollOut = 0.5f, RollLength = 10f;
        /// <summary>Widening of the swirls' distance from each other, per m behind the car.</summary>
        const float RollWiden = 0.06f;
        // Brake gust: how long the air keeps the speed from before, s; its speed over the car's, against what it lost; the
        // limit of that, m/s; what counts as a full gust, m/s; and how far it reaches ahead of and behind the rear axle, m.
        const float GustTime = 0.5f, GustGain = 0.9f, GustMax = 5f, GustFull = 3f, GustAhead = 3f, GustBehind = 1.2f;
        /// <summary>How long a full gust lasts while the car keeps braking, and how long until the next can be full, s.</summary>
        const float GustLife = 0.55f, GustRest = 1f;
        /// <summary>The gust's speed to the sides, past the car, m/s.</summary>
        const float GustOut = 2f;
        /// <summary>Nitro's jet: how long it blows, s, its speed, m/s, and its length, m.</summary>
        const float JetTime = 0.5f, JetSpeed = 9f, JetLength = 4f;
        /// <summary>Half width of the wake, gust, and jet, m, outside the car's.</summary>
        const float SideReach = 1.2f;
        // Turbulence: swirls, their sizes, m, their speeds together, m/s, plus a part of the car's, and how fast they change, 1/s.
        const int Swirls = 10;
        const float SwirlSmall = 2.2f, SwirlLarge = 7f, TurbulenceSpeed = 2.4f, TurbulencePart = 0.11f, SwirlRate = 2.5f;

        struct Swirl
        {
            /// <summary>Wave vector; velocity, at a right angle to it, so air is neither made nor lost; and their cross product.</summary>
            public Vector3 Wave, Velocity, Spin;
            public float Rate, Phase;
        }

        readonly Swirl[] swirls = new Swirl[Swirls];
        float time, carriedSpeed, gustUsed, jetLeft;
        bool hasCar, wasFiring;
        FxCar car;
        /// <summary>Directions of travel and to its right, level with the car; and the rear axle's center.</summary>
        Vector3 travel, side, rear;
        float halfWidth, turbulence = TurbulenceSpeed;

        /// <summary>Scale on all wind; with 0, the air is still.</summary>
        public float Scale = 1f;
        /// <summary>Smoke drafts forward when the car brakes.</summary>
        public bool BrakeGust = true;
        /// <summary>Strength of the brake gust now, 0 to 1, and its speed over the car's, m/s.</summary>
        public float Gust { get; private set; }
        public float GustSpeed { get; private set; }

        public Wind(Random random)
        {
            double norm = 0.0;
            for (int i = 0; i < Swirls; i++)
            {
                // Larger swirls are faster. Waves are mostly level, so the smoke's outline changes to the sides and up.
                float size = SwirlSmall * (float)Math.Pow(SwirlLarge / SwirlSmall, (double)i / (Swirls - 1));
                double angle = random.NextDouble() * 2.0 * Math.PI, slope = (random.NextDouble() - 0.5) * 1.6;
                Vector3 wave = new Vector3((float)(Math.Cos(angle) * Math.Cos(slope)), (float)(Math.Sin(angle) * Math.Cos(slope)), (float)Math.Sin(slope));
                Vector3 any = new Vector3((float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f);
                Vector3 across = Vector3.Cross(wave, any);
                across.Normalize();
                float speed = (float)Math.Pow(size, 0.4);
                norm += speed * speed / 2.0;
                swirls[i] = new Swirl
                {
                    Wave = wave * (float)(2.0 * Math.PI / size),
                    Velocity = across * speed,
                    Rate = SwirlRate * (0.5f + (float)random.NextDouble()) * (random.Next(2) == 0 ? -1f : 1f),
                    Phase = (float)(random.NextDouble() * 2.0 * Math.PI),
                };
            }
            float scale = (float)(1.0 / Math.Sqrt(norm));
            for (int i = 0; i < Swirls; i++)
            {
                swirls[i].Velocity *= scale;
                swirls[i].Spin = Vector3.Cross(swirls[i].Wave, swirls[i].Velocity);
            }
        }

        /// <summary>Call every frame before At; firing is the car's nitro.</summary>
        public void Update(bool present, FxCar now, bool firing, float dt)
        {
            time += dt;
            if (!present)
            {
                hasCar = wasFiring = false;
                Gust = GustSpeed = gustUsed = jetLeft = 0f;
                return;
            }
            if (!hasCar || now.Handle != car.Handle || (now.Position - car.Position).Length() > 10f)
            {
                carriedSpeed = now.Speed;
            }
            hasCar = true;
            car = now;
            travel = car.Speed > 1f ? car.Velocity * (1f / car.Velocity.Length()) : car.Forward;
            side = Vector3.Cross(travel, car.Up);
            side.Normalize();
            rear = car.At(0f, car.Min.Y * 0.6f, 0f);
            // A sliding car is wider across its path.
            halfWidth = car.Max.X + 0.4f * car.Max.Y * Math.Abs((float)Math.Sin(car.SlipAngle * Math.PI / 180.0));
            turbulence = TurbulenceSpeed + TurbulencePart * car.Speed;

            carriedSpeed = car.Speed > carriedSpeed ? car.Speed : carriedSpeed + (car.Speed - carriedSpeed) * (1f - (float)Math.Exp(-dt / GustTime));
            float lost = BrakeGust ? Math.Min(GustMax, carriedSpeed - car.Speed) : 0f;
            float push = DriftSmoke.Smooth((lost - 0.5f) / GustFull);
            gustUsed = Math.Max(0f, Math.Min(1f, gustUsed + dt * (push > 0f ? push / GustLife : -1f / GustRest)));
            Gust = Math.Min(1f, Scale) * push * DriftSmoke.Smooth((1f - gustUsed) * 2f);
            GustSpeed = lost * GustGain;

            jetLeft = firing && !wasFiring ? JetTime : Math.Max(0f, jetLeft - dt);
            wasFiring = firing;
        }

        /// <summary>
        /// Velocity of the air at a point, with turbulence scaled by rough, and its spin: the axis and speed, rad/s, at which
        /// it turns what floats in it.
        /// </summary>
        public Vector3 At(Vector3 p, float rough, out Vector3 spin)
        {
            Vector3 v = spin = Vector3.Zero;
            if (Scale <= 0f)
            {
                return v;
            }
            v = AddSwirls(p, turbulence * rough, out spin);
            if (hasCar)
            {
                AddCar(p, ref v, ref spin);
            }
            v *= Scale;
            spin *= Scale;
            return v;
        }

        /// <summary>
        /// Turbulence alone, as if the air moved with the car; p is from any point of it. Not less in still air, since
        /// bursts need it.
        /// </summary>
        public Vector3 Turbulence(Vector3 p, out Vector3 spin) => AddSwirls(p, TurbulenceSpeed, out spin);

        Vector3 AddSwirls(Vector3 p, float speed, out Vector3 spin)
        {
            Vector3 v = spin = Vector3.Zero;
            foreach (Swirl s in swirls)
            {
                double phase = Vector3.Dot(s.Wave, p) + s.Rate * time + s.Phase;
                v += s.Velocity * (float)Math.Cos(phase);
                spin -= s.Spin * (float)Math.Sin(phase);
            }
            spin *= speed * 0.5f;
            return v * speed;
        }

        void AddCar(Vector3 p, ref Vector3 v, ref Vector3 spin)
        {
            Vector3 d = p - rear;
            float behind = -Vector3.Dot(d, travel), across = Vector3.Dot(d, side), height = Vector3.Dot(p - car.Position, car.Up) - car.Min.Z;
            float near = Bell(across, halfWidth + SideReach) * Bell(height, 2f);
            if (behind > -1f)
            {
                float fade = (float)Math.Exp(-Math.Max(0f, behind) / (WakeLength + WakeTime * car.Speed));
                v += travel * (car.Speed * WakePart * near * fade);
                v += car.Right * (car.Yaw * -car.Min.Y * SwingPart * near * (float)Math.Exp(-Math.Max(0f, behind) / WakeLength));
                AddRolls(behind, across, height, ref v, ref spin);
            }
            if (Gust > 0f)
            {
                float reach = behind < 0f ? Bell(behind, GustAhead) : Bell(behind, GustBehind);
                v += (travel * (car.Speed + GustSpeed) + side * (across < 0f ? -GustOut : GustOut) - v) * (Gust * reach * near);
            }
            if (jetLeft > 0f)
            {
                Vector3 j = p - car.At(0f, car.Min.Y, 0f);
                float along = -Vector3.Dot(j, car.Forward);
                if (along > 0f)
                {
                    v -= car.Forward * (JetSpeed * jetLeft / JetTime * (float)Math.Exp(-along / JetLength) * Bell(Vector3.Dot(j, car.Right), car.Max.X));
                }
            }
        }

        /// <summary>The swirls: out along the ground, up on the outside, and back in over the top.</summary>
        void AddRolls(float behind, float across, float height, ref Vector3 v, ref Vector3 spin)
        {
            float speed = Math.Min(RollMax, car.Speed * RollPart) * Math.Min(1f, Math.Abs(car.SlipAngle) / 30f) * (float)Math.Exp(-Math.Max(0f, behind) / RollLength)
                * Math.Min(1f, behind + 1f);
            if (speed < 0.05f)
            {
                return;
            }
            float center = halfWidth + RollOut + RollWiden * Math.Max(0f, behind);
            for (int i = -1; i <= 1; i += 2)
            {
                float x = across * i - center, z = height - RollHeight;
                // Fastest at RollRadius, 0 at the middle and far away.
                float r2 = (x * x + z * z) / (RollRadius * RollRadius);
                float k = speed / RollRadius * (float)Math.Exp(0.5f * (1f - r2));
                v += side * (-z * k * i) + car.Up * (x * k);
                spin += travel * (-i * k * 0.7f);
            }
        }

        /// <summary>1 at 0, 0.6 at width, and nearly 0 at 2.5 times it.</summary>
        static float Bell(float x, float width) => (float)Math.Exp(-0.5f * x * x / (width * width));
    }
}
