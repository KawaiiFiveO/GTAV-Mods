using System;
using System.Collections.Generic;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>What accents are for, which sets their place. Drifting ones are single, the others a burst.</summary>
    enum AccentEvent { DriftStart, NearMiss, Nitro, Drifting, Landing, DirectionChange, DriftEnd, NitroEnd }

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

    /// <summary>A bundle of spikes that shoots out of the car's side, and moves with the car.</summary>
    sealed class Spikes
    {
        /// <summary>Where it starts, in the car's frame, with z from the road; and where it points, in the car's frame, with z its slope.</summary>
        public Vector3 Root, Direction;
        /// <summary>Length, m, and its width along the road as a part of that.</summary>
        public float Length, Spread;
        public int Frame, Color;
    }

    /// <summary>
    /// Accents, and how they move: they leave the car at its speed and outward, then fall behind it in the wind. DriftFx
    /// draws them. Uses no game calls, so tools/driftfx_preview runs it too.
    /// </summary>
    sealed class DriftAccents
    {
        public const int MaxAccents = 20, MaxSpikes = 4, Events = 8;
        // Accent atlas: the kinds, in its order, and drawings of each.
        public const int Frames = 4;
        const int Cross = 0, Scribble = 1, Sparks = 2, Streak = 3, Star = 4, TallCross = 5, SmallRing = 6, Hatching = 7, Dashes = 8, Jagged = 9, JaggedCross = 10, Arc = 11, Swoosh = 12;

        /// <summary>New accents in each drawing of a burst, by AccentEvent and variant.</summary>
        static readonly int[][][] Counts =
        {
            new[] { new[] { 4, 3, 2 }, new[] { 3, 2, 2 }, new[] { 3, 3, 2 } },
            new[] { new[] { 4, 3, 3 }, new[] { 2, 2, 2 }, new[] { 3, 3, 2 } },
            new[] { new[] { 8, 4 }, new[] { 4, 2 } },
            new[] { new[] { 1 }, new[] { 1 } },
            new[] { new[] { 4, 2 } },
            new[] { new[] { 3, 2 } },
            new[] { new[] { 2, 2, 1 } },
            new[] { new[] { 2, 2, 1 } },
        };
        /// <summary>Kinds of each variant of a drift start and of a near miss, picked at random: more of those that are there twice.</summary>
        static readonly int[][] StartKinds = { new[] { Scribble }, new[] { Star, SmallRing, TallCross, Cross }, new[] { Hatching, Hatching, Dashes } };
        static readonly int[][] NearMissKinds = { new[] { Cross, Cross, Cross, Sparks }, new[] { Jagged, JaggedCross, Scribble }, new[] { Star, Star, SmallRing, TallCross } };
        static readonly float[] StartSizes = { 1f, 0.95f, 1.1f }, NearMissSizes = { 1f, 1.6f, 1f };
        /// <summary>Kinds of the single ones during a drift, in the same way.</summary>
        static readonly int[] DriftingKinds = { Star, Star, SmallRing, SmallRing, Cross, Hatching, TallCross, Scribble, Sparks, Dashes };
        /// <summary>Largest random angle, and its part that changes with each drawing, degrees.</summary>
        const float MaxAngle = 40f, MaxJitter = 14f;
        /// <summary>About how far behind the car an accent falls in its life, m, less for nitro's, which start at the rear and would reach the camera; and the largest drag, 1/s.</summary>
        const float FallBehind = 3.5f, NitroFallBehind = 0.8f, MaxDrag = 3f;
        /// <summary>Accents shrink from this depth, m, to nothing at DriftSmoke.CameraNear.</summary>
        const float AccentFar = 3f;
        // Time between accents during a drift, s, by DriftFxPreset.
        static readonly float[] DriftingLow = { 0.35f, 1.5f }, DriftingHigh = { 0.85f, 3.5f };
        /// <summary>Chance that a drift start shows its accents, by DriftFxPreset.</summary>
        static readonly double[] StartChance = { 1.0, 0.4 };
        // Chances that a landing, a change of direction, and a drift's end show their accents, and each event its wheel circles,
        // by DriftFxPreset.
        static readonly double[] LandingChance = { 0.45, 0.2 }, DirectionChance = { 0.6, 0.25 }, EndChance = { 0.6, 0.25 }, NitroEndChance = { 0.3, 0.12 }, CirclesChance = { 0.5, 0.2 };
        // Spikes' length, m, and width along the road as a part of it, and height of their start over the road, m: for nitro,
        // one long bundle to each side; for landings, a short one from each wheel, which point away from the car's middle and up.
        const float NitroSpikes = 2.8f, NitroSpread = 1.5f, NitroHeight = 0.35f, LandingSpikes = 1.6f, LandingSpread = 1.2f, LandingHeight = 0.2f;
        /// <summary>Scale on the cooldowns in the INI, by DriftFxPreset.</summary>
        static readonly float[] CooldownScales = { 1f, 2.5f };

        sealed class AccentBurst
        {
            public AccentEvent Event;
            public int Variant;
            /// <summary>Side of the car of a near miss or a change of direction: -1 left, 1 right.</summary>
            public int Side;
            /// <summary>Drawings so far.</summary>
            public int Step;
        }

        public readonly List<Accent> Accents = new List<Accent>();
        public readonly List<Spikes> Spikes = new List<Spikes>();
        readonly List<AccentBurst> bursts = new List<AccentBurst>();
        readonly Random random;
        readonly Wind wind;
        /// <summary>Last variant of each event, and how often it was used in a row.</summary>
        readonly int[] lastVariant = new int[Events], repeats = new int[Events];
        float nextDrifting;

        public DriftFxPreset Preset;
        public bool Busy => Accents.Count + bursts.Count + Spikes.Count > 0;
        public float CooldownScale => CooldownScales[(int)Preset];

        public DriftAccents(Random random, Wind wind)
        {
            this.random = random;
            this.wind = wind;
        }

        float Between(float low, float high) => low + (high - low) * (float)random.NextDouble();

        /// <summary>Random, -1 to 1.</summary>
        float Signed() => Between(-1f, 1f);

        public bool DriftStartShows() => Chance(StartChance);

        bool Chance(double[] chances, float scale = 1f) => random.NextDouble() < chances[(int)Preset] * scale;

        public bool LandingShows() => Chance(LandingChance);

        public bool DirectionChangeShows() => Chance(DirectionChance);

        public bool DriftEndShows() => Chance(EndChance);

        public bool NitroEndShows() => Chance(NitroEndChance);

        public bool CirclesShow(float scale) => Chance(CirclesChance, scale);

        public static int VariantsOf(AccentEvent e) => Counts[(int)e].Length;

        int Pick(int[] kinds) => kinds[random.Next(kinds.Length)];

        /// <summary>A random variant of the event, the same at most twice in a row.</summary>
        public int PickVariant(AccentEvent e)
        {
            int i = (int)e, variants = VariantsOf(e), variant = random.Next(variants);
            if (variant == lastVariant[i] && repeats[i] >= 2)
            {
                variant = (variant + 1) % variants;
            }
            repeats[i] = variant == lastVariant[i] ? repeats[i] + 1 : 1;
            lastVariant[i] = variant;
            return variant;
        }

        public void Start(AccentEvent e, int variant, int side) => bursts.Add(new AccentBurst { Event = e, Variant = variant, Side = side });

        /// <summary>The car is gone, or another: what has not started yet is dropped, and what moves with the car.</summary>
        public void Stop()
        {
            bursts.Clear();
            Spikes.Clear();
        }

        /// <summary>Starts the spikes of an event, in place of any there are.</summary>
        void StartSpikes(bool landing, FxCar car)
        {
            Spikes.Clear();
            int color = random.Next(2);
            for (int i = 0; i < (landing ? 4 : 2); i++)
            {
                float side = i % 2 == 0 ? -1f : 1f, way = landing && i >= 2 ? 1f : -1f;
                Vector3 direction = landing ? new Vector3(side, way * Between(0.45f, 0.75f), Between(0.2f, 0.35f)) : new Vector3(side, way * Between(0.1f, 0.3f), Between(0f, 0.08f));
                Spikes.Add(new Spikes
                {
                    Root = new Vector3(side * (car.Max.X + 0.02f), way < 0f ? car.Min.Y * 0.62f : car.Max.Y * 0.6f, landing ? LandingHeight : NitroHeight),
                    Direction = direction,
                    Length = (landing ? LandingSpikes : NitroSpikes) * Between(0.85f, 1.15f),
                    Spread = landing ? LandingSpread : NitroSpread,
                    // Both colors at once on landings.
                    Color = landing ? (i + i / 2 + color) % 2 : color,
                });
            }
        }

        /// <summary>
        /// The parallelogram of a bundle of spikes, spread flat over the road: its center, and edges along the texture's right and
        /// up; and whether its texture is mirrored, so it shows from the camera's side.
        /// </summary>
        public static void SpikesQuad(Spikes s, FxCar car, Vector3 camera, out Vector3 center, out Vector3 x, out Vector3 y, out bool mirror)
        {
            Vector3 up = car.GroundUp, root = car.At(s.Root.X, s.Root.Y, 0f);
            root += up * (s.Root.Z - car.Height - Vector3.Dot(root - car.Position, up));
            // Level with the road, not with the body, then up by the direction's z.
            Vector3 along = car.Turn(new Vector3(s.Direction.X, s.Direction.Y, 0f));
            along -= up * Vector3.Dot(along, up);
            along.Normalize();
            Vector3 wide = Vector3.Cross(up, along);
            along += up * s.Direction.Z;
            along.Normalize();
            center = root + along * (s.Length * 0.5f);
            x = along * (s.Length * 0.5f);
            y = wide * (s.Length * 0.5f * s.Spread);
            mirror = Vector3.Dot(Vector3.Cross(x, y), camera - center) < 0f;
            if (mirror)
            {
                x = -x;
            }
        }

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
            foreach (Spikes s in Spikes)
            {
                s.Frame++;
            }
            Spikes.RemoveAll(s => s.Frame >= Frames);
            if (!hasCar)
            {
                return;
            }
            foreach (AccentBurst b in bursts)
            {
                int[] counts = Counts[(int)b.Event][b.Variant];
                if (b.Step == 0 && (b.Event == AccentEvent.Landing || (b.Event == AccentEvent.Nitro && b.Variant == 1)))
                {
                    StartSpikes(b.Event == AccentEvent.Landing, car);
                }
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
                    // Along the side of the other car: crosses and sparks; large scratches; or stars and rings.
                    a.Kind = Pick(NearMissKinds[b.Variant]);
                    a.Size = Between(0.5f, 0.9f) * NearMissSizes[b.Variant];
                    offset = new Vector3(side * (max.X + Between(0.2f, 1.8f)), Between(min.Y * 0.9f, max.Y * 0.8f), middle + Between(-0.2f, 0.9f));
                    outward = new Vector3(side * Between(0.8f, 2.8f), 0f, Between(0f, 1f));
                    break;
                case AccentEvent.Nitro:
                    // Sparks that fly outward: all around the rear bumper; or a few to the sides, with the spikes.
                    float fan = second ? (part < 0.5f ? 0f : (float)Math.PI) + 0.6f * Signed() : 2f * (float)Math.PI * (part + 0.1f * Signed());
                    float x = (float)Math.Cos(fan), z = (float)Math.Sin(fan);
                    a.Kind = Streak;
                    a.OnTop = true;
                    a.Size = second ? Between(0.6f, 1.1f) : Between(0.4f, 0.85f);
                    a.Grow = 1.1f;
                    a.Direction = car.Turn(second ? new Vector3(x, -0.35f, z) : new Vector3(x, 0f, z));
                    offset = second ? new Vector3(x * (max.X + 0.4f), min.Y * Between(0.5f, 0.9f), middle + z * 0.5f) : new Vector3(x * max.X, min.Y - 0.1f, middle + z * 0.45f);
                    outward = second ? new Vector3(x * Between(3f, 5f), -Between(0f, 0.6f), z * 1.5f) : new Vector3(x * 2.4f, -Between(0f, 0.6f), z * 1.8f);
                    break;
                case AccentEvent.Landing:
                    // From under the wheels: arcs that open outward, and dashes.
                    int wheel = (int)(part * 4f + 0.01f);
                    side = wheel % 2 == 0 ? -1f : 1f;
                    a.Kind = random.Next(3) == 0 ? Dashes : Arc;
                    a.Size = Between(0.4f, 0.65f);
                    a.Grow = 1.2f;
                    a.Direction = car.Turn(new Vector3(side, 0f, 0.15f));
                    offset = new Vector3(side * (max.X + Between(0.3f, 0.6f)), (wheel < 2 ? min.Y : max.Y) * 0.6f, Between(0.25f, 0.4f) - car.Height);
                    outward = new Vector3(side * Between(1.5f, 3f), 0f, Between(0.2f, 0.6f));
                    break;
                case AccentEvent.DirectionChange:
                    // Swept by the nose: arcs and swooshes from its side, b.Side, where it swings from.
                    a.Kind = random.Next(2) == 0 ? Arc : Swoosh;
                    a.Size = Between(0.5f, 0.8f);
                    a.Direction = car.Turn(new Vector3(side, 0.2f, 0.1f * Signed()));
                    offset = new Vector3(side * (max.X + Between(0.1f, 0.5f)), max.Y * Between(0.45f, 0.95f), middle + Between(-0.2f, 0.3f));
                    outward = new Vector3(side * Between(1.5f, 3f), 0f, Between(0f, 0.5f));
                    break;
                case AccentEvent.DriftEnd:
                    // Float up from the rear: small rings and stars.
                    a.Kind = random.Next(2) == 0 ? SmallRing : Star;
                    a.Size = Between(0.28f, 0.45f);
                    a.Hold = 2;
                    offset = new Vector3(side * (max.X + Between(0f, 0.4f)), min.Y * Between(0.5f, 0.9f), middle + Between(0f, 0.4f));
                    outward = new Vector3(side * Between(0.4f, 1.2f), 0f, Between(0.6f, 1.3f));
                    break;
                case AccentEvent.NitroEnd:
                    // A fizzle from the back as nitro runs out: small sparks and dashes that trail behind.
                    a.Kind = random.Next(3) == 0 ? Sparks : Dashes;
                    a.Size = Between(0.25f, 0.4f);
                    a.Direction = car.Turn(new Vector3(0.3f * Signed(), -1f, 0.15f));
                    offset = new Vector3(Between(-0.6f, 0.6f) * max.X, min.Y - 0.15f, Between(0.3f, 0.6f) - car.Height);
                    outward = new Vector3(Signed() * 0.8f, -Between(0f, 0.5f), Between(0.3f, 0.8f));
                    break;
                case AccentEvent.Drifting:
                    // One from a rear wheel, or from along the side.
                    a.Kind = Pick(DriftingKinds);
                    a.Size = Between(0.28f, 0.45f);
                    a.Hold = 2;
                    offset = second
                        ? new Vector3(side * (max.X + Between(0.15f, 0.5f)), Between(min.Y * 0.6f, max.Y * 0.5f), middle + Between(0f, 0.5f))
                        : new Vector3(side * (max.X + Between(0.05f, 0.3f)), min.Y * 0.65f, middle + Between(-0.2f, 0.2f));
                    outward = new Vector3(side * Between(0.8f, 2f), 0f, Between(0.3f, 1.2f));
                    break;
                default:
                    // Beside and behind a rear wheel: scribbles; stars and crosses; or hatching.
                    a.Kind = Pick(StartKinds[b.Variant]);
                    a.Size = Between(0.35f, 0.65f) * StartSizes[b.Variant];
                    offset = new Vector3(side * (max.X + Between(0.05f, 0.5f)), min.Y * 0.6f - Between(0f, 0.6f), middle + Between(-0.3f, 0.3f));
                    outward = new Vector3(side * Between(0.4f, 1.6f), 0f, Between(0f, 0.8f));
                    break;
            }
            a.HoldLeft = a.Hold;
            a.Position = car.At(offset.X, offset.Y, offset.Z);
            a.Velocity = car.Velocity + car.Turn(outward);
            // In still air, it falls behind by about speed * drag * life^2 / 2; as far at any speed, so it is seen as long.
            float life = (float)Frames * a.Hold / fps;
            a.Drag = Math.Min(MaxDrag, 2f * (b.Event == AccentEvent.Nitro || b.Event == AccentEvent.NitroEnd ? NitroFallBehind : FallBehind) / (Math.Max(1f, car.Speed) * life * life));
            return a;
        }

        /// <summary>Scale of an accent at a depth from the camera, m: those that fall behind past it shrink before they fill the screen.</summary>
        public static float NearScale(float depth) => Math.Max(0f, Math.Min(1f, (depth - DriftSmoke.CameraNear) / (AccentFar - DriftSmoke.CameraNear)));

        /// <summary>The accent's angle on the screen, degrees counterclockwise.</summary>
        public static float AngleOf(Accent a, Vector3 right, Vector3 up)
        {
            return a.Direction == Vector3.Zero
                ? a.Angle + a.Jitter
                : (float)(Math.Atan2(Vector3.Dot(a.Direction, up), Vector3.Dot(a.Direction, right)) * 180.0 / Math.PI) + a.Jitter / 2f;
        }
    }
}
