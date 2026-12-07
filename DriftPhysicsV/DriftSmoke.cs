using System;
using System.Collections.Generic;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>A puff of drift smoke.</summary>
    sealed class Puff
    {
        public Vector3 Position, Velocity;
        /// <summary>Velocity averaged over a short time, for stretching.</summary>
        public Vector3 Flow;
        /// <summary>A point of the ground where it came from, and its direction up.</summary>
        public Vector3 Ground, GroundUp = new Vector3(0f, 0f, 1f);
        /// <summary>Age and life, seconds.</summary>
        public float Time, Life = DriftSmoke.SmokeLife;
        /// <summary>How much faster than its age it grows and changes color, 1 or more.</summary>
        public float Pace = 1f;
        public float Scale, Distance;
        /// <summary>Angle at its start, degrees, and the turn since then, rad, around each world axis.</summary>
        public float Angle;
        public Vector3 Turned;
        public int Variant;
        public bool Mirror;
        /// <summary>Number of the drift it is from, for the outline's color.</summary>
        public int Drift;
        /// <summary>Direction a streamer points in.</summary>
        public Vector3 Heading;
        /// <summary>
        /// The burst's arm it flows through, or null for the trail's; its place along it, 0 at the tire to 1; how far along it
        /// gets; its place from the tire, m, and how far the air has moved that.
        /// </summary>
        public BurstArm Arm;
        public float Along, Reach;
        public Vector3 Local, Off;

        /// <summary>Progress of growth and color, 0 to 1.</summary>
        public float Grown => Math.Min(1f, Time * Pace / DriftSmoke.SmokeLife);
        /// <summary>Progress of color, as Grown; an arm's goes from the tire to its end.</summary>
        public float Shade => Arm == null ? Grown : 0.08f + 0.3f * Along;
    }

    /// <summary>
    /// An arm of smoke of a burst, which moves with the car: smoke streams from a rear tire along it, curls at its end, and
    /// breaks up.
    /// </summary>
    sealed class BurstArm
    {
        /// <summary>-1 left, 1 right.</summary>
        public int Side;
        /// <summary>Phase: of its pulses, rad. Carried: time since its last puff, s.</summary>
        public float Time, Size, Phase, Carried;
        /// <summary>Points of its curve from the tire, m: outward, ahead along the car's path, and up.</summary>
        public Vector3 P1, P2, P3;
        public bool Held = true;
    }

    /// <summary>The camera, and the car as it sees it.</summary>
    struct FxView
    {
        public Vector3 Camera, Forward, Right, Up;
        /// <summary>Distance to the car's center, 0 with no car; and where its roof is, right and up over forward.</summary>
        public float CarDistance, RoofRight, RoofUp;

        public void SetCar(FxCar car)
        {
            Vector3 roof = car.At(0f, 0f, car.Max.Z) - Camera;
            float depth = Vector3.Dot(roof, Forward);
            CarDistance = depth > 0.5f ? (car.Position - Camera).Length() : 0f;
            RoofRight = Vector3.Dot(roof, Right) / Math.Max(0.5f, depth);
            RoofUp = Vector3.Dot(roof, Up) / Math.Max(0.5f, depth);
        }
    }

    /// <summary>
    /// Puffs of smoke from the tires, and how they move, grow, and burst; DriftFx draws them. Uses no game calls, so
    /// tools/driftfx_preview runs it too.
    /// </summary>
    sealed class DriftSmoke
    {
        /// <summary>Most puffs, with those behind the camera.</summary>
        public const int MaxPuffs = 220;
        public const int Variants = 8, Frames = 16;
        /// <summary>Variants, in the atlas's order: billows, then heaps with crests, then streamers, which point along their way.</summary>
        const int Billows = 4, Crests = 2;
        /// <summary>Wheels that smoke, the RearWheels rear ones first; left wheels have even indexes.</summary>
        public const int Wheels = 4, RearWheels = 2;

        // Seconds and meters.
        public const float SmokeLife = 1.2f, HoldTime = 0.25f;
        const float SizeNew = 0.25f, SizeOld = 2f, Growth = 1.7f, Spacing = 0.5f;
        /// <summary>
        /// Life in donuts, in wind, so they build up a cloud: up to LongLifeLow m/s, and with a turn of up to DonutLow m in
        /// radius. SmokeLife from LongLifeHigh or DonutHigh.
        /// </summary>
        const float LongLife = 2.2f, LongLifeLow = 8f, LongLifeHigh = 17f, DonutLow = 7f, DonutHigh = 12f;
        /// <summary>
        /// Above this speed, m/s, puffs grow and change color faster in proportion, so both happen over the same distance
        /// behind the tires, before the puffs pass the camera.
        /// </summary>
        const float PaceSpeed = 12f;
        /// <summary>Part of the car's velocity a puff starts with, how fast it takes the air's, 1/s, and its rise, m/s.</summary>
        const float CarVelocity = 0.25f, Drag = 3f, Rise = 0.7f;
        /// <summary>Drag in a full brake gust, 1/s.</summary>
        const float GustDrag = 8f;
        /// <summary>Random speed to each side, m/s, half of it upward; random part of the size; and largest random angle.</summary>
        const float Spread = 1.4f, SizeVariety = 0.3f, MaxAngle = 30f;
        // Size from SizeLow to SizeHigh over the slide angle, degrees, and again over the speed, m/s.
        const float SizeLow = 0.85f, SizeHigh = 1.15f, SlipLow = 15f, SlipHigh = 45f, SpeedLow = 8f, SpeedHigh = 25f;
        // Front tires, against the rear: a thin string of small puffs, at most FrontTrail m long.
        const float FrontSize = 0.5f, FrontSpacing = 0.7f, FrontSpread = 0.35f, FrontTrail = 4.5f;
        // Burst: how long smoke streams into each arm, time between its puffs, and their life, s; width of the puffs at the tire
        // and at most, m, at a BurstSize of 1; pulses per s, and how much they change the size; how much less far the last
        // puffs get; and how much of the turbulence moves them.
        const float ArmTime = 0.75f, ArmSpacing = 0.032f, ArmLife = 0.95f, ArmThin = 0.35f, ArmThick = 1.05f, ArmPulses = 4.2f, ArmPulse = 0.3f;
        const float ArmShorter = 0.35f, ArmRough = 0.9f;
        /// <summary>Height of the arm's start, and least height of a puff's center: a part of its width, with some for its stretch, plus a gap, m.</summary>
        const float ArmStart = 0.15f, ArmLift = 0.54f, ArmGap = 0.06f;
        /// <summary>Curl at the arm's end: its radius, m, and turn, rad; and part of the car's speed at which old puffs fall back.</summary>
        const float ArmCurl = 0.5f, ArmCurlTurn = 3.6f, ArmBack = 0.16f;
        /// <summary>Part of their width that puffs lose before the end of their life.</summary>
        const float ArmFade = 0.45f;
        /// <summary>Arms' size at SpeedLow or less, where they are in front of more of the car; full from 18 m/s.</summary>
        const float ArmSlow = 0.7f, ArmFullSpeed = 18f;
        /// <summary>From the wheel's center down to a new puff's center, and to the ground.</summary>
        const float WheelDrop = 0.2f;
        public const float WheelRadius = 0.33f;
        /// <summary>A wheel that moved farther in one frame was teleported.</summary>
        const float MaxStep = 10f;
        /// <summary>Time over which turbulence takes hold of a puff, so the smoke stays a string at the tires, s at PaceSpeed or less.</summary>
        const float RoughTime = 0.25f;
        // Surges of thicker smoke from each tire, in wind: distance from one to the next, m, at PaceSpeed or less, the smallest
        // and largest size, and the speed outward and up that the thickest gets, m/s.
        const float SurgeLength = 4.5f, SurgeLow = 0.65f, SurgeHigh = 1.25f, SurgeOut = 2.5f, SurgeUp = 2.2f;
        /// <summary>Time over which the stretch follows the motion, s; speed at which it is full, m/s; and its largest part.</summary>
        const float FlowTime = 0.12f, StretchSpeed = 7f, MaxStretch = 0.5f;
        /// <summary>Puffs shrink from CameraFar to nothing at CameraNear, m.</summary>
        public const float CameraNear = 1f;
        const float CameraFar = 4.5f;
        // Puffs nearer to the camera than the car, fully from ClearFrom + ClearOver m before its center: their largest half
        // width over distance; how far above the roof they may reach, over distance, plus a part of how far they are to its
        // side; and the least part of their size that the roof leaves them.
        const float ClearFrom = 0.2f, ClearOver = 1.6f, ClearSize = 0.12f, ClearAbove = 0f, ClearSide = 0.25f, ClearLeast = 0.35f;
        /// <summary>Most that the air turns a puff on the screen, rad, so its light stays on top.</summary>
        const float MaxTurn = 0.7f;
        // Chances of puffs with crests, in thin and the thickest smoke and in bursts; and of streamers at StreamerFull m/s or
        // more, from none at StreamerFrom, and in a full gust.
        const float CrestThin = 0.08f, CrestThick = 0.5f, CrestBurst = 0.3f, StreamerFast = 0.5f, StreamerGust = 0.6f, StreamerFrom = 18f, StreamerFull = 38f;
        /// <summary>Streamers are flat, so they are drawn larger; and their largest angle on the screen, rad.</summary>
        const float StreamerSize = 1.25f, StreamerAngle = 0.8f;
        /// <summary>How far an outline in the accent color is moved up, m, and at most, as a part of the puff's width.</summary>
        const float RimUp = 0.06f, RimPart = 0.09f;
        /// <summary>How fast the car pushes smoke out of itself, m/s; from this height above its floor, m.</summary>
        const float PushSpeed = 6f, PushFloor = 0.2f;

        struct WheelTrail
        {
            public bool Valid;
            public Vector3 Last;
            /// <summary>Distance since the last puff.</summary>
            public float Carried;
            /// <summary>Progress from one surge to the next, 0 to 1, and the size of this one, 0 to 1.</summary>
            public float Surge, Strength;
        }

        /// <summary>Oldest first.</summary>
        public readonly List<Puff> Puffs = new List<Puff>();
        readonly WheelTrail[] trails = new WheelTrail[Wheels];
        readonly Random random;
        readonly Wind wind;
        readonly List<BurstArm> arms = new List<BurstArm>();
        /// <summary>The car's direction of travel, level with it.</summary>
        Vector3 travel;

        /// <summary>Drifts so far.</summary>
        public int Drifts;
        public float Size = 1f, Density = 1f, BurstSize = 1.4f, BurstSpread = 1f;
        /// <summary>Scale on the puffs' life; less fades them sooner.</summary>
        public float LifeScale = 1f;
        public bool FrontTires = true, Stretch = true, KeepClear = true;
        public bool IsBursting => arms.Count > 0;

        public DriftSmoke(Random random, Wind wind)
        {
            this.random = random;
            this.wind = wind;
        }

        float Between(float low, float high) => low + (high - low) * (float)random.NextDouble();

        /// <summary>Random, -1 to 1.</summary>
        float Signed() => Between(-1f, 1f);

        public Puff NewPuff(Vector3 position, Vector3 velocity, float scale) => new Puff
        {
            Position = position,
            Velocity = velocity,
            Flow = velocity,
            Scale = scale * (1f + SizeVariety * Signed()),
            Angle = MaxAngle * Signed(),
            Drift = Drifts,
            Variant = random.Next(Billows),
            Mirror = random.Next(2) == 0,
        };

        /// <summary>Makes it one with crests, or a streamer along heading, by chance; else it stays a billow.</summary>
        void PickVariant(Puff p, float crest, float streamer, Vector3 heading)
        {
            float x = (float)random.NextDouble();
            if (x < streamer)
            {
                p.Variant = Billows + Crests + random.Next(Variants - Billows - Crests);
                p.Heading = heading;
                p.Scale *= StreamerSize;
            }
            else if (x < streamer + crest)
            {
                p.Variant = Billows + random.Next(Crests);
            }
        }

        /// <summary>Moves every puff with the air; car pushes them out when hasCar.</summary>
        public void Move(bool hasCar, FxCar car, float dt)
        {
            MoveArms(hasCar, car, dt);
            float follow = 1f - (float)Math.Exp(-dt / FlowTime);
            foreach (Puff p in Puffs)
            {
                p.Time += dt;
                if (p.Arm != null && p.Arm.Held)
                {
                    MoveHeld(p, car, dt);
                    continue;
                }
                Vector3 air = wind.At(p.Position, Math.Min(1f, p.Time * p.Pace / RoughTime), out Vector3 spin);
                float slow = (float)Math.Exp(-(Drag + (GustDrag - Drag) * wind.Gust) * dt);
                p.Velocity = air + (p.Velocity - air) * slow;
                p.Position += (p.Velocity + new Vector3(0f, 0f, Rise)) * dt;
                p.Turned += spin * dt;
                p.Flow += (p.Velocity - p.Flow) * follow;
                if (wind.Scale > 0f)
                {
                    if (hasCar)
                    {
                        PushOut(p, car, dt);
                    }
                    // Not into the ground: smoke that sinks slides along it.
                    float height = Vector3.Dot(p.Position - p.Ground, p.GroundUp) - 0.1f - 0.12f * p.Grown;
                    if (height < 0f)
                    {
                        p.Position -= p.GroundUp * height;
                        p.Velocity -= p.GroundUp * Math.Min(0f, Vector3.Dot(p.Velocity, p.GroundUp));
                    }
                }
            }
            Puffs.RemoveAll(p => p.Time >= p.Life);
        }

        /// <summary>Moves a puff's center out of the car's body, to the nearer side, or up from above it.</summary>
        static void PushOut(Puff p, FxCar car, float dt)
        {
            Vector3 d = p.Position - car.Position;
            float x = Vector3.Dot(d, car.Right), y = Vector3.Dot(d, car.Forward), z = Vector3.Dot(d, car.Up);
            float margin = 0.2f + 0.3f * p.Grown;
            float inside = car.Max.X + margin - Math.Abs(x), over = car.Max.Z + margin - z;
            if (inside <= 0f || over <= 0f || z < car.Min.Z + PushFloor || y > car.Max.Y || y < car.Min.Y)
            {
                return;
            }
            float step = PushSpeed * dt;
            p.Position += inside < over * 1.5f ? car.Right * (Math.Min(step, inside) * (x < 0f ? -1f : 1f)) : car.Up * Math.Min(step, over);
        }

        /// <summary>Starts a burst: an arm of smoke from each rear tire, beside the car. Does nothing while there is one.</summary>
        public void Burst(FxCar car)
        {
            if (IsBursting)
            {
                return;
            }
            SetTravel(car);
            float size = ArmSlow + (1f - ArmSlow) * Smooth((car.Speed - SpeedLow) / (ArmFullSpeed - SpeedLow));
            for (int side = -1; side <= 1; side += 2)
            {
                // Out and a little back, then forward and up, like a hook; never twice the same.
                float reach = BurstSpread * size * Between(0.85f, 1.15f), rise = size * Between(0.7f, 1.2f), lean = Between(-0.4f, 1f);
                arms.Add(new BurstArm
                {
                    Side = side,
                    Size = size * Between(0.9f, 1.1f),
                    Phase = Between(0f, 6.28f),
                    P1 = new Vector3(1.3f * reach, -0.9f, 0.1f),
                    P2 = new Vector3(3.2f * reach, -0.6f, 0.1f),
                    P3 = new Vector3(2.8f * reach, 0.7f + lean, 1.05f * rise),
                });
            }
        }

        void SetTravel(FxCar car)
        {
            if (car.Speed > 3f || travel == Vector3.Zero)
            {
                travel = car.Speed > 3f ? car.Velocity : car.Forward;
                travel -= car.GroundUp * Vector3.Dot(travel, car.GroundUp);
                travel.Normalize();
            }
        }

        /// <summary>Streams smoke into the arms, and lets go of them when there is no car to hold them.</summary>
        void MoveArms(bool hasCar, FxCar car, float dt)
        {
            if (hasCar)
            {
                SetTravel(car);
            }
            foreach (BurstArm arm in arms)
            {
                arm.Time += dt;
                arm.Held = hasCar;
                if (!hasCar || arm.Time > ArmTime)
                {
                    continue;
                }
                for (arm.Carried += dt; arm.Carried >= ArmSpacing; arm.Carried -= ArmSpacing)
                {
                    // Pulses: lumps that travel along the arm. It thins out toward the end of the stream.
                    float late = arm.Time / ArmTime, pulse = (float)Math.Sin(arm.Phase + arm.Time * ArmPulses * 2f * Math.PI);
                    Puff p = NewPuff(car.Position, car.Velocity, arm.Size * (1f + ArmPulse * pulse) * (1f - 0.35f * late * late));
                    p.Arm = arm;
                    p.Reach = (1f - ArmShorter * late) * (1f + 0.08f * pulse) * Between(0.92f, 1.08f);
                    p.Life = ArmLife * Between(0.65f, 1.2f);
                    p.GroundUp = car.GroundUp;
                    PickVariant(p, CrestBurst, 0f, Vector3.Zero);
                    p.Flow = Vector3.Zero;
                    // Move adds dt to it.
                    p.Time = arm.Carried - ArmSpacing - dt;
                    Puffs.Add(p);
                }
            }
            arms.RemoveAll(a => !a.Held || a.Time > ArmTime + ArmLife);
        }

        /// <summary>Moves a puff along its arm, which moves with the car: fast out of the tire, then slower, and around its end.</summary>
        void MoveHeld(Puff p, FxCar car, float dt)
        {
            BurstArm arm = p.Arm;
            float age = Math.Max(0f, Math.Min(1f, p.Time / p.Life));
            p.Along = 1f - (float)Math.Pow(1f - age, 2.4);
            // The arm sways, so later smoke takes another way.
            float sway = (float)Math.Sin(arm.Phase + (arm.Time - 0.6f * p.Time) * 5f);
            float t = p.Along * p.Reach, u = 1f - t;
            Vector3 p2 = arm.P2 + new Vector3(0.25f * sway, 0.5f * sway, 0f), p3 = arm.P3 + new Vector3(0f, 0.35f * sway, 0.3f * sway);
            Vector3 c = arm.P1 * (3f * u * u * t) + p2 * (3f * u * t * t) + p3 * (t * t * t);
            // Rolls over at the end: up, inward, and down again.
            float curl = ArmCurlTurn * Smooth((age - 0.3f) / 0.7f), radius = ArmCurl * arm.Size * p.Reach;
            c.X -= radius * (1f - (float)Math.Cos(curl));
            c.Z = Math.Max(0f, c.Z + radius * (float)Math.Sin(curl));

            // From where the tire meets the road, along the road, not the leaning body.
            Vector3 up = car.GroundUp, tire = car.At(arm.Side * car.Max.X * 0.85f, car.Min.Y * 0.6f, 0f);
            tire -= up * (Vector3.Dot(tire - car.Position, up) + car.Height);
            Vector3 local = Vector3.Cross(travel, up) * (arm.Side * c.X) + travel * c.Y + up * (c.Z + ArmStart);
            // Turbulence that moves with the car, and more and more of the air that passes it.
            p.Off += wind.Turbulence(local + p.Off, out Vector3 spin) * (ArmRough * Smooth(age * 2f) * dt);
            p.Off -= travel * (car.Speed * ArmBack * Smooth((age - 0.35f) / 0.65f) * dt);
            p.Turned += spin * dt;
            local += p.Off;
            // A puff is flat and faces the camera: the road would cut off what reaches below it.
            local += up * Math.Max(0f, Width(p) * ArmLift + ArmGap - Vector3.Dot(local, up));
            // Stretches along its way on the screen, where the car stands still.
            if (p.Time > dt && dt > 0f)
            {
                p.Flow += ((local - p.Local) * (1f / dt) - p.Flow) * (1f - (float)Math.Exp(-dt / FlowTime));
            }
            p.Local = local;
            p.Ground = tire;
            p.Position = tire + local;
            p.Velocity = car.Velocity;
        }

        /// <summary>Puffs along the way that each wheel moved on the ground; hubs and contact by wheel, in the order of Wheels.</summary>
        public void Emit(bool on, FxCar car, Vector3[] hubs, bool[] contact)
        {
            float life = SmokeLife;
            if (on && wind.Scale > 0f)
            {
                float radius = car.Speed / Math.Max(0.01f, Math.Abs(car.Yaw));
                life += (LongLife - SmokeLife) * Smooth((LongLifeHigh - car.Speed) / (LongLifeHigh - LongLifeLow)) * Smooth((DonutHigh - radius) / (DonutHigh - DonutLow));
            }
            life *= LifeScale;
            // Farther apart at high speed, so puffs reach the end of their life before there are MaxPuffs.
            float rearSpacing = on ? Math.Max(Spacing / Density, car.Speed * life * (RearWheels + 0.3f) / MaxPuffs) : Spacing;
            for (int i = 0; i < trails.Length; i++)
            {
                ref WheelTrail trail = ref trails[i];
                bool front = i >= RearWheels;
                int side = i % 2 == 0 ? -1 : 1;
                // The car slides over the smoke of the front wheel it moves toward, and the smoke would show through the body.
                bool covered = front && side * car.SlipAngle > 0f;
                if (!on || (front && !FrontTires) || covered || !contact[i])
                {
                    trail.Valid = false;
                    continue;
                }
                Vector3 position = hubs[i] - new Vector3(0f, 0f, WheelDrop);
                Vector3 step = position - trail.Last;
                float length = step.Length();
                if (!trail.Valid || length > MaxStep)
                {
                    trail = new WheelTrail { Valid = true, Last = position, Strength = Between(0.3f, 1f) };
                    continue;
                }
                float spacing = rearSpacing * (front ? FrontSpacing : 1f);
                float spread = Spread * (front ? FrontSpread : 1f);
                float scale = Ramp(Math.Abs(car.SlipAngle), SlipLow, SlipHigh) * Ramp(car.Speed, SpeedLow, SpeedHigh) * (front ? FrontSize : 1f);
                // In a brake gust, smoke starts faster than the car.
                Vector3 start = car.Velocity * (CarVelocity + (1f - CarVelocity) * wind.Gust);
                if (wind.Gust > 0f && car.Speed > 1f)
                {
                    start += car.Velocity * (wind.GustSpeed * wind.Gust / car.Speed);
                }
                float next = Math.Max(0f, spacing - trail.Carried);
                for (; next < length; next += spacing)
                {
                    var scatter = new Vector3(Signed() * spread, Signed() * spread, Between(0f, spread / 2f));
                    float thick = 0f, surge = 1f;
                    if (wind.Scale > 0f && !front)
                    {
                        trail.Surge += spacing / (SurgeLength * Math.Max(1f, car.Speed / PaceSpeed));
                        if (trail.Surge >= 1f)
                        {
                            trail.Surge = Between(0f, 0.3f);
                            trail.Strength = Between(0.3f, 1f);
                        }
                        // Rises quickly and fades slowly.
                        thick = trail.Strength * Smooth(trail.Surge * 4f) * Smooth((1f - trail.Surge) * 1.6f);
                        surge = SurgeLow + (SurgeHigh - SurgeLow) * thick;
                        scatter += car.Right * (side * SurgeOut * thick) + new Vector3(0f, 0f, SurgeUp * thick);
                    }
                    Puff p = NewPuff(trail.Last + step * (next / length), start + scatter, scale * surge);
                    p.Life = front ? Math.Min(SmokeLife, FrontTrail / Math.Max(1f, car.Speed)) : life;
                    p.Pace = Math.Max(1f, car.Speed / PaceSpeed);
                    p.Ground = hubs[i] - car.Up * WheelRadius;
                    p.GroundUp = car.Up;
                    if (!front && wind.Scale > 0f)
                    {
                        float streamer = Math.Max(StreamerFast * Smooth((car.Speed - StreamerFrom) / (StreamerFull - StreamerFrom)), StreamerGust * wind.Gust);
                        PickVariant(p, CrestThin + (CrestThick - CrestThin) * thick, streamer, car.Velocity * (1f / Math.Max(1f, car.Speed)));
                    }
                    Puffs.Add(p);
                }
                trail.Carried = length - (next - spacing);
                trail.Last = position;
            }
            if (Puffs.Count > MaxPuffs)
            {
                Puffs.RemoveRange(0, Puffs.Count - MaxPuffs);
            }
        }

        /// <summary>The puff's width, meters.</summary>
        public float Width(Puff p)
        {
            if (p.Arm != null)
            {
                // Thins out before it is gone.
                float gone = Smooth((p.Time / p.Life - 0.45f) / 0.55f);
                return (ArmThin + (ArmThick - ArmThin) * Smooth(p.Along * 1.5f)) * (1f - ArmFade * gone) * p.Scale * BurstSize * Size;
            }
            float width = SizeNew + (SizeOld - SizeNew) * (1f - (float)Math.Pow(1f - p.Grown, Growth));
            return width * p.Scale * Size;
        }

        /// <summary>Half the puff's width as drawn, m: less near the camera, and where it would hide the car and the road ahead.</summary>
        public float HalfWidth(Puff p, ref FxView view)
        {
            Vector3 d = p.Position - view.Camera;
            float distance = d.Length(), half = Width(p) / 2f;
            if (KeepClear && view.CarDistance > 0f)
            {
                float between = Smooth((view.CarDistance - ClearFrom - distance) / ClearOver);
                if (between > 0f)
                {
                    float depth = Math.Max(0.1f, Vector3.Dot(d, view.Forward));
                    float top = view.RoofUp + ClearAbove + ClearSide * Math.Abs(Vector3.Dot(d, view.Right) / depth - view.RoofRight);
                    float most = Math.Max(half * ClearLeast, top * depth - Vector3.Dot(d, view.Up));
                    half += (Math.Min(half, Math.Min(most, ClearSize * distance)) - half) * between;
                }
            }
            return half * Math.Max(0f, Math.Min(1f, (distance - CameraNear) / (CameraFar - CameraNear)));
        }

        /// <summary>How far up the puff's outline is drawn in the accent color, m, so it shows along the upper edges; half as from HalfWidth.</summary>
        public static float RimShift(float half) => Math.Min(RimUp, RimPart * 2f * half);

        public static int Frame(Puff p) => Math.Min(Frames - 1, (int)(p.Time / p.Life * Frames));

        /// <summary>
        /// The two edges of the puff's square as seen in view, from its center to the right and up, for a half width
        /// of 1: turned by the air, and stretched along its motion on the screen.
        /// </summary>
        public void Axes(Puff p, ref FxView view, out Vector3 x, out Vector3 y)
        {
            Vector3 right = view.Right, up = view.Up;
            double angle = p.Angle * Math.PI / 180.0 - MaxTurn * Math.Tanh(Vector3.Dot(p.Turned, view.Forward) / MaxTurn);
            if (p.Heading != Vector3.Zero)
            {
                // A streamer's front is at its right; mirrored when it goes left, so its light stays on top.
                float ahead = Vector3.Dot(p.Heading, right), upward = Vector3.Dot(p.Heading, up);
                if (Math.Abs(ahead) > 0.15f)
                {
                    p.Mirror = ahead < 0f;
                    double slope = Math.Atan(upward / ahead);
                    angle = Math.Max(-StreamerAngle, Math.Min(StreamerAngle, slope)) + angle * 0.25;
                }
            }
            float sin = (float)Math.Sin(angle), cos = (float)Math.Cos(angle);
            float xr = cos, xu = sin, yr = -sin, yu = cos;
            float flowRight = Vector3.Dot(p.Flow, right), flowUp = Vector3.Dot(p.Flow, up);
            float speed = (float)Math.Sqrt(flowRight * flowRight + flowUp * flowUp);
            if (Stretch && wind.Scale > 0f && speed > 0.01f)
            {
                float longer = 1f + MaxStretch * Math.Min(1f, speed / StretchSpeed) * Smooth(p.Grown * 4f);
                float thinner = 1f / (float)Math.Sqrt(longer);
                flowRight /= speed;
                flowUp /= speed;
                Pull(ref xr, ref xu);
                Pull(ref yr, ref yu);

                void Pull(ref float r, ref float u)
                {
                    float along = r * flowRight + u * flowUp;
                    r = r * thinner + flowRight * along * (longer - thinner);
                    u = u * thinner + flowUp * along * (longer - thinner);
                }
            }
            x = right * xr + up * xu;
            y = right * yr + up * yu;
        }

        static float Ramp(float x, float low, float high) => SizeLow + (SizeHigh - SizeLow) * Math.Max(0f, Math.Min(1f, (x - low) / (high - low)));

        public static float Smooth(float x)
        {
            x = Math.Max(0f, Math.Min(1f, x));
            return x * x * (3f - 2f * x);
        }
    }
}
