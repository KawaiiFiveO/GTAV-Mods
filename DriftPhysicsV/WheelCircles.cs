using System;
using System.Collections.Generic;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>A circle scribbled around a wheel, which moves with it.</summary>
    sealed class WheelCircle
    {
        /// <summary>Wheel, in DriftSmoke's order, and which of the two circles it is.</summary>
        public int Wheel, Kind, Color;
        /// <summary>Drawings so far; below 0, it has not started.</summary>
        public int Step;
        /// <summary>Turn of the drawing, rad.</summary>
        public float Angle;
    }

    /// <summary>
    /// Circles around the wheels: drawn on, gone over again, then broken up. DriftFx draws them. Uses no game calls, so
    /// tools/driftfx_preview runs it too.
    /// </summary>
    sealed class WheelCircles
    {
        public const int Frames = 4;
        /// <summary>Frame of each drawing.</summary>
        static readonly int[] Sequence = { 0, 1, 2, 1, 2, 3 };
        /// <summary>Radius against the tire's, a cell's half width against the circle's radius, and distance outside the hub as a part of the radius.</summary>
        const float Size = 0.95f, Cover = 0.78f, Out = 0.45f;
        /// <summary>Least part of its width that a circle shows: seen from behind, flat on the wheel, it would be a line; and that a steered one shows.</summary>
        const float LeastWidth = 0.18f, LeastSteered = 0.1f;

        public readonly List<WheelCircle> Circles = new List<WheelCircle>();
        readonly Random random;

        public WheelCircles(Random random)
        {
            this.random = random;
        }

        /// <summary>Starts circles on the rear wheels, the front ones, or both, in place of those there.</summary>
        public void Start(bool rear, bool front)
        {
            Circles.Clear();
            for (int i = 0; i < DriftSmoke.Wheels; i++)
            {
                if (i < DriftSmoke.RearWheels ? rear : front)
                {
                    Circles.Add(new WheelCircle { Wheel = i, Kind = random.Next(2), Color = random.Next(2), Angle = (float)(random.NextDouble() * 2.0 * Math.PI), Step = -random.Next(2) });
                }
            }
        }

        /// <summary>The next drawing.</summary>
        public void Step()
        {
            foreach (WheelCircle c in Circles)
            {
                c.Step++;
                c.Angle += 0.12f * ((float)random.NextDouble() - 0.5f);
            }
            Circles.RemoveAll(c => c.Step >= Sequence.Length);
        }

        /// <summary>Axle turned about up by an angle, rad, to the left.</summary>
        static Vector3 Steer(Vector3 axle, Vector3 up, float angle) => axle * (float)Math.Cos(angle) + Vector3.Cross(up, axle) * (float)Math.Sin(angle);

        /// <summary>Normal, or turned toward the camera until a circle across it shows the least part of its width.</summary>
        static Vector3 Face(Vector3 normal, Vector3 toCamera, float least)
        {
            float facing = Vector3.Dot(normal, toCamera);
            if (facing >= least)
            {
                return normal;
            }
            Vector3 across = toCamera - normal * facing;
            across.Normalize();
            float turn = (float)(Math.Acos(Math.Max(-1f, facing)) - Math.Acos(least));
            return normal * (float)Math.Cos(turn) + across * (float)Math.Sin(turn);
        }

        /// <summary>Cell of the atlas, a row for each kind.</summary>
        public static int Cell(WheelCircle c) => c.Kind * Frames + Sequence[c.Step];

        /// <summary>
        /// The circle's square: its center, and edges to the right and up as seen from outside. False when it does not show.
        /// steering is the front wheels' angle, rad, positive to the left.
        /// </summary>
        public static bool Quad(WheelCircle c, FxCar car, Vector3 hub, float radius, float steering, Vector3 camera, out Vector3 center, out Vector3 x, out Vector3 y)
        {
            center = x = y = Vector3.Zero;
            float side = c.Wheel % 2 == 0 ? -1f : 1f, steer = c.Wheel < DriftSmoke.RearWheels ? 0f : steering;
            Vector3 toCamera = camera - hub, normal = car.Right * side;
            toCamera.Normalize();
            if (c.Step < 0 || Vector3.Dot(normal, toCamera) < -0.6f)
            {
                return false;
            }
            // Turned toward the camera first, then with the steering: the other way around, seen from behind, it would not show.
            Vector3 axle = Steer(normal, car.Up, steer);
            normal = Face(Steer(Face(normal, toCamera, LeastWidth), car.Up, steer), toCamera, LeastSteered);
            float turned = (float)Math.Sqrt(Math.Max(0f, 1f - Vector3.Dot(normal, axle) * Vector3.Dot(normal, axle)));
            float half = radius * Size * (1f + 0.02f * c.Step);
            // Out of the body, which would hide the half that turns inward.
            center = hub + car.Right * (side * radius * (Out + 0.8f * turned));
            Vector3 right = Vector3.Cross(car.Up, normal);
            right.Normalize();
            Vector3 up = Vector3.Cross(normal, right);
            float cos = (float)Math.Cos(c.Angle) * half / Cover, sin = (float)Math.Sin(c.Angle) * half / Cover;
            x = right * cos + up * sin;
            y = up * cos - right * sin;
            return true;
        }
    }
}
