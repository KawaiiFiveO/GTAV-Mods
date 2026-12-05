using System;
using System.Globalization;
using System.IO;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>
    /// Drives a car along a set path, runs the drift effects' motion on it, and writes what would be drawn in each video
    /// frame, for preview.py. Arguments: scenario, wind scale, output file, and Light for that preset.
    /// </summary>
    static class Program
    {
        const float Dt = 1f / 120f, Lean = 0.07f;
        const int StepsPerFrame = 4, Fps = 8;
        static readonly float[] Axles = { -1.3f, 1.35f };

        /// <summary>Speed, m/s, path's turn rate to the left, rad/s, and slide angle, degrees, at a time.</summary>
        static void Drive(string scenario, float t, ref float speed, out float turn, out float slip)
        {
            switch (scenario)
            {
                case "donut":
                    speed = 8.5f;
                    turn = speed / 6f;
                    slip = 50f;
                    break;
                case "switch":
                    // Left, right, left.
                    float phase = (float)Math.Sin(t * 2.0 * Math.PI / 3.2);
                    speed = 17f;
                    slip = 38f * Math.Sign(phase) * (float)Math.Pow(Math.Abs(phase), 0.6);
                    turn = speed / 28f * phase;
                    break;
                case "brake":
                    // Brakes from 1.6 s.
                    speed = t > 1.6f ? Math.Max(3f, speed - 9f * Dt) : 22f;
                    turn = speed / 45f;
                    slip = 32f;
                    break;
                case "slow":
                    // From 1 s, slows down while the angle grows.
                    speed = t > 1f ? Math.Max(8f, speed - 5f * Dt) : 19f;
                    turn = speed / 24f;
                    slip = 35f + 30f * DriftSmoke.Smooth((t - 1f) / 1.5f);
                    break;
                case "circles":
                    speed = 16f;
                    turn = speed / 30f;
                    slip = t < 3.2f ? 35f : 35f - 60f * DriftSmoke.Smooth((t - 3.2f) / 0.6f);
                    break;
                case "spikes":
                    speed = 25f;
                    turn = 0f;
                    slip = 6f * (float)Math.Sin(t * 1.5f);
                    break;
                case "burst":
                    speed = 20f;
                    turn = speed / 45f;
                    slip = 32f;
                    break;
                case "fast":
                    speed = 36f;
                    turn = speed / 100f;
                    slip = 26f;
                    break;
                default:
                    speed = 14f;
                    turn = speed / 22f;
                    slip = 35f;
                    break;
            }
        }

        static void Main(string[] args)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            string scenario = args[0];
            var random = new Random(5);
            var wind = new Wind(new Random(11)) { Scale = float.Parse(args[1]) };
            var smoke = new DriftSmoke(random, wind) { KeepClear = wind.Scale > 0f };
            var accents = new DriftAccents(random, wind) { Preset = args.Length > 3 ? DriftFxPreset.Light : DriftFxPreset.Full };
            var circles = new WheelCircles(random);
            float speed = 22f, path = 0f, accentTime = 0f, lastYaw = 0f, mostMs = 0f;
            bool hasYaw = false;
            Vector3 position = Vector3.Zero;
            Vector3[] hubs = new Vector3[DriftSmoke.Wheels];
            bool[] contact = { true, true, true, true };
            var clock = new System.Diagnostics.Stopwatch();
            int steps = 0;
            using (var w = new StreamWriter(args[2]))
            {
                // Runs 1.5 s before the first frame of steady scenarios, so the smoke is there.
                float from = scenario == "switch" || scenario == "brake" || scenario == "slow" ? 0f : 1.5f, end = from + 4f;
                for (float t = 0f; t < end; t += Dt, steps++)
                {
                    Drive(scenario, t, ref speed, out float turn, out float slip);
                    path += turn * Dt;
                    // Travel to the right of the nose is a nose turned left of the path.
                    float heading = path + slip * (float)Math.PI / 180f;
                    float yaw = hasYaw ? (heading - lastYaw) / Dt : 0f;
                    lastYaw = heading;
                    hasYaw = true;
                    var velocity = new Vector3(-(float)Math.Sin(path), (float)Math.Cos(path), 0f) * speed;
                    position += velocity * Dt;
                    var car = new FxCar
                    {
                        Handle = 1, Position = position + new Vector3(0f, 0f, 0.55f), Velocity = velocity, Speed = speed, SlipAngle = slip, Yaw = yaw,
                        Forward = new Vector3(-(float)Math.Sin(heading), (float)Math.Cos(heading), 0f),
                        Right = new Vector3((float)Math.Cos(heading), (float)Math.Sin(heading), 0f), Up = new Vector3(0f, 0f, 1f),
                        Min = new Vector3(-0.92f, -2.2f, -0.4f), Max = new Vector3(0.92f, 2.3f, 0.8f),
                    };
                    car.GroundUp = car.Up;
                    car.Height = car.Position.Z;
                    for (int i = 0; i < hubs.Length; i++)
                    {
                        hubs[i] = car.At((i % 2 == 0 ? -1f : 1f) * 0.78f, Axles[i / 2], -0.22f);
                    }
                    // The body leans out of the turn; the wheels stay on the road.
                    Vector3 level = car.Right;
                    car.Right = level * (float)Math.Cos(Lean) - car.GroundUp * (float)Math.Sin(Lean);
                    car.Up = car.GroundUp * (float)Math.Cos(Lean) + level * (float)Math.Sin(Lean);
                    bool nitro = scenario == "fast" && t > from + 1.5f;
                    clock.Restart();
                    wind.Update(true, car, nitro, Dt);
                    smoke.Move(true, car, Dt);
                    if (scenario == "burst" && (Crosses(t, from + 0.6f) || Crosses(t, from + 2.4f)))
                    {
                        smoke.Burst(car);
                        accents.Start(AccentEvent.NearMiss, t > from + 2f ? 1 : 0, 1);
                    }
                    smoke.Emit(scenario != "spikes", car, hubs, contact);
                    if (scenario == "spikes" && (Crosses(t, from + 0.4f) || Crosses(t, from + 2.2f)))
                    {
                        accents.Start(t > from + 1f ? AccentEvent.Landing : AccentEvent.Nitro, t > from + 1f ? 0 : 1, 0);
                    }
                    if (scenario == "fast" && Crosses(t, from + 3.2f))
                    {
                        accents.Start(AccentEvent.NitroEnd, 0, 0);
                    }
                    if (scenario == "fast" && Crosses(t, from + 1.5f))
                    {
                        accents.Start(AccentEvent.Nitro, 1, 0);
                    }
                    if (scenario == "fast" && Crosses(t, from + 0.3f))
                    {
                        accents.Start(AccentEvent.Nitro, 0, 0);
                    }
                    if (scenario == "steady" && (Crosses(t, from + 1f) || Crosses(t, from + 2.5f)))
                    {
                        accents.Start(AccentEvent.NearMiss, t > from + 2f ? 1 : 0, 1);
                    }
                    if (scenario == "brake" && Crosses(t, 0.2f))
                    {
                        accents.Start(AccentEvent.DriftStart, 0, 0);
                    }
                    if (scenario == "circles" && (Crosses(t, from + 0.3f) || Crosses(t, from + 2.1f)))
                    {
                        // Drift end's, then those of a change of direction.
                        circles.Start(t < from + 1f, true);
                        accents.Start(t < from + 1f ? AccentEvent.DriftEnd : AccentEvent.DirectionChange, 0, t < from + 1f ? 0 : -1);
                    }
                    accents.UpdateDrifting(scenario != "spikes", Dt);
                    accents.Move(Dt);
                    accentTime += Dt;
                    if (accentTime >= 1f / Fps)
                    {
                        accentTime -= 1f / Fps;
                        accents.Step(true, car, Fps);
                        circles.Step();
                    }
                    if (t > 1f)
                    {
                        mostMs = Math.Max(mostMs, (float)clock.Elapsed.TotalMilliseconds);
                    }
                    if (t >= from && steps % StepsPerFrame == 0)
                    {
                        Write(w, car, path, smoke, accents, circles, hubs, -slip * (float)Math.PI / 180f * 0.8f);
                    }
                }
            }
            Console.WriteLine($"{scenario}: {smoke.Puffs.Count} puffs, at most {mostMs:F2} ms per step");
        }

        static bool Crosses(float t, float at) => t >= at && t - Dt < at;

        static string V(Vector3 v) => $"{v.X:F3} {v.Y:F3} {v.Z:F3}";

        const int ViewWidth = 640, ViewHeight = 360;
        const float Fov = 50f, CameraNear = DriftSmoke.CameraNear;

        /// <summary>Writes each view's camera, car, and what DriftFx would draw: squares by center and edges, in pixels.</summary>
        static void Write(StreamWriter w, FxCar car, float path, DriftSmoke smoke, DriftAccents accents, WheelCircles circles, Vector3[] hubs, float steering)
        {
            // Chase camera: behind, between the nose and the path, as the game's.
            var along = new Vector3(-(float)Math.Sin(path), (float)Math.Cos(path), 0f);
            Vector3 chase = along * 0.75f + car.Forward * 0.25f;
            chase.Normalize();
            var across = new Vector3(along.Y, -along.X, 0f);
            WriteView(w, "chase", car, smoke, accents, circles, hubs, steering, car.Position - chase * 5.8f + new Vector3(0f, 0f, 1.2f), car.Position + chase * 2f + new Vector3(0f, 0f, 0.7f));
            WriteView(w, "side", car, smoke, accents, circles, hubs, steering, car.Position - across * 9.5f - along * 1.5f + new Vector3(0f, 0f, 1.6f), car.Position - along * 2f);
        }

        static void WriteView(StreamWriter w, string name, FxCar car, DriftSmoke smoke, DriftAccents accents, WheelCircles circles, Vector3[] hubs, float steering, Vector3 eye, Vector3 target)
        {
            Vector3 forward = target - eye;
            forward.Normalize();
            Vector3 right = Vector3.Cross(forward, new Vector3(0f, 0f, 1f));
            right.Normalize();
            Vector3 up = Vector3.Cross(right, forward);
            var view = new FxView { Camera = eye, Forward = forward, Right = right, Up = up };
            view.SetCar(car);
            float focal = ViewHeight / 2f / (float)Math.Tan(Fov * Math.PI / 360.0);
            w.WriteLine($"view {name} {V(eye)} {V(forward)} {V(right)} {V(up)} {focal:F3} {V(car.Position)} {V(car.Forward)} {V(car.Right)} {car.Speed:F2}");
            foreach (Puff p in smoke.Puffs)
            {
                float depth = Vector3.Dot(p.Position - eye, forward), distance = (p.Position - eye).Length();
                if (depth > 0.3f && distance > CameraNear)
                {
                    float width = smoke.HalfWidth(p, ref view), half = width / 0.78f;
                    smoke.Axes(p, ref view, out Vector3 x, out Vector3 y);
                    w.WriteLine($"puff {depth:F3} {Quad(p.Position, x * half, y * half)} {p.Shade:F3} {p.Variant * DriftSmoke.Frames + DriftSmoke.Frame(p)} {(p.Mirror ? 1 : 0)} {DriftSmoke.RimShift(width) * focal / depth:F2}");
                }
            }
            foreach (WheelCircle c in circles.Circles)
            {
                if (WheelCircles.Quad(c, car, hubs[c.Wheel], DriftSmoke.WheelRadius, steering, eye, out Vector3 center, out Vector3 x, out Vector3 y))
                {
                    w.WriteLine($"circle {Vector3.Dot(center - eye, forward):F3} {Quad(center, x, y)} {c.Color} {WheelCircles.Cell(c)} 0 {(Vector3.Dot(car.Right, eye - car.Position) * (c.Wheel % 2 == 0 ? -1f : 1f) > -0.5f ? 1 : 0)}");
                }
            }
            foreach (Spikes s in accents.Spikes)
            {
                DriftAccents.SpikesQuad(s, car, eye, out Vector3 center, out Vector3 x, out Vector3 y, out bool mirror);
                w.WriteLine($"spikes {Vector3.Dot(center - eye, forward):F3} {Point(center - x + y)} {Point(center + x + y)} {Point(center + x - y)} {Point(center - x - y)} {s.Color} {s.Frame} {(mirror ? 1 : 0)}");
            }
            foreach (Accent a in accents.Accents)
            {
                float depth = Vector3.Dot(a.Position - eye, forward);
                if (depth > CameraNear)
                {
                    double angle = DriftAccents.AngleOf(a, right, up) * Math.PI / 180.0;
                    float half = a.Size / 2f * DriftAccents.NearScale(depth), sin = (float)Math.Sin(angle) * half, cos = (float)Math.Cos(angle) * half;
                    w.WriteLine($"accent {depth:F3} {Quad(a.Position, right * cos + up * sin, up * cos - right * sin)} {a.Color} {a.Kind} {a.Frame}");
                }
            }

            string Point(Vector3 p)
            {
                float k = focal / Math.Max(0.3f, Vector3.Dot(p - eye, forward));
                return $"{ViewWidth / 2f + Vector3.Dot(p - eye, right) * k:F2} {ViewHeight / 2f - Vector3.Dot(p - eye, up) * k:F2}";
            }

            string Quad(Vector3 center, Vector3 x, Vector3 y)
            {
                Vector3 d = center - eye;
                float k = focal / Vector3.Dot(d, forward);
                return $"{ViewWidth / 2f + Vector3.Dot(d, right) * k:F2} {ViewHeight / 2f - Vector3.Dot(d, up) * k:F2} "
                    + $"{Vector3.Dot(x, right) * k:F2} {-Vector3.Dot(x, up) * k:F2} {Vector3.Dot(y, right) * k:F2} {-Vector3.Dot(y, up) * k:F2}";
            }
        }
    }
}
