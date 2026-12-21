// Exhaust flames' and sparks' motion. Plan: references/car-aura-plan.md, milestone 4.

using System;
using System.Collections.Generic;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>A jet at every exhaust from one bang.</summary>
    sealed class BackfireFlame
    {
        public BackfireKind Kind;
        /// <summary>Time since it lit, s; negative before.</summary>
        public float Age;
        public float Level;
        /// <summary>Its jets in the atlas, a variant of Frames cells.</summary>
        public int Variant;
        public bool Lit;
    }

    /// <summary>A jet's shape: an arc from the pipe, by its turn from start to tip.</summary>
    struct JetCurve
    {
        /// <summary>Unit vectors: out of the pipe, and the way it curves.</summary>
        public Vector3 Back, Away;
        /// <summary>Turn at the tip, rad.</summary>
        public float Turn;
        /// <summary>0 for a camera to the side or in front, to 1 for one behind the pipe.</summary>
        public float Behind;

        /// <summary>The point at a share of the jet's length from the pipe, for a jet 1 m long, and the way along it there.</summary>
        public Vector3 At(float share, out Vector3 along)
        {
            float angle = Turn * share, sin = (float)Math.Sin(angle), cos = (float)Math.Cos(angle);
            along = Back * cos + Away * sin;
            return Turn < 1e-3f ? Back * share : Back * (sin / Turn) + Away * ((1f - cos) / Turn);
        }
    }

    /// <summary>The road behind a pipe, as a slope along the car.</summary>
    struct FxRoad
    {
        /// <summary>Distance behind the pipe where the road is measured again, m.</summary>
        public const float Reach = 1f;
        /// <summary>Most that the road behind can be off the car's own slope, m: over a curb's height, it's a wall or a drop.</summary>
        public const float MaxStep = 0.3f;

        public Vector3 From, Back;
        /// <summary>Heights under From and Reach behind it, m; NaN when not found.</summary>
        public float Near, Far;

        /// <summary>
        /// The road from ground heights under a pipe and Reach behind it, m. A wall, a drop, or no height behind leaves the
        /// car's own slope; ground over the pipe is no road under it.
        /// </summary>
        public static FxRoad Under(Vector3 exhaust, Vector3 back, float near, float far)
        {
            float slope = near + back.Z * Reach;
            return new FxRoad { From = exhaust, Back = back, Near = near > exhaust.Z ? float.NaN : near, Far = Math.Abs(far - slope) <= MaxStep ? far : slope };
        }

        public bool Known => !float.IsNaN(Near) && !float.IsNaN(Far);

        public float At(Vector3 point) => Near + (Far - Near) * Vector3.Dot(point - From, Back) / Reach;
    }

    sealed class BackfireSpark
    {
        public Vector3 Position, Velocity;
        public float Age, Life, Size;
        /// <summary>From nitro's flame.</summary>
        public bool Nitro;
    }

    /// <summary>
    /// The flames from backfire's bangs, nitro's steady flame, and the sparks they throw. Sizes and speeds are those of
    /// tools/backfire_preview.py. Uses no game calls.
    /// </summary>
    sealed class BackfireMotion
    {
        /// <summary>Jets in backfire.dds: variants, and frames of each; and frames in nitro_flame.dds's loop, and their rate, 1/s.</summary>
        public const int Variants = 4, Frames = 4, NitroFrames = 16;
        const float NitroRate = 30f;
        /// <summary>By BackfireKind: time each frame shows, s; a jet's length, m; and sparks thrown, least and most.</summary>
        static readonly float[] FrameTimes = { 0.028f, 0.034f, 0.018f }, Lengths = { 0.72f, 1.07f, 0.55f };
        static readonly int[] LeastSparks = { 4, 6, 2 }, MostSparks = { 7, 10, 4 };
        const float JetWidth = 0.25f;
        /// <summary>Where the jet starts in its cell in each frame, in cell widths: the last two are off the pipe.</summary>
        static readonly float[] Starts = { 0f, 0f, 0.25f, 0.41f };
        /// <summary>Nitro flame's length and width, m, the time it takes to grow and shrink, s, and the time between its sparks, s.</summary>
        public const float NitroLength = 1f, NitroWidth = 0.32f;
        const float NitroRise = 0.08f, NitroFall = 0.1f, NitroSparkGap = 0.014f;
        /// <summary>Sparks: speeds back, and most to the side, m/s; drag, 1/s; life, s; and fall, m/s².</summary>
        const float BackMin = 3f, BackMax = 10f, SideMost = 3.2f, Drag = 5f, LifeMin = 0.16f, LifeMax = 0.40f, Gravity = 4f;
        /// <summary>Part of the car's speed that the air behind it has, so sparks stream back but stay in view.</summary>
        const float AirPart = 0.7f;
        public const int MaxSparks = 60;
        /// <summary>Most of its light that nitro's flicker takes.</summary>
        public const float NitroFlicker = 0.25f;
        /// <summary>
        /// A jet's curve away from the camera's line, deg at its tip: the most, limited by the road under the pipe; and the
        /// angles between the jet and that line up to which it's full, and from which there's none.
        /// </summary>
        public const float CurveMost = 30f, CurveFull = 20f, CurveNone = 55f;
        /// <summary>Lean of the curve toward the road, so it has a way to go with the camera straight behind the pipe.</summary>
        const float CurveDown = 0.1f;
        /// <summary>Straight sections a curved jet is drawn in.</summary>
        public const int Sections = 4;
        /// <summary>Least height of jets over the road, m; and how softly they level off over it, m.</summary>
        public const float RoadClear = 0.03f;
        /// <summary>Part of a jet's width that shows, at its widest; the rest of its cell is clear.</summary>
        public const float Visible = 0.65f;
        /// <summary>Share of its length over which a jet is lifted off the road, so one from a pipe close to it doesn't bend sharply.</summary>
        const float LiftLength = 0.65f;
        const float LevelSoft = 0.04f;

        readonly Random random;
        float nitroTime, nitroSparkIn;

        public readonly List<BackfireFlame> Flames = new List<BackfireFlame>();
        public readonly List<BackfireSpark> Sparks = new List<BackfireSpark>();
        /// <summary>Nitro flame's size, 0 to 1.</summary>
        public float Nitro { get; private set; }

        public BackfireMotion(Random random)
        {
            this.random = random;
        }

        public bool Busy => Flames.Count > 0 || Sparks.Count > 0 || Nitro > 0f;

        /// <summary>Lights a flame for each of a shot's bangs, the first after delay s.</summary>
        public void Fire(BackfireShot shot, float delay)
        {
            foreach (float hit in shot.Hits)
            {
                Flames.Add(new BackfireFlame { Kind = shot.Kind, Age = -delay - hit, Level = shot.Level, Variant = random.Next(Variants) });
            }
        }

        public void Clear()
        {
            Flames.Clear();
            Sparks.Clear();
            Nitro = 0f;
        }

        /// <summary>Moves everything by dt; exhausts are the pipes' ends in the world, and can be empty.</summary>
        public void Update(float dt, FxCar car, IList<Vector3> exhausts, bool nitro)
        {
            Vector3 air = car.Velocity * AirPart;
            float slow = (float)Math.Exp(-Drag * dt);
            for (int i = Sparks.Count - 1; i >= 0; i--)
            {
                BackfireSpark s = Sparks[i];
                s.Age += dt;
                if (s.Age >= s.Life)
                {
                    Sparks.RemoveAt(i);
                    continue;
                }
                s.Velocity = air + (s.Velocity - air) * slow - new Vector3(0f, 0f, Gravity * dt);
                s.Position += s.Velocity * dt;
            }
            for (int i = Flames.Count - 1; i >= 0; i--)
            {
                BackfireFlame f = Flames[i];
                f.Age += dt;
                if (f.Age >= 0f && !f.Lit)
                {
                    f.Lit = true;
                    // Shown from its first frame, however long this one took.
                    f.Age = 0f;
                    Throw(car, exhausts, random.Next(LeastSparks[(int)f.Kind], MostSparks[(int)f.Kind] + 1), f.Level, false);
                }
                if (f.Age >= Frames * FrameTimes[(int)f.Kind])
                {
                    Flames.RemoveAt(i);
                }
            }
            nitro = nitro && exhausts.Count > 0;
            Nitro = nitro ? Math.Min(1f, Nitro + dt / NitroRise) : Math.Max(0f, Nitro - dt / NitroFall);
            nitroTime = Nitro > 0f ? nitroTime + dt : 0f;
            nitroSparkIn = nitro ? nitroSparkIn - dt : 0f;
            while (nitro && nitroSparkIn <= 0f)
            {
                nitroSparkIn += NitroSparkGap;
                Throw(car, exhausts, 1, 1f, true);
            }
        }

        void Throw(FxCar car, IList<Vector3> exhausts, int count, float level, bool nitro)
        {
            for (int i = 0; i < count && exhausts.Count > 0 && Sparks.Count < MaxSparks; i++)
            {
                double turn = random.NextDouble() * 2.0 * Math.PI;
                float side = SideMost * Between(0.35f, 1f), back = Between(BackMin, BackMax) * (0.6f + 0.4f * level);
                Sparks.Add(new BackfireSpark
                {
                    Position = exhausts[random.Next(exhausts.Count)],
                    Velocity = car.Velocity + car.Turn(new Vector3(side * (float)Math.Cos(turn), -back, side * (float)Math.Sin(turn) + 0.4f)),
                    Life = Between(LifeMin, LifeMax),
                    Size = Between(0.7f, 1.2f),
                    Nitro = nitro,
                });
            }
        }

        /// <summary>A lit flame's frame, 0 to Frames - 1; its cell in the atlas; and its jet's length and width, m.</summary>
        public static int Frame(BackfireFlame f) => Math.Max(0, Math.Min(Frames - 1, (int)(f.Age / FrameTimes[(int)f.Kind])));
        public static int Cell(BackfireFlame f) => f.Variant * Frames + Frame(f);
        public static float Length(BackfireFlame f) => Lengths[(int)f.Kind] * (0.45f + 0.6f * f.Level);
        public static float Width(BackfireFlame f) => JetWidth * (0.6f + 0.45f * f.Level);

        /// <summary>Where a lit flame's jet starts in its cell, in cell widths; drawn from the pipe in every frame.</summary>
        public static float Start(BackfireFlame f) => Starts[Frame(f)];

        /// <summary>Nitro flame's cell in its atlas.</summary>
        public int NitroCell => (int)(nitroTime * NitroRate) % NitroFrames;

        /// <summary>Triangles to draw this frame, with this many exhausts: a curved jet and its core for each flame, and a curved jet for nitro; twice when drawn again through smoke.</summary>
        public int Triangles(int exhausts, bool again)
        {
            int lit = 0;
            foreach (BackfireFlame f in Flames)
            {
                lit += f.Lit ? 1 : 0;
            }
            return (again ? 2 : 1) * 2 * Sections * exhausts * (2 * lit + (Nitro > 0f ? 1 : 0)) + 2 * Sparks.Count;
        }

        /// <summary>How much nearer to the camera than the pipe smoke is, m, to cover the flames: less, and it's around them.</summary>
        public const float SmokeClear = 0.8f;

        /// <summary>A puff of smoke is in front of flames, by their depths from the camera, m.</summary>
        public static bool Covers(float puffDepth, float flameDepth) => puffDepth < flameDepth - SmokeClear;

        /// <summary>
        /// A point moved toward the camera by distance, m, at most halfway: at the same place on the screen, but in front of
        /// what is that close to it, such as the pipe's rim.
        /// </summary>
        public static Vector3 Closer(Vector3 point, Vector3 camera, float distance)
        {
            Vector3 toCamera = camera - point;
            float length = toCamera.Length();
            return length < 1e-3f ? point : point + toCamera * Math.Min(0.5f, distance / length);
        }

        /// <summary>
        /// A height, m, kept over a floor: as it is well above it, and leveling off toward it, so a jet curves along the road.
        /// </summary>
        public static float Level(float height, float floor)
        {
            float over = (height - floor) / LevelSoft;
            return over > 20f ? height : floor + LevelSoft * (float)Math.Log(1.0 + Math.Exp(over));
        }

        /// <summary>
        /// The two sides of a jet at a share of its length from the exhaust, turned about the jet to face the camera, and lifted
        /// over the road, more and more from the pipe; false for a camera on the jet's line.
        /// </summary>
        public static bool Row(JetCurve curve, Vector3 exhaust, float share, float length, float width, Vector3 camera, FxRoad road, out Vector3 left, out Vector3 right)
        {
            Vector3 point = exhaust + curve.At(share, out Vector3 along) * length, across = Vector3.Cross(camera - point, along);
            left = right = point;
            if (across.LengthSquared() < 1e-6f)
            {
                return false;
            }
            across.Normalize();
            across *= width / 2f;
            if (share > 0f && road.Known)
            {
                float t = Math.Min(1f, share / LiftLength), level = Level(point.Z, road.At(point) + RoadClear + Visible * Math.Abs(across.Z));
                point.Z += (level - point.Z) * t * t * (3f - 2f * t);
            }
            left = point + across;
            right = point - across;
            return true;
        }

        /// <summary>
        /// Replaces exhausts within distance, m, of each other by one in their middle, as for a single pipe on a car whose model
        /// has two exhaust points.
        /// </summary>
        public static void Merge(List<Vector3> exhausts, float distance)
        {
            for (int i = 0; i < exhausts.Count; i++)
            {
                Vector3 sum = exhausts[i];
                int count = 1;
                for (int j = exhausts.Count - 1; j > i; j--)
                {
                    if ((exhausts[j] - exhausts[i]).Length() <= distance)
                    {
                        sum += exhausts[j];
                        count++;
                        exhausts.RemoveAt(j);
                    }
                }
                exhausts[i] = sum / count;
            }
        }

        /// <summary>Sorts exhausts far to near from the camera, the order to draw their flames in.</summary>
        public static void SortFarFirst(List<Vector3> exhausts, Vector3 camera) =>
            exhausts.Sort((a, b) => (b - camera).LengthSquared().CompareTo((a - camera).LengthSquared()));

        /// <summary>
        /// The curve of a jet that leaves the pipe along back, so it isn't seen end on: away from toCamera, more as they line
        /// up. All are unit vectors; up is the car's.
        /// </summary>
        public static JetCurve Curve(Vector3 back, Vector3 toCamera, Vector3 up)
        {
            float cosine = Vector3.Dot(back, toCamera);
            double angle = Math.Acos(Math.Max(-1f, Math.Min(1f, cosine))) * 180.0 / Math.PI;
            float t = Math.Max(0f, Math.Min(1f, (CurveNone - (float)angle) / (CurveNone - CurveFull)));
            Vector3 away = back * cosine - toCamera - up * CurveDown;
            away -= back * Vector3.Dot(away, back);
            if (t <= 0f || away.LengthSquared() < 1e-8f)
            {
                return new JetCurve { Back = back };
            }
            away.Normalize();
            float share = t * t * (3f - 2f * t);
            return new JetCurve { Back = back, Away = away, Turn = (float)(CurveMost * Math.PI / 180.0) * share, Behind = share };
        }

        /// <summary>
        /// Brightness of backfire's light, 0 to 1: the brightest flame's, by its level, falling over its frames. The flames of a
        /// burst flash one after another.
        /// </summary>
        public float FlashLight()
        {
            float most = 0f;
            foreach (BackfireFlame f in Flames)
            {
                if (f.Lit)
                {
                    float left = 1f - f.Age / (Frames * FrameTimes[(int)f.Kind]);
                    most = Math.Max(most, Math.Min(1f, f.Level) * left);
                }
            }
            return most;
        }

        /// <summary>Brightness of nitro's light, 0 to 1, by its flame's size, flickering a little.</summary>
        public float NitroLight()
        {
            double t = nitroTime * 2.0 * Math.PI;
            return Nitro * (1f - NitroFlicker * (float)(0.5 + 0.3 * Math.Sin(11.0 * t) + 0.2 * Math.Sin(17.3 * t)));
        }

        /// <summary>A spark's opacity.</summary>
        public static float Fade(BackfireSpark s) => Math.Max(0f, Math.Min(1f, 3f * (1f - s.Age / s.Life)));

        float Between(float low, float high) => low + (high - low) * (float)random.NextDouble();
    }
}
