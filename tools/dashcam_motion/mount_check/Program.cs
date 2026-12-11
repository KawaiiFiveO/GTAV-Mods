using System;
using System.Globalization;
using System.IO;
using System.Linq;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>
    /// Drives a car along a set path and runs the dash cam's Mount motion on it; writes the camera's angles against the
    /// car each frame, and the mount's steady lean at 8 m/s², for check.py. Arguments: scenario, preset (Road or Track),
    /// frame rate, cruise speed in km/h, and output file; then numbers to change, as Name=value, with BodyFrequency and
    /// BodyDamping as three numbers joined with commas.
    /// </summary>
    static class Program
    {
        static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "euler")
            {
                return EulerCheck();
            }
            string scenario = args[0];
            MountPreset preset = Copy(args[1] == "Track" ? MountPreset.Track : MountPreset.Road);
            float fps = float.Parse(args[2], CultureInfo.InvariantCulture);
            float cruise = float.Parse(args[3], CultureInfo.InvariantCulture) / 3.6f;
            float dt = 1f / fps;
            float duration = scenario == "cruise" || scenario == "dirt" ? 120f : 8f;
            var mount = new DashMount(new Random(1)) { Preset = preset };
            for (int i = 5; i < args.Length; i++)
            {
                Set(mount, args[i]);
            }
            mount.Restart();
            bool rear = scenario == "rear";

            using (var w = new StreamWriter(args[4]))
            {
                w.WriteLine("t,speed,car_heading,car_pitch,car_roll,rel_yaw,rel_pitch,rel_roll,rise,lean_pitch,lean_roll");
                float leanPitch = Lean(mount.Lever, preset.Frequency[0]), leanRoll = -Lean(mount.Lever, preset.Frequency[1]);
                Vector3 position = Vector3.Zero;
                float heading = 0f, speed = 20f, up = 0f;
                for (int n = 0; n * dt < duration; n++)
                {
                    float t = n * dt;
                    float pitch = 0f, roll = 0f, contact = 1f, rough = 0f;
                    switch (scenario)
                    {
                        case "cruise":
                        case "rear":
                            speed = cruise;
                            break;
                        case "dirt":
                            speed = cruise;
                            rough = 1f;
                            break;
                        case "air":
                            speed = cruise;
                            contact = t > 2f && t < 4f ? 0f : 1f;
                            break;
                        case "brake":
                            // 8 m/s² from 2 s to a stop.
                            speed = t < 2f ? 20f : Math.Max(0f, 20f - 8f * (t - 2f));
                            break;
                        case "turn":
                            // Left at 8 m/s² sideways from 2 s; the body rolls 3° out of the turn.
                            if (t > 2f)
                            {
                                heading += (float)(speed / 50f * dt * 180.0 / Math.PI);
                                roll = 3f * (float)Math.Min(1.0, (t - 2f) / 0.5);
                            }
                            break;
                        case "bump":
                            // A bump at 2 s: up at 2 m/s for one frame, then the body pitches on its springs at 1.5 Hz.
                            up = n == (int)(2f * fps) ? 2f : 0f;
                            if (t > 2f)
                            {
                                pitch = 2f * (float)(Math.Exp(-(t - 2f) * 3.0) * Math.Sin(2.0 * Math.PI * 1.5 * (t - 2f)));
                            }
                            break;
                        case "teleport":
                            if (n == (int)(2f * fps))
                            {
                                position += new Vector3(500f, 0f, 0f);
                                heading += 90f;
                            }
                            break;
                    }
                    Vector3 forward = CarShots.Forward(heading, 0f);
                    var velocity = forward * speed + new Vector3(0f, 0f, up);
                    position += velocity * dt;
                    var car = new CarPose { Position = position, Velocity = velocity, Heading = heading, Pitch = pitch, Roll = roll, Up = new Vector3(0f, 0f, 1f) };
                    mount.Pose(car, rear ? 180f : 0f, 0f, rough, contact, dt, out float ch, out float cp, out float cr);
                    Rot3 rel = Rot3.FromEuler(heading, pitch, roll).Transposed() * Rot3.FromEuler(ch, cp, cr);
                    if (rear)
                    {
                        rel = rel * Rot3.FromEuler(180f, 0f, 0f).Transposed();
                    }
                    rel.ToEuler(out float ry, out float rp, out float rr);
                    w.WriteLine(string.Join(",", new[] { t, speed, heading, pitch, roll, ry, rp, rr, mount.Rise, leanPitch, leanRoll }.Select(v => v.ToString("G6", CultureInfo.InvariantCulture))));
                }
            }
            return 0;
        }

        static MountPreset Copy(MountPreset p) => new MountPreset
        {
            Frequency = p.Frequency,
            Damping = p.Damping,
            Gain = p.Gain,
            Body = new BodyPreset
            {
                Frequency = (float[])p.Body.Frequency.Clone(),
                Damping = (float[])p.Body.Damping.Clone(),
                HopFrequency = p.Body.HopFrequency,
                HopDamping = p.Body.HopDamping,
            },
        };

        static void Set(DashMount mount, string arg)
        {
            string[] kv = arg.Split('=');
            float[] values = kv[1].Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            RoadModel road = mount.Road;
            switch (kv[0])
            {
                case "Scale": road.Scale = values[0]; break;
                case "Roughness": road.Roughness = values[0]; break;
                case "RoughGround": road.RoughGround = values[0]; break;
                case "CrossShare": road.CrossShare = values[0]; break;
                case "YawShare": road.YawShare = values[0]; break;
                case "SpeedExponent": road.SpeedExponent = values[0]; break;
                case "FrequencyLimit": road.FrequencyLimit = values[0]; break;
                case "BodyFrequency": mount.Preset.Body.Frequency = values; break;
                case "BodyDamping": mount.Preset.Body.Damping = values; break;
                default: throw new ArgumentException(arg);
            }
        }

        /// <summary>Mount's steady lean at 8 m/s², deg.</summary>
        static float Lean(float lever, float frequency) => (float)(lever * 8.0 / Math.Pow(2.0 * Math.PI * frequency, 2) * 180.0 / Math.PI);

        /// <summary>Angles back from their rotation, at random; prints the largest error, deg.</summary>
        static int EulerCheck()
        {
            var random = new Random(1);
            float worst = 0f;
            for (int i = 0; i < 100000; i++)
            {
                float h = (float)(random.NextDouble() * 360 - 180), p = (float)(random.NextDouble() * 170 - 85), r = (float)(random.NextDouble() * 360 - 180);
                Rot3.FromEuler(h, p, r).ToEuler(out float h2, out float p2, out float r2);
                worst = Math.Max(worst, Math.Max(Math.Abs(CarShots.Wrap(h - h2)), Math.Max(Math.Abs(p - p2), Math.Abs(CarShots.Wrap(r - r2)))));
            }
            Vector3 f = CarShots.Forward(30f, 10f);
            Rot3 m = Rot3.FromEuler(30f, 10f, 25f);
            float column = (f - new Vector3(m.M01, m.M11, m.M21)).Length();
            Console.WriteLine($"euler round trip, largest error {worst:G3} deg; forward column off Forward() by {column:G3}");
            return worst < 0.01f && column < 1e-5f ? 0 : 1;
        }
    }
}
