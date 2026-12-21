// Halo aura's rings, with no game calls. Plan: references/car-aura-plan.md, milestone 6.

using System;
using System.Collections.Generic;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>A ribbon of light around the car.</summary>
    sealed class HaloRing
    {
        /// <summary>s</summary>
        public float Age;
        /// <summary>Turn around the car when it started, rad.</summary>
        public float Phase;
        /// <summary>Ribbon in the atlas.</summary>
        public int Variant;
    }

    /// <summary>
    /// The Halo aura's rings: ribbons that start low around the car, one after another, and rise, widen, and fade out, turning
    /// slowly, their edges rippling. Points are in the car's frame.
    /// </summary>
    sealed class HaloRings
    {
        /// <summary>Ribbons in aura_halo.dds.</summary>
        public const int Variants = 4;
        /// <summary>Straight sides of a ring, full and light.</summary>
        public const int Segments = 28, LightSegments = 14;
        /// <summary>Time from one ring to the next, full and light, and a ring's life, s.</summary>
        public const float Gap = 0.5f, LightGap = 1f, Life = 1.5f;
        /// <summary>Fade in, s, and the share of its life after which a ring fades out.</summary>
        const float FadeIn = 0.15f, Hold = 0.35f;
        /// <summary>From start to end: m outside the car's box, bottom edge's height over the box's bottom, and the ribbon's height, m.</summary>
        const float OutStart = 0.35f, OutEnd = 1.5f, UpStart = 0.05f, UpEnd = 1.45f, TallStart = 0.45f, TallEnd = 0.8f;
        /// <summary>How much wider the top edge is, m; waves up and down around a ring, m; each edge's own ripple, m, and its
        /// speed, rad/s; and the ring's turn, rad/s.</summary>
        const float Flare = 0.1f, Wave = 0.065f, Ripple = 0.04f, RippleSpeed = 1.6f, Turn = 0.35f;
        /// <summary>Opacity of a side seen edge on, and the cosine of the angle to the camera from which one is full.</summary>
        const float EdgeFade = 0.5f, EdgeFull = 0.7f;
        /// <summary>Roundness: 2 for an oval; more for a box with round corners.</summary>
        const double Roundness = 2.3;
        readonly Random random;
        float nextIn;

        /// <summary>Oldest first.</summary>
        public readonly List<HaloRing> Rings = new List<HaloRing>();

        public HaloRings(Random random)
        {
            this.random = random;
        }

        /// <summary>Moves the rings on by dt, and starts new ones while on; light starts fewer.</summary>
        public void Update(float dt, bool on, bool light)
        {
            foreach (HaloRing r in Rings)
            {
                r.Age += dt;
            }
            Rings.RemoveAll(r => r.Age >= Life);
            nextIn = on ? nextIn - dt : 0f;
            if (!on || nextIn > 0f)
            {
                return;
            }
            nextIn = Math.Max(0f, nextIn + (light ? LightGap : Gap));
            int last = Rings.Count > 0 ? Rings[Rings.Count - 1].Variant : random.Next(Variants);
            Rings.Add(new HaloRing { Phase = (float)(random.NextDouble() * 2.0 * Math.PI), Variant = (last + 1) % Variants });
        }

        /// <summary>A ring's way from its start to its end, 0 to 1, fastest at first.</summary>
        public static float Grow(HaloRing r)
        {
            float left = 1f - Math.Min(1f, r.Age / Life);
            return 1f - left * left;
        }

        /// <summary>A ring's opacity, 0 to 1.</summary>
        public static float Fade(HaloRing r)
        {
            float gone = Math.Max(0f, Math.Min(1f, (r.Age / Life - Hold) / (1f - Hold)));
            return Math.Min(1f, r.Age / FadeIn) * (float)Math.Pow(1f - gone, 1.5);
        }

        /// <summary>A point of a ring at a share of the way around, 0 to 1, on its bottom or top edge.</summary>
        public static Vector3 Point(HaloRing r, float around, bool top, Vector3 min, Vector3 max)
        {
            float grow = Grow(r), angle = (float)(2.0 * Math.PI) * around + r.Phase + Turn * r.Age;
            float height = UpStart + (UpEnd - UpStart) * grow + Wave * (float)Math.Sin(2f * angle + r.Phase) + (top ? TallStart + (TallEnd - TallStart) * grow : 0f);
            // The edges ripple on their own, so the ribbon's height changes along it.
            height += Ripple * (float)Math.Sin((top ? 3f : 4f) * angle + (top ? 1.7f : 1f) * r.Phase + (top ? 1f : -0.8f) * RippleSpeed * r.Age);
            return Oval(angle, OutStart + (OutEnd - OutStart) * grow + (top ? Flare : 0f), height, min, max);
        }

        /// <summary>
        /// A side's opacity by the cosine of the angle between its way out and the way to the camera: faint edge on, where the
        /// ring turns back and its upright sides would show as a corner.
        /// </summary>
        public static float EdgeOn(float cosine)
        {
            float t = Math.Min(1f, Math.Abs(cosine) / EdgeFull);
            return EdgeFade + (1f - EdgeFade) * t * t * (3f - 2f * t);
        }

        /// <summary>On an oval around the car's box, m out from the middle of its sides.</summary>
        static Vector3 Oval(float angle, float outside, float height, Vector3 min, Vector3 max)
        {
            double c = Math.Cos(angle), s = Math.Sin(angle);
            float r = (float)Math.Pow(Math.Pow(Math.Abs(c), Roundness) + Math.Pow(Math.Abs(s), Roundness), -1.0 / Roundness);
            return new Vector3((min.X + max.X) / 2f + (float)c * r * ((max.X - min.X) / 2f + outside),
                (min.Y + max.Y) / 2f + (float)s * r * ((max.Y - min.Y) / 2f + outside), min.Z + height);
        }

        /// <summary>
        /// How many of the oldest rings to leave out, so the triangles of the rest fit in left; costs are each ring's in view,
        /// oldest first.
        /// </summary>
        public static int LeaveOut(IList<int> costs, int left)
        {
            int total = 0, skip = 0;
            foreach (int cost in costs)
            {
                total += cost;
            }
            while (skip < costs.Count && total > left)
            {
                total -= costs[skip++];
            }
            return skip;
        }
    }
}
