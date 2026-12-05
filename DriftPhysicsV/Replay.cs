// Replay: takes of the player's driving, played back under the game's physics for Car Camera shots.
// Plan: references/car-camera-plan.md.

using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;
using Control = GTA.Control;

namespace DriftPhysics
{
    enum ReplayAfter { Left, Back }

    enum ReplayTraffic { Cleared, Thinned, Normal }

    /// <summary>One frame of a take: the car's state, measured, and the player's inputs.</summary>
    struct ReplayFrame
    {
        /// <summary>Seconds from the take's start, as the sum of the game's frame times.</summary>
        public float Time;
        public Vector3 Position, Velocity;
        public Quaternion Rotation;
        /// <summary>Angular velocity in world axes, rad/s.</summary>
        public Vector3 Spin;
        /// <summary>Inputs: steering, -1 to 1, positive left, as VehicleState; throttle and brake, 0 to 1.</summary>
        public float Steer, Throttle, Brake;
        public bool Handbrake, Nitro;
        public float NitroLevel;
    }

    /// <summary>
    /// Records the player's car each frame: into a buffer of the last BufferLength s while it is on, and into a take while
    /// the player records one. Plays the take back: the car is moved to its first frame, the recorded inputs drive it, and
    /// its velocity and spin are nudged each frame toward the recording, or the car moved there when it strays too far.
    /// </summary>
    sealed class Replay
    {
        const float MaxTakeLength = 300f;
        /// <summary>Rates the correction pulls the car's position and rotation in, 1/s, and blends its velocity and spin, 1/s.</summary>
        const float PositionGain = 2f, RotationGain = 4f, VelocityBlend = 6f;
        /// <summary>Gap in position, m, and rotation, deg, beyond which the car is moved to the recording.</summary>
        const float SnapDistance = 5f, SnapAngle = 60f;
        /// <summary>Spacing, m, and radius, m, of the areas cleared of traffic along a take at its start.</summary>
        const float ClearSpacing = 40f, ClearRadius = 60f;
        /// <summary>Real time without the clock's minute changing, ms, after which it is taken as paused.</summary>
        const int ClockPausedAfter = 4000;
        /// <summary>Distance from the car, m, within which other vehicles are checked for contact.</summary>
        const float ContactReach = 8f;

        public bool BufferOn;
        public float BufferLength = 60f, InstantLength = 15f;
        public ReplayAfter After = ReplayAfter.Left;
        public ReplayTraffic Traffic = ReplayTraffic.Cleared;
        public float SlowMotion = 1f;
        /// <summary>Called with each message for the player.</summary>
        public Action<string> Notify;

        readonly List<ReplayFrame> buffer = new List<ReplayFrame>();
        int bufferVehicle;
        float bufferTime;
        List<ReplayFrame> recording;
        int recordingVehicle;
        float recordingTime;
        List<ReplayFrame> take;

        // Playback.
        Vehicle car;
        float time;
        int index;
        Vector3 backPosition, backVelocity;
        Quaternion backRotation;
        bool pausedClock;
        int clockMinute = -1, clockChanged;

        public bool Recording => recording != null;
        public bool Playing => car != null;
        public bool HasTake => take != null && take.Count > 1;
        public float TakeLength => HasTake ? take[take.Count - 1].Time : 0f;
        /// <summary>Nitro tank where the replay starts.</summary>
        public float StartNitroLevel => Playing ? Sample(time).NitroLevel : 0f;
        /// <summary>Started this frame; Car Camera turns on with it.</summary>
        public event Action Started, Stopped;

        public void Load(IniFile ini)
        {
            BufferOn = ini.GetValue("Replay", "Buffer", false);
            BufferLength = Clamp(ini.GetValue("Replay", "BufferLength", 60f), 10f, 300f);
            InstantLength = Clamp(ini.GetValue("Replay", "InstantLength", 15f), 2f, 300f);
            After = Parse(ini.GetValue("Replay", "After", "Left"), ReplayAfter.Left);
            Traffic = Parse(ini.GetValue("Replay", "Traffic", "Cleared"), ReplayTraffic.Cleared);
            SlowMotion = Clamp(ini.GetValue("Replay", "SlowMotion", 1f), 0.1f, 1f);
            if (!BufferOn)
            {
                buffer.Clear();
            }
        }

        public void SetBuffer(bool on)
        {
            BufferOn = on;
            if (!on)
            {
                buffer.Clear();
            }
        }

        /// <summary>Starts recording a take, or stops it and keeps it.</summary>
        public void ToggleTake()
        {
            if (Playing)
            {
                return;
            }
            if (recording == null)
            {
                recording = new List<ReplayFrame>();
                recordingVehicle = 0;
                recordingTime = 0f;
                Notify?.Invoke("recording a take.");
                return;
            }
            KeepTake(recording);
            recording = null;
        }

        /// <summary>The whole buffer becomes the take, and plays from InstantLength s before its end.</summary>
        public void Instant(Vehicle current)
        {
            if (Playing)
            {
                return;
            }
            if (!BufferOn)
            {
                Notify?.Invoke("turn the replay buffer on first.");
                return;
            }
            if (buffer.Count < 2)
            {
                Notify?.Invoke("nothing recorded yet.");
                return;
            }
            if (recording != null)
            {
                recording = null;
                Notify?.Invoke("take recording stopped for the instant replay.");
            }
            take = Rebase(buffer);
            Play(current, Math.Max(0f, TakeLength - InstantLength));
        }

        /// <summary>Plays the take, or stops it while it plays.</summary>
        public void TogglePlay(Vehicle current)
        {
            if (Playing)
            {
                Stop();
                return;
            }
            if (recording != null)
            {
                // Playing ends a take being recorded, and plays it.
                KeepTake(recording);
                recording = null;
            }
            Play(current);
        }

        void KeepTake(List<ReplayFrame> frames)
        {
            if (frames.Count < 2)
            {
                Notify?.Invoke("take too short; nothing kept.");
                return;
            }
            take = Rebase(frames);
            Notify?.Invoke($"take kept: {TakeLength:0.0} s.");
        }

        void Play(Vehicle current, float startAt = 0f)
        {
            if (!HasTake)
            {
                Notify?.Invoke("no take yet.");
                return;
            }
            Ped player = Game.Player.Character;
            if (current == null || !current.Exists() || current.IsDead || current.Driver != player)
            {
                Notify?.Invoke("get in a car first.");
                return;
            }
            car = current;
            backPosition = car.Position;
            backRotation = car.Quaternion;
            backVelocity = car.Velocity;
            time = startAt;
            index = 0;
            Function.Call(Hash.SET_VEHICLE_FIXED, car);
            MoveTo(Sample(time));
            if (Traffic == ReplayTraffic.Cleared)
            {
                ClearAlongTake();
            }
            pausedClock = !ClockPaused();
            if (pausedClock)
            {
                Function.Call(Hash.PAUSE_CLOCK, true);
            }
            Started?.Invoke();
        }

        public void Stop()
        {
            if (car == null)
            {
                return;
            }
            if (After == ReplayAfter.Back && car.Exists())
            {
                Function.Call(Hash.SET_ENTITY_COORDS_NO_OFFSET, car, backPosition.X, backPosition.Y, backPosition.Z, false, false, false);
                car.Quaternion = backRotation;
                car.Velocity = backVelocity;
            }
            if (pausedClock)
            {
                Function.Call(Hash.PAUSE_CLOCK, false);
                // Running again from now, so the next replay doesn't take it as paused.
                clockChanged = Game.GameTime;
            }
            Function.Call(Hash.SET_TIME_SCALE, 1f);
            car = null;
            Stopped?.Invoke();
        }

        /// <summary>
        /// Early in the frame, after VehicleState's measurement: during a replay, gives DriftPhysicsV's modules and nitro the
        /// recorded inputs in place of the player's.
        /// </summary>
        public void SetInputs(VehicleState state, Nitro nitro)
        {
            nitro.HeldOverride = null;
            if (!Playing)
            {
                return;
            }
            if (!StillPlayable())
            {
                Stop();
                return;
            }
            ReplayFrame f = Sample(time);
            state.SteerInput = f.Steer;
            state.ThrottleInput = f.Throttle;
            state.BrakeInput = f.Brake;
            state.HandbrakeInput = f.Handbrake;
            nitro.HeldOverride = f.Nitro;
        }

        /// <summary>
        /// Late in the frame, after the physics modules: records, and during a replay, drives and corrects the car and holds
        /// the world.
        /// </summary>
        public void Update(VehicleState state, bool hasCar, Nitro nitro)
        {
            WatchClock();
            if (Playing)
            {
                Drive(state);
                return;
            }
            bool driving = hasCar && state.Vehicle.Driver == Game.Player.Character;
            if (!driving)
            {
                if (recording != null && recording.Count > 0)
                {
                    // Out of the car: the take ends there.
                    KeepTake(recording);
                    recording = null;
                }
                return;
            }
            float dt = Game.LastFrameTime;
            ReplayFrame frame = Measure(state, nitro);
            if (BufferOn)
            {
                if (state.Vehicle.Handle != bufferVehicle)
                {
                    buffer.Clear();
                    bufferVehicle = state.Vehicle.Handle;
                    bufferTime = 0f;
                }
                bufferTime += dt;
                frame.Time = bufferTime;
                buffer.Add(frame);
                int old = buffer.FindIndex(f => f.Time >= bufferTime - BufferLength);
                if (old > 0)
                {
                    buffer.RemoveRange(0, old);
                }
            }
            if (recording != null)
            {
                if (recording.Count > 0 && state.Vehicle.Handle != recordingVehicle)
                {
                    KeepTake(recording);
                    recording = null;
                    return;
                }
                recordingVehicle = state.Vehicle.Handle;
                recordingTime += dt;
                frame.Time = recordingTime;
                recording.Add(frame);
                if (recordingTime >= MaxTakeLength)
                {
                    KeepTake(recording);
                    recording = null;
                }
            }
        }

        public void Dispose()
        {
            Stop();
        }

        ReplayFrame Measure(VehicleState state, Nitro nitro)
        {
            Vehicle v = state.Vehicle;
            return new ReplayFrame
            {
                Position = v.Position,
                Velocity = v.Velocity,
                Rotation = v.Quaternion,
                Spin = state.WorldSpin,
                Steer = state.SteerInput,
                Throttle = state.ThrottleInput,
                Brake = state.BrakeInput,
                Handbrake = state.HandbrakeInput,
                Nitro = nitro.Held,
                NitroLevel = nitro.Level,
            };
        }

        void Drive(VehicleState state)
        {
            if (!StillPlayable())
            {
                Stop();
                return;
            }
            Function.Call(Hash.SET_TIME_SCALE, SlowMotion);
            HoldWorld();
            // Getting out mid-take would leave the car driving itself.
            Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, (int)Control.VehicleExit, true);
            time += Game.LastFrameTime;
            if (time >= TakeLength)
            {
                Stop();
                return;
            }
            ReplayFrame f = Sample(time);
            // The game drives the car from its controls; their steering is -1 for full left, and the frame's positive left.
            Function.Call(Hash.SET_CONTROL_VALUE_NEXT_FRAME, 0, (int)Control.VehicleMoveLeftRight, -f.Steer);
            Function.Call(Hash.SET_CONTROL_VALUE_NEXT_FRAME, 0, (int)Control.VehicleAccelerate, f.Throttle);
            Function.Call(Hash.SET_CONTROL_VALUE_NEXT_FRAME, 0, (int)Control.VehicleBrake, f.Brake);
            Function.Call(Hash.SET_CONTROL_VALUE_NEXT_FRAME, 0, (int)Control.VehicleHandbrake, f.Handbrake ? 1f : 0f);
            if (HittingTraffic())
            {
                // Keeps the recorded speed through another vehicle, which the crash knocks aside.
                car.Velocity = f.Velocity;
            }
            Correct(f, state);
        }

        /// <summary>Nudges the car's velocity and spin toward the recording, or moves it there when it strays too far.</summary>
        void Correct(ReplayFrame f, VehicleState state)
        {
            Vector3 gap = f.Position - car.Position;
            Quaternion turn = f.Rotation * Quaternion.Invert(car.Quaternion);
            if (turn.W < 0f)
            {
                turn = new Quaternion(-turn.X, -turn.Y, -turn.Z, -turn.W);
            }
            float angle = 2f * (float)Math.Acos(Math.Min(1f, turn.W));
            if (gap.Length() > SnapDistance || angle * 180f / Math.PI > SnapAngle)
            {
                MoveTo(f);
                return;
            }
            float dt = Game.LastFrameTime;
            float blend = 1f - (float)Math.Exp(-VelocityBlend * dt);
            Vector3 velocity = car.Velocity;
            car.Velocity = velocity + (f.Velocity + gap * PositionGain - velocity) * blend;

            Vector3 axis = new Vector3(turn.X, turn.Y, turn.Z);
            float sin = axis.Length();
            Vector3 pull = sin > 1e-5f ? axis / sin * (angle * RotationGain) : Vector3.Zero;
            Vector3 spin = state.Vehicle == car ? state.AppliedWorldSpin : f.Spin;
            Vector3 target = spin + (f.Spin + pull - spin) * blend;
            car.LocalRotationVelocity = ToLocal(car, target);
        }

        /// <summary>The car is touching another vehicle.</summary>
        bool HittingTraffic()
        {
            foreach (Vehicle v in World.GetNearbyVehicles(car.Position, ContactReach))
            {
                if (v.Handle != car.Handle && Function.Call<bool>(Hash.IS_ENTITY_TOUCHING_ENTITY, car, v))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Puts the car at a frame's place, rotation, velocity, and spin at once.</summary>
        void MoveTo(ReplayFrame f)
        {
            Function.Call(Hash.SET_ENTITY_COORDS_NO_OFFSET, car, f.Position.X, f.Position.Y, f.Position.Z, false, false, false);
            car.Quaternion = f.Rotation;
            car.Velocity = f.Velocity;
            car.LocalRotationVelocity = ToLocal(car, f.Spin);
        }

        /// <summary>The take at time t, between its frames: place and rotation blended, inputs from the earlier frame.</summary>
        ReplayFrame Sample(float t)
        {
            while (index < take.Count - 2 && take[index + 1].Time <= t)
            {
                index++;
            }
            ReplayFrame a = take[index], b = take[index + 1];
            float span = b.Time - a.Time;
            float s = span > 1e-5f ? Clamp((t - a.Time) / span, 0f, 1f) : 0f;
            ReplayFrame f = a;
            f.Time = t;
            f.Position = Vector3.Lerp(a.Position, b.Position, s);
            f.Velocity = Vector3.Lerp(a.Velocity, b.Velocity, s);
            f.Rotation = Quaternion.Slerp(a.Rotation, b.Rotation, s);
            f.Spin = Vector3.Lerp(a.Spin, b.Spin, s);
            return f;
        }

        bool StillPlayable()
        {
            Ped player = Game.Player.Character;
            return car != null && car.Exists() && !car.IsDead && player.IsInVehicle(car) && !player.IsDead
                && !Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE);
        }

        void HoldWorld()
        {
            if (Traffic == ReplayTraffic.Normal)
            {
                return;
            }
            float density = Traffic == ReplayTraffic.Cleared ? 0f : 0.3f;
            Function.Call(Hash.SET_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME, density);
            Function.Call(Hash.SET_RANDOM_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME, density);
            Function.Call(Hash.SET_PARKED_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME, density);
            Function.Call(Hash.SET_PED_DENSITY_MULTIPLIER_THIS_FRAME, density);
            Function.Call(Hash.SET_SCENARIO_PED_DENSITY_MULTIPLIER_THIS_FRAME, density, density);
        }

        /// <summary>Removes traffic and peds near the take's path, but no mission or kept vehicles and peds.</summary>
        void ClearAlongTake()
        {
            Vector3 last = new Vector3(float.MaxValue, 0f, 0f);
            Ped player = Game.Player.Character;
            foreach (ReplayFrame f in take)
            {
                if ((f.Position - last).Length() < ClearSpacing)
                {
                    continue;
                }
                last = f.Position;
                foreach (Vehicle v in World.GetNearbyVehicles(f.Position, ClearRadius))
                {
                    if (v.Handle == car.Handle || v.IsPersistent)
                    {
                        continue;
                    }
                    bool keep = false;
                    foreach (Ped p in v.Occupants)
                    {
                        keep |= p == player || p.IsPersistent;
                    }
                    if (keep)
                    {
                        continue;
                    }
                    foreach (Ped p in v.Occupants)
                    {
                        p.Delete();
                    }
                    v.Delete();
                }
                foreach (Ped p in World.GetNearbyPeds(f.Position, ClearRadius))
                {
                    if (p != player && !p.IsPersistent && !p.IsInVehicle())
                    {
                        p.Delete();
                    }
                }
            }
        }

        /// <summary>Notes when the clock's minute last changed, to tell whether something else paused it.</summary>
        void WatchClock()
        {
            int minute = Function.Call<int>(Hash.GET_CLOCK_MINUTES);
            if (minute != clockMinute)
            {
                clockMinute = minute;
                clockChanged = Game.GameTime;
            }
        }

        bool ClockPaused() => clockMinute >= 0 && Game.GameTime - clockChanged > ClockPausedAfter;

        /// <summary>Frames with times from 0, the first frame's.</summary>
        static List<ReplayFrame> Rebase(List<ReplayFrame> frames)
        {
            float start = frames[0].Time;
            var rebased = new List<ReplayFrame>(frames.Count);
            foreach (ReplayFrame f in frames)
            {
                ReplayFrame g = f;
                g.Time -= start;
                rebased.Add(g);
            }
            return rebased;
        }

        static Vector3 ToLocal(Vehicle v, Vector3 world)
        {
            return new Vector3(Vector3.Dot(world, v.RightVector), Vector3.Dot(world, v.ForwardVector), Vector3.Dot(world, v.UpVector));
        }

        static T Parse<T>(string text, T fallback) where T : struct
        {
            return Enum.TryParse(text.Trim(), true, out T value) && Enum.IsDefined(typeof(T), value) ? value : fallback;
        }

        static float Clamp(float value, float min, float max) => Math.Max(min, Math.Min(max, value));
    }
}
