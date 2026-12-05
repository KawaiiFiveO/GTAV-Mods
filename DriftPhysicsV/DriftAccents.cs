using System;
using System.Collections.Generic;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>What accents are for, which sets their place. Drifting ones are single, the others a burst.</summary>
    enum AccentEvent { DriftStart, NearMiss, Nitro, Drifting }

    /// <summary>How often the effects around the smoke show.</summary>
    enum DriftFxPreset { Full, Light }

    /// <summary>A drawing in the air. Its frame and angle change only Fps times a second, as if animated by hand.</summary>
    sealed class Accent
    {
        public Vector3 Position, Velocity;
        /// <summary>How fast it takes the air's velocity, 1/s.</summary>
        public float Drag;
        /// <summary>Where it points, in the world, or zero to use Angle.</summary>
        public Vector3 Direction;
        /// <summary>Width, and its scale from drawing to drawing.</summary>
        public float Size, Grow = 1f;
        public float Angle, Jitter;
        public int Kind, Frame, Color;
        /// <summary>Drawings for which each frame stays, and those left for this one.</summary>
        public int Hold = 1, HoldLeft;
        /// <summary>Not hidden by the ground, while the camera is behind the car.</summary>
        public bool OnTop;
    }

    /// <summary>
    /// Accents, and how they move: they leave the car at its speed and outward, then fall behind it in the wind. DriftFx
    /// draws them. Uses no game calls, so tools/driftfx_preview runs it too.
    /// </summary>
    sealed class DriftAccents
    {
        public const int MaxAccents = 20, Events = 4, Variants = 2;
        // Accent atlas: a row for each kind.
        public const int Frames = 4;
        const int Cross = 0, Scribble = 1, Sparks = 2, Streak = 3;

        /// <summary>New accents in each drawing of a burst, by AccentEvent and variant.</summary>
        static readonly int[][][] Counts =
        {
            new[] { new[] { 4, 3, 2 }, new[] { 4, 3, 2 } },
            new[] { new[] { 4, 3, 3 }, new[] { 4, 3, 2 } },
            new[] { new[] { 10, 5 }, new[] { 8, 6 } },
            new[] { new[] { 1 }, new[] { 1 } },
        };
        /// <summary>Largest random angle, and its part that changes with each drawing, degrees.</summary>
        const float MaxAngle = 40f, MaxJitter = 14f;
        /// <summary>About how far behind the car an accent falls in its life, m, and the largest drag, 1/s.</summary>
        const float FallBehind = 3.5f, MaxDrag = 3f;
        /// <summary>Crosses among the accents of a near miss; the others are sparks.</summary>
        const double CrossChance = 0.75;
        // Time between accents during a drift, s, by DriftFxPreset.
        static readonly float[] DriftingLow = { 0.35f, 1.5f }, DriftingHigh = { 0.85f, 3.5f };
        /// <summary>Chance that a drift start shows its accents, by DriftFxPreset.</summary>
        static readonly double[] StartChance = { 1.0, 0.4 };
        /// <summary>Scale on the cooldowns in the INI, by DriftFxPreset.</summary>
        static readonly float[] CooldownScales = { 1f, 2.5f };

        sealed class AccentBurst
        {
            public AccentEvent Event;
            public int Variant;
            /// <summary>Side of the car of a near miss: -1 left, 1 right.</summary>
            public int Side;
            /// <summary>Drawings so far.</summary>
            public int Step;
        }

        public readonly List<Accent> Accents = new List<Accent>();
        readonly List<AccentBurst> bursts = new List<AccentBurst>();
        readonly Random random;
        readonly Wind wind;
        /// <summary>Last variant of each event, and how often it was used in a row.</summary>
        readonly int[] lastVariant = new int[Events], repeats = new int[Events];
        float nextDrifting;

        public DriftFxPreset Preset;
        public bool Busy => Accents.Count + bursts.Count > 0;
        public float CooldownScale => CooldownScales[(int)Preset];

        public DriftAccents(Random random, Wind wind)
        {
            this.random = random;
            this.wind = wind;
        }

        float Between(float low, float high) => low + (high - low) * (float)random.NextDouble();

        /// <summary>Random, -1 to 1.</summary>
        float Signed() => Between(-1f, 1f);

        public bool DriftStartShows() => random.NextDouble() < StartChance[(int)Preset];

        /// <summary>A random variant of the event, the same at most twice in a row.</summary>
        public int PickVariant(AccentEvent e)
        {
            int i = (int)e, variant = random.Next(Variants);
            if (variant == lastVariant[i] && repeats[i] >= 2)
            {
                variant = (variant + 1) % Variants;
            }
            repeats[i] = variant == lastVariant[i] ? repeats[i] + 1 : 1;
            lastVariant[i] = variant;
            return variant;
        }

        public void Start(AccentEvent e, int variant, int side) => bursts.Add(new AccentBurst { Event = e, Variant = variant, Side = side });

        /// <summary>The car is gone, or another: what has not started yet is dropped.</summary>
        public void Stop() => bursts.Clear();

        /// <summary>Single accents now and then while the car drifts; call every frame.</summary>
        public void UpdateDrifting(bool drifting, float dt)
        {
            if (!drifting)
            {
                // The drift's own start comes first.
                nextDrifting = Between(DriftingLow[(int)Preset], DriftingHigh[(int)Preset]) + 0.4f;
                return;
            }
            nextDrifting -= dt;
            if (nextDrifting <= 0f)
            {
                nextDrifting = Between(DriftingLow[(int)Preset], DriftingHigh[(int)Preset]);
                Start(AccentEvent.Drifting, PickVariant(AccentEvent.Drifting), 0);
            }
        }

        /// <summary>Moves the accents, every frame: held places would jump, since the car goes several meters between drawings.</summary>
        public void Move(float dt)
        {
            foreach (Accent a in Accents)
            {
                Vector3 air = wind.At(a.Position, 0.5f, out _);
                a.Velocity = air + (a.Velocity - air) * (float)Math.Exp(-a.Drag * dt);
                a.Position += a.Velocity * dt;
            }
        }

        /// <summary>The next drawing: frames and angles change, and bursts go on. fps is drawings per second.</summary>
        public void Step(bool hasCar, FxCar car, int fps)
        {
            foreach (Accent a in Accents)
            {
                a.Jitter = MaxJitter * Signed();
                if (--a.HoldLeft <= 0)
                {
                    a.Frame++;
                    a.HoldLeft = a.Hold;
                    a.Size *= a.Grow;
                }
            }
            Accents.RemoveAll(a => a.Frame >= Frames);
            if (!hasCar)
            {
                return;
            }
            foreach (AccentBurst b in bursts)
            {
                int[] counts = Counts[(int)b.Event][b.Variant];
                for (int i = 0; i < counts[b.Step] && Accents.Count < MaxAccents; i++)
                {
                    Accents.Add(NewAccent(b, (float)i / counts[b.Step], car, fps));
                }
                b.Step++;
            }
            bursts.RemoveAll(b => b.Step >= Counts[(int)b.Event][b.Variant].Length);
        }

        /// <summary>A new accent, with part, 0 to 1, its place among those of its drawing.</summary>
        Accent NewAccent(AccentBurst b, float part, FxCar car, int fps)
        {
            Vector3 min = car.Min, max = car.Max;
            float middle = (min.Z + max.Z) / 2f, side = b.Side != 0 ? b.Side : random.Next(2) == 0 ? -1f : 1f;
            bool second = b.Variant == 1;
            var a = new Accent { Angle = MaxAngle * Signed(), Color = random.Next(2) };
            // Place in the car's frame, and speed out of it.
            Vector3 offset, outward;
            switch (b.Event)
            {
                case AccentEvent.NearMiss:
                    // Along the side of the other car: large crosses, and sparks; or long scribbles with a few crosses.
                    a.Kind = second ? (random.NextDouble() < 0.7 ? Scribble : Cross) : random.NextDouble() < CrossChance ? Cross : Sparks;
                    a.Size = Between(0.5f, 0.9f) * (second ? 1.2f : 1f);
                    offset = new Vector3(side * (max.X + Between(0.2f, 1.8f)), Between(min.Y * 0.9f, max.Y * 0.8f), middle + Between(-0.2f, 0.9f));
                    outward = new Vector3(side * Between(0.8f, 2.8f), 0f, Between(0f, 1f));
                    break;
                case AccentEvent.Nitro:
                    // Streaks that point outward: all around the rear bumper; or in two fans, to the sides.
                    float fan = second ? (part < 0.5f ? 0f : (float)Math.PI) + 0.6f * Signed() : 2f * (float)Math.PI * (part + 0.06f * Signed());
                    float x = (float)Math.Cos(fan), z = (float)Math.Sin(fan);
                    a.Kind = Streak;
                    a.OnTop = true;
                    a.Size = second ? Between(0.9f, 1.6f) : Between(0.6f, 1f);
                    a.Grow = 1.2f;
                    a.Direction = car.Turn(second ? new Vector3(x, -0.35f, z) : new Vector3(x, 0f, z));
                    offset = second ? new Vector3(x * (max.X + 0.4f), min.Y * Between(0.5f, 0.9f), middle + z * 0.5f) : new Vector3(x * max.X, min.Y - 0.1f, middle + z * 0.45f);
                    outward = second ? new Vector3(x * Between(3f, 5f), -Between(0.5f, 1.5f), z * 1.5f) : new Vector3(x * 1.8f, -Between(1f, 2.5f), z * 1.3f);
                    break;
                case AccentEvent.Drifting:
                    // One from a rear wheel, or from along the side.
                    a.Kind = random.Next(3);
                    a.Size = Between(0.28f, 0.45f);
                    a.Hold = 2;
                    offset = second
                        ? new Vector3(side * (max.X + Between(0.15f, 0.5f)), Between(min.Y * 0.6f, max.Y * 0.5f), middle + Between(0f, 0.5f))
                        : new Vector3(side * (max.X + Between(0.05f, 0.3f)), min.Y * 0.65f, middle + Between(-0.2f, 0.2f));
                    outward = new Vector3(side * Between(0.8f, 2f), 0f, Between(0.3f, 1.2f));
                    break;
                default:
                    // Beside and behind a rear wheel: scribbles; or small crosses and sparks.
                    a.Kind = !second ? Scribble : random.Next(2) == 0 ? Cross : Sparks;
                    a.Size = Between(0.35f, 0.65f) * (second ? 0.85f : 1f);
                    offset = new Vector3(side * (max.X + Between(0.05f, 0.5f)), min.Y * 0.6f - Between(0f, 0.6f), middle + Between(-0.3f, 0.3f));
                    outward = new Vector3(side * Between(0.4f, 1.6f), 0f, Between(0f, 0.8f));
                    break;
            }
            a.HoldLeft = a.Hold;
            a.Position = car.At(offset.X, offset.Y, offset.Z);
            a.Velocity = car.Velocity + car.Turn(outward);
            // In still air, it falls behind by about speed * drag * life^2 / 2; as far at any speed, so it is seen as long.
            float life = (float)Frames * a.Hold / fps;
            a.Drag = Math.Min(MaxDrag, 2f * FallBehind / (Math.Max(1f, car.Speed) * life * life));
            return a;
        }

        /// <summary>The accent's angle on the screen, degrees counterclockwise.</summary>
        public static float AngleOf(Accent a, Vector3 right, Vector3 up)
        {
            return a.Direction == Vector3.Zero
                ? a.Angle + a.Jitter
                : (float)(Math.Atan2(Vector3.Dot(a.Direction, up), Vector3.Dot(a.Direction, right)) * 180.0 / Math.PI) + a.Jitter / 2f;
        }
    }
}
