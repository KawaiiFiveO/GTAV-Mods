// Car aura's motion, with no game calls. Plan: references/car-aura-plan.md.

using System;
using System.Collections.Generic;
using GTA.Math;

namespace DriftPhysics
{
    enum AuraPart { Sheet, Haze, Speck, Feather }

    /// <summary>
    /// The sheets' look: Plasma, flowing up like a liquid, with highlights that slide along it; Aurora, slowly rising glow
    /// with brushed strands; Cloud, a softer cloud, slower and steadier; or Halo, HaloRings' rings over a faint, thin Cloud.
    /// </summary>
    enum AuraStyle { Plasma, Aurora, Cloud, Halo }

    /// <summary>Particles among the sheets: white specks that rise, dark feathers that drift around the car, or none.</summary>
    enum AuraParticles { Specks, Feathers, Off }

    /// <summary>One piece of the aura, in the car's frame: its base, size, and time.</summary>
    sealed class AuraWisp
    {
        public AuraPart Part;
        /// <summary>Base, m, in the car's frame: right, forward, and up.</summary>
        public Vector3 Base;
        /// <summary>A sheet's way out from the car, across the ground; zero for one over the roof.</summary>
        public Vector3 Out;
        /// <summary>Width, m; and height, m, before the level, breathing, and lean.</summary>
        public float Width, Height;
        /// <summary>Age and life, s; sheets have no end.</summary>
        public float Age, Life;
        public int Variant, FrameStart;
        public bool Mirror;
        /// <summary>A sheet's frame rate, and its sway, m and Hz, from its style.</summary>
        public float FrameRate, SwaySize, SwayHz;
        /// <summary>A speck's or feather's speed up, m/s; and a sheet's place in its breathing, or a feather's in its flutter, rad.</summary>
        public float Rise, Phase;
        /// <summary>
        /// A feather's orbit, in the world: its middle, on the ground, and the car's forward and right across the ground
        /// when the feather started; so it stays where it started when the car drives off.
        /// </summary>
        public Vector3 Anchor, Along, Across;
        /// <summary>A feather's place on its orbit, rad; its turn rate, rad/s; its orbit's half length and half width, m; its height, m; and its tilt, deg.</summary>
        public float Angle, Spin, HalfLength, HalfWidth, Lift, Tilt;
        /// <summary>How fast a feather turns on the screen, deg/s.</summary>
        public float TiltSpin;
        /// <summary>Distance from the camera, for drawing far to near; set by the drawer.</summary>
        public float Distance;
    }

    /// <summary>
    /// The Aurora aura's pieces around a car: sheets of slowly rising glow on a ring around its box and over its roof, which
    /// stay while the aura shows, overlapping so it flows as one, their tops swaying; haze around the car; and specks that
    /// rise or feathers that drift around the car. Level, 0 to 1, sets how many particles show; the drawer fades the rest by
    /// it. Frame rate and sway are the style's.
    /// </summary>
    sealed class CarAura
    {
        /// <summary>Sheet atlas: variants, and frames each, as in build_aura_textures.py.</summary>
        public const int Variants = 1, Frames = 128;
        /// <summary>By AuraStyle: frame rate, as in build_aura_textures.py; and how far a sheet's top sways, m, and how fast, Hz.</summary>
        public static readonly float[] Fps = { 24f, 24f, 12f, 12f }, Sway = { 0.08f, 0.12f, 0.03f, 0.03f }, SwayHz = { 0.25f, 0.2f, 0.1f, 0.1f };
        /// <summary>Sheets around the car and over the roof; most haze pieces and specks.</summary>
        public const int Sheets = 16, RoofSheets = 2, MaxHaze = 4, MaxSpecks = 8, MaxFeathers = 8;
        /// <summary>Sheets around the car of a light aura and of Halo, wider to cover the same ring, with none over the roof; a light aura has half the haze and particles too.</summary>
        public const int LightSheets = 8;
        /// <summary>Ring around the car's box, m outside it.</summary>
        public const float RingMin = 0.1f, RingMax = 0.3f;
        /// <summary>Sheet's width, m; height over the car's; and roof sheets' share of that.</summary>
        const float SheetWidth = 1.4f, TallMin = 1.3f, TallMax = 1.7f, RoofTall = 0.6f;
        /// <summary>How far a sheet curves out from its base by the car's height, m; above that it rises straight.</summary>
        public const float Bulge = 0.3f;
        /// <summary>Sheets' slow breathing: how much of their height, and how fast, Hz.</summary>
        const float BreathShare = 0.06f, BreathHz = 0.3f;
        /// <summary>Fade in and out of haze and specks, s.</summary>
        public const float FadeIn = 0.1f, FadeOut = 0.25f, HazeFade = 1f;
        /// <summary>Haze: width, m; and height over the car's.</summary>
        const float HazeWidth = 3.5f, HazeTall = 1.4f;
        /// <summary>Specks: life, s; speed up, m/s; and size, m.</summary>
        const float SpeckLifeMin = 0.8f, SpeckLifeMax = 1.5f, SpeckRiseMin = 1f, SpeckRiseMax = 2f, SpeckSize = 0.08f;
        /// <summary>
        /// Feathers: life, s; length, m; turn rate around the car, rad/s; room outside an oval through the box's corners, m;
        /// how fast the oval grows, m/s; and their bob, m and Hz, and flutter, deg and Hz.
        /// </summary>
        const float FeatherLifeMin = 5f, FeatherLifeMax = 8f, FeatherSizeMin = 0.24f, FeatherSizeMax = 0.33f, SpinMin = 0.1f, SpinMax = 0.25f;
        const float OrbitMin = 0.3f, OrbitMax = 0.9f, Spread = 0.04f, Bob = 0.1f, BobHz = 0.15f, Flutter = 10f, FlutterHz = 0.3f;
        /// <summary>Fade in and out of feathers, s.</summary>
        public const float FeatherFade = 1f;
        /// <summary>How fast feathers turn on the screen, deg/s.</summary>
        const float TiltSpinMin = 5f, TiltSpinMax = 20f;
        /// <summary>How far the tops lean back per m/s of forward speed, as a share of their height, and the most.</summary>
        public const float LeanPerSpeed = 0.025f, MaxLean = 0.8f;

        readonly Random random;
        public readonly List<AuraWisp> Wisps = new List<AuraWisp>();
        Vector3 placedMin, placedMax;
        AuraStyle placedStyle;
        bool placedLight;
        public AuraStyle Style;
        /// <summary>Fewer, wider sheets, and half the haze and particles, for fewer triangles.</summary>
        public bool Light;
        public AuraParticles Particles;
        /// <summary>Halo's; none in other styles.</summary>
        public readonly HaloRings Halo;

        public CarAura(Random random)
        {
            this.random = random;
            Halo = new HaloRings(random);
        }

        /// <summary>Moves the pieces on by dt, for a car at the world's middle, facing north: min and max are its box.</summary>
        public void Update(float dt, float level, Vector3 min, Vector3 max) => Update(dt, level, new FxCar
        {
            Right = new Vector3(1f, 0f, 0f), Forward = new Vector3(0f, 1f, 0f), Up = new Vector3(0f, 0f, 1f), Min = min, Max = max,
        });

        /// <summary>Moves the pieces on by dt: level sets how many particles there are; car's Min and Max are its box.</summary>
        public void Update(float dt, float level, FxCar car)
        {
            Vector3 min = car.Min, max = car.Max;
            level = Math.Max(0f, Math.Min(1f, level));
            if (Style != AuraStyle.Halo)
            {
                Halo.Rings.Clear();
            }
            Halo.Update(dt, Style == AuraStyle.Halo && level > 0f, Light);
            if (min != placedMin || max != placedMax || Style != placedStyle || Light != placedLight || !Wisps.Exists(w => w.Part == AuraPart.Sheet))
            {
                PlaceSheets(min, max);
            }
            for (int i = Wisps.Count - 1; i >= 0; i--)
            {
                AuraWisp w = Wisps[i];
                w.Age += dt;
                w.Angle += w.Spin * dt;
                if (w.Part != AuraPart.Sheet && w.Age >= w.Life)
                {
                    Wisps.RemoveAt(i);
                }
            }
            int share = Light ? 2 : 1;
            Fill(AuraPart.Haze, level > 0f ? MaxHaze / share : 0, car);
            Fill(AuraPart.Speck, Particles == AuraParticles.Specks ? (int)Math.Round(MaxSpecks / share * level) : 0, car);
            Fill(AuraPart.Feather, Particles == AuraParticles.Feathers ? (int)Math.Round(MaxFeathers / share * level) : 0, car);
        }

        /// <summary>Haze or particles still showing.</summary>
        public bool Busy => Wisps.Exists(w => w.Part != AuraPart.Sheet);

        /// <summary>Sheets spread evenly around the ring, with a little randomness, and a few over the roof.</summary>
        void PlaceSheets(Vector3 min, Vector3 max)
        {
            placedMin = min;
            placedMax = max;
            placedStyle = Style;
            placedLight = Light;
            Wisps.RemoveAll(w => w.Part == AuraPart.Sheet);
            float carHeight = max.Z - min.Z, around = 2f * (max.X - min.X + max.Y - min.Y);
            bool few = Light || Style == AuraStyle.Halo;
            int sheets = few ? LightSheets : Sheets, roofSheets = few ? 0 : RoofSheets;
            for (int i = 0; i < sheets + roofSheets; i++)
            {
                bool roof = i >= sheets;
                var w = new AuraWisp
                {
                    Part = AuraPart.Sheet,
                    Width = SheetWidth * Sheets / sheets,
                    Height = Between(TallMin, TallMax) * carHeight * (roof ? RoofTall : 1f),
                    Life = float.PositiveInfinity,
                    Variant = random.Next(Variants),
                    FrameStart = random.Next(Frames),
                    Mirror = random.Next(2) == 0,
                    Phase = Between(0f, 2f * (float)Math.PI),
                    FrameRate = Fps[(int)Style],
                    SwaySize = Sway[(int)Style],
                    SwayHz = SwayHz[(int)Style],
                };
                if (roof)
                {
                    w.Base = RoofPoint(min, max);
                }
                else
                {
                    w.Base = RingPoint(min, max, (i + Between(0f, 0.4f)) / sheets * around, RingMin, RingMax, out w.Out);
                }
                Wisps.Add(w);
            }
        }

        /// <summary>Starts haze or particles until there are count of them; past count, the oldest fade out early.</summary>
        void Fill(AuraPart part, int count, FxCar car)
        {
            Vector3 min = car.Min, max = car.Max;
            float fadeOut = part == AuraPart.Haze ? HazeFade : part == AuraPart.Feather ? FeatherFade : FadeOut;
            int have = 0;
            foreach (AuraWisp w in Wisps)
            {
                if (w.Part == part && w.Life - w.Age > fadeOut)
                {
                    have++;
                    if (have > count)
                    {
                        w.Life = w.Age + fadeOut;
                    }
                }
            }
            float carHeight = max.Z - min.Z, around = 2f * (max.X - min.X + max.Y - min.Y);
            for (; have < count; have++)
            {
                var w = new AuraWisp { Part = part, Mirror = random.Next(2) == 0 };
                if (part == AuraPart.Haze)
                {
                    // Around the car, low, each a slow breath.
                    w.Base = RingPoint(min, max, Between(0f, around), 0.4f, 0.6f, out w.Out);
                    w.Width = HazeWidth;
                    w.Height = HazeTall * carHeight;
                    w.Life = Between(3f, 5f);
                }
                else if (part == AuraPart.Feather)
                {
                    StartFeather(w, car);
                }
                else
                {
                    w.Base = RingPoint(min, max, Between(0f, around), RingMin, RingMax + 0.3f, out w.Out);
                    w.Base.Z += Between(0f, carHeight);
                    w.Width = w.Height = SpeckSize;
                    w.Life = Between(SpeckLifeMin, SpeckLifeMax);
                    w.Rise = Between(SpeckRiseMin, SpeckRiseMax);
                }
                Wisps.Add(w);
            }
        }

        /// <summary>A feather on an oval around the car, in the world, so the car can leave it behind.</summary>
        void StartFeather(AuraWisp w, FxCar car)
        {
            Vector3 min = car.Min, max = car.Max, up = new Vector3(0f, 0f, 1f);
            w.Anchor = car.At((min.X + max.X) / 2f, (min.Y + max.Y) / 2f, min.Z);
            w.Along = new Vector3(car.Forward.X, car.Forward.Y, 0f);
            if (w.Along.LengthSquared() < 1e-6f)
            {
                w.Along = new Vector3(0f, 1f, 0f);
            }
            w.Along.Normalize();
            w.Across = Vector3.Cross(w.Along, up);
            // An oval through the box's corners is outside it everywhere.
            w.HalfLength = (max.Y - min.Y) / 2f * 1.42f + Between(OrbitMin, OrbitMax);
            w.HalfWidth = (max.X - min.X) / 2f * 1.42f + Between(OrbitMin, OrbitMax);
            w.Angle = Between(0f, 2f * (float)Math.PI);
            w.Spin = Between(SpinMin, SpinMax) * (random.Next(2) == 0 ? -1f : 1f);
            w.Lift = Between(0.2f, max.Z - min.Z + 0.6f);
            w.Rise = Between(-0.03f, 0.08f);
            // Any way round, turning slowly one way or the other.
            w.Tilt = Between(0f, 360f);
            w.TiltSpin = Between(TiltSpinMin, TiltSpinMax) * (random.Next(2) == 0 ? -1f : 1f);
            w.Phase = Between(0f, 2f * (float)Math.PI);
            w.Width = w.Height = Between(FeatherSizeMin, FeatherSizeMax);
            w.Variant = random.Next(2);
            w.Life = Between(FeatherLifeMin, FeatherLifeMax);
        }

        /// <summary>
        /// The point at distance t along the box's outline at its bottom, from its front left corner clockwise seen from
        /// above, pushed out a random inner to outer m; and the way out.
        /// </summary>
        Vector3 RingPoint(Vector3 min, Vector3 max, float t, float inner, float outer, out Vector3 way)
        {
            float width = max.X - min.X, length = max.Y - min.Y;
            t %= 2f * (width + length);
            float x, y;
            if (t < width)
            {
                x = min.X + t;
                y = max.Y;
            }
            else if (t < width + length)
            {
                x = max.X;
                y = max.Y - (t - width);
            }
            else if (t < 2f * width + length)
            {
                x = max.X - (t - width - length);
                y = min.Y;
            }
            else
            {
                x = min.X;
                y = min.Y + (t - 2f * width - length);
            }
            // Out from the box's nearest edge, rounding its corners.
            float dx = x <= min.X ? -1f : x >= max.X ? 1f : 0f, dy = y <= min.Y ? -1f : y >= max.Y ? 1f : 0f;
            if (dx != 0f && dy != 0f)
            {
                dx *= 0.7071f;
                dy *= 0.7071f;
            }
            way = new Vector3(dx, dy, 0f);
            float push = Between(inner, outer);
            return new Vector3(x + dx * push, y + dy * push, min.Z);
        }

        /// <summary>A random point over the middle of the roof.</summary>
        Vector3 RoofPoint(Vector3 min, Vector3 max)
        {
            float midX = (min.X + max.X) / 2f, midY = (min.Y + max.Y) / 2f;
            return new Vector3(midX + Between(-0.3f, 0.3f) * (max.X - min.X), midY + Between(-0.25f, 0.25f) * (max.Y - min.Y), max.Z - 0.15f);
        }

        float Between(float low, float high) => low + (high - low) * (float)random.NextDouble();

        /// <summary>A piece's opacity from its age, 0 to 1; sheets are always 1, as the drawer fades them by the level.</summary>
        public static float Fade(AuraWisp w)
        {
            if (w.Part == AuraPart.Sheet)
            {
                return 1f;
            }
            float fadeIn = w.Part == AuraPart.Haze ? HazeFade : w.Part == AuraPart.Feather ? FeatherFade : FadeIn;
            float fadeOut = w.Part == AuraPart.Haze ? HazeFade : w.Part == AuraPart.Feather ? FeatherFade : FadeOut;
            return Math.Max(0f, Math.Min(1f, Math.Min(w.Age / fadeIn, (w.Life - w.Age) / fadeOut)));
        }

        /// <summary>A sheet's atlas cell this frame.</summary>
        public static int Cell(AuraWisp w) => w.Variant * Frames + (w.FrameStart + (int)(w.Age * w.FrameRate)) % Frames;

        /// <summary>A sheet's height this frame, breathing slowly.</summary>
        public static float HeightNow(AuraWisp w) => w.Height * (1f + BreathShare * (float)Math.Sin(2.0 * Math.PI * BreathHz * w.Age + w.Phase));

        /// <summary>
        /// How far a sheet is out from its base, m, at a height above it, m: out fastest low down, Bulge by the car's
        /// height, and straight up above that.
        /// </summary>
        public static float OutAt(float height, float carHeight)
        {
            float x = Math.Max(0f, Math.Min(1f, height / Math.Max(0.1f, carHeight)));
            return Bulge * (1f - (1f - x) * (1f - x));
        }

        /// <summary>A sheet's sway from side to side, m, at a share of its height, 0 to 1: none at its base, most at its top.</summary>
        public static float SwayAt(AuraWisp w, float share) =>
            w.SwaySize * share * (float)Math.Sin(2.0 * Math.PI * (w.SwayHz * w.Age - 0.5 * share) + w.Phase);

        /// <summary>How far the top leans back, as a share of the height, at a forward speed, m/s.</summary>
        public static float Lean(float forwardSpeed) => Math.Max(0f, Math.Min(MaxLean, forwardSpeed * LeanPerSpeed));

        /// <summary>A feather's place in the world this frame: around its oval, which grows, bobbing as it drifts up or down.</summary>
        public static Vector3 FeatherAt(AuraWisp w)
        {
            float grow = Spread * w.Age;
            float height = w.Lift + w.Rise * w.Age + Bob * (float)Math.Sin(2.0 * Math.PI * BobHz * w.Age + w.Phase);
            return w.Anchor + w.Along * ((w.HalfLength + grow) * (float)Math.Cos(w.Angle)) + w.Across * ((w.HalfWidth + grow) * (float)Math.Sin(w.Angle))
                + new Vector3(0f, 0f, height);
        }

        /// <summary>A feather's tilt on the screen this frame, deg: turning slowly, and fluttering.</summary>
        public static float FeatherTilt(AuraWisp w) => w.Tilt + w.TiltSpin * w.Age + Flutter * (float)Math.Sin(2.0 * Math.PI * FlutterHz * w.Age + w.Phase);

        /// <summary>A speck's base this frame, risen since it started.</summary>
        public static Vector3 SpeckAt(AuraWisp w) => w.Base + new Vector3(0f, 0f, w.Age * w.Rise);

        /// <summary>
        /// A sphere, by its center and radius, m, is at least partly in the camera's view: forward, right, and up are the
        /// camera's axes; tanX and tanY the tangents of half its field of view across and up.
        /// </summary>
        public static bool InView(Vector3 center, float radius, Vector3 camera, Vector3 forward, Vector3 right, Vector3 up, float tanX, float tanY)
        {
            Vector3 d = center - camera;
            float z = Vector3.Dot(d, forward);
            if (z < -radius)
            {
                return false;
            }
            return Inside(Vector3.Dot(d, right), z, radius, tanX) && Inside(Vector3.Dot(d, up), z, radius, tanY);
        }

        /// <summary>Within both side planes at tan of half the view's angle, by the sphere's offset across and its depth.</summary>
        static bool Inside(float across, float z, float radius, float tan)
        {
            float norm = (float)Math.Sqrt(1f + tan * tan);
            return (Math.Abs(across) - z * tan) / norm <= radius;
        }

        /// <summary>
        /// Fits pieces into left triangles, each piece's own by cost and its core pass's by coreCost: the core pass goes
        /// first, then the farthest pieces by Distance, until the rest fit. Returns whether the core pass stays.
        /// </summary>
        public static bool Fit(List<AuraWisp> pieces, Func<AuraWisp, int> cost, Func<AuraWisp, int> coreCost, int left, bool core)
        {
            int total = 0, coreTotal = 0;
            foreach (AuraWisp p in pieces)
            {
                total += cost(p);
                coreTotal += core ? coreCost(p) : 0;
            }
            if (total + coreTotal <= left)
            {
                return core;
            }
            if (total > left)
            {
                var farthest = new List<AuraWisp>(pieces);
                farthest.Sort((a, b) => b.Distance.CompareTo(a.Distance));
                var dropped = new HashSet<AuraWisp>();
                foreach (AuraWisp p in farthest)
                {
                    if (total <= left)
                    {
                        break;
                    }
                    dropped.Add(p);
                    total -= cost(p);
                }
                pieces.RemoveAll(dropped.Contains);
            }
            return false;
        }
    }
}
