// When the exhaust backfires. Plan: references/car-aura-plan.md, milestone 4.

using System;
using System.Collections.Generic;

namespace DriftPhysics
{
    enum BackfireMode { Off, Normal, Antilag }

    enum BackfireKind { Pop, Burst, Step }

    /// <summary>Recordings of bursts and 2-step shots: Soft has less treble.</summary>
    enum BackfireTone { Soft, Bright }

    /// <summary>One sound with its flames.</summary>
    struct BackfireShot
    {
        /// <summary>Recordings of pops and 2-step shots, and speeds of each burst, as build_backfire_sounds.py writes them.</summary>
        public const int Pops = 6, Steps = 6, Bursts = 3, BurstSpeeds = 2;

        /// <summary>Times of a burst's bangs, s, by its number of bangs, less 1, and its speed; as the sound script prints them.</summary>
        static readonly float[][][] BurstHits =
        {
            new[] { new[] { 0f }, new[] { 0f } },
            new[] { new[] { 0f, 0.132f }, new[] { 0f, 0.120f } },
            new[] { new[] { 0f, 0.136f, 0.355f }, new[] { 0f, 0.125f, 0.323f } },
        };
        static readonly float[] OneHit = { 0f };

        public BackfireKind Kind;
        /// <summary>Recording, from 1; for a burst, its number of bangs.</summary>
        public int Number;
        /// <summary>A burst's speed, from 0.</summary>
        public int Speed;
        /// <summary>0 to 1, on the volume and the flames' size.</summary>
        public float Level;

        /// <summary>Times of its bangs after its start, s.</summary>
        public float[] Hits => Kind == BackfireKind.Burst ? BurstHits[Number - 1][Speed] : OneHit;

        /// <summary>Its file's name without .wav; pops have one tone.</summary>
        public string SoundName(BackfireTone tone)
        {
            string name = tone == BackfireTone.Bright ? "bright" : "soft";
            return Kind == BackfireKind.Pop ? "backfire_pop_" + Number
                : Kind == BackfireKind.Step ? "backfire_step_" + name + "_" + Number
                : "backfire_burst_" + name + "_" + Number + (char)('a' + Speed);
        }

        /// <summary>Every sound's name.</summary>
        public static IEnumerable<string> SoundNames()
        {
            for (int i = 1; i <= Pops; i++)
            {
                yield return new BackfireShot { Kind = BackfireKind.Pop, Number = i }.SoundName(BackfireTone.Soft);
            }
            foreach (BackfireTone tone in new[] { BackfireTone.Soft, BackfireTone.Bright })
            {
                for (int i = 1; i <= Steps; i++)
                {
                    yield return new BackfireShot { Kind = BackfireKind.Step, Number = i }.SoundName(tone);
                }
                for (int i = 0; i < Bursts * BurstSpeeds; i++)
                {
                    yield return new BackfireShot { Kind = BackfireKind.Burst, Number = i / BurstSpeeds + 1, Speed = i % BurstSpeeds }.SoundName(tone);
                }
            }
        }
    }

    /// <summary>A car's engine and pedals in a frame.</summary>
    struct BackfireInput
    {
        /// <summary>Revs, throttle, and brake, 0 to 1.</summary>
        public float Rpm, Throttle, Brake;
        /// <summary>0 for reverse, -1 for unknown.</summary>
        public int Gear;
        /// <summary>m/s</summary>
        public float Speed;
        /// <summary>The rev limiter cuts the throttle.</summary>
        public bool Cutting;
        /// <summary>2-step holds the car.</summary>
        public bool Held;
    }

    /// <summary>
    /// Backfire's shots, by mode. Normal: pops on lifting off the throttle at high revs, on shifts, and at the rev limiter.
    /// Antilag: bursts of bangs off the throttle or on both pedals while moving, with Normal's pops on shifts and at the
    /// limiter. 2-step: rapid shots while it holds the car, in any mode. Uses no game calls.
    /// </summary>
    sealed class BackfireTrigger
    {
        /// <summary>Throttle that counts as on, and as off; and each pedal that counts with both down.</summary>
        public const float ThrottleOn = 0.6f, ThrottleOff = 0.1f, BothPedals = 0.3f;
        /// <summary>Lift-off: least revs, the longest the throttle takes to close, s, and the time from one to the next, s.</summary>
        public const float LiftRpm = 0.75f, LiftTime = 0.25f, LiftRest = 0.8f;
        /// <summary>Shifts: least revs just before an upshift and a downshift, and the time from one to the next, s.</summary>
        public const float UpshiftRpm = 0.7f, DownshiftRpm = 0.5f, ShiftRest = 0.25f;
        /// <summary>How fast the revs just before a shift are forgotten, 1/s; the game drops them before the gear changes.</summary>
        const float RpmMemory = 1f;
        /// <summary>Least time between pops at the limiter, s.</summary>
        public const float LimiterRest = 0.115f;
        /// <summary>Antilag: least revs to start and to go on, least speed, m/s, and the longest off the throttle, s.</summary>
        public const float AntilagRpm = 0.5f, AntilagLowRpm = 0.35f, AntilagSpeed = 5f, AntilagTime = 3f;
        /// <summary>Time from a burst's last bang to the next burst, least and most, s.</summary>
        public const float BurstGapMin = 0.07f, BurstGapMax = 0.13f;
        /// <summary>Time between 2-step's shots, s, and its unevenness, either way.</summary>
        public const float StepGap = 1f / 13.5f, StepUneven = 0.004f;

        public BackfireMode Mode = BackfireMode.Off;
        public bool LiftOff = true, Shifts = true, Limiter = true;

        struct Later
        {
            public float In, Level;
        }

        readonly Random random;
        readonly List<BackfireShot> shots = new List<BackfireShot>();
        readonly List<Later> later = new List<Later>();
        int lastPop, lastStep, lastBurst, gear = -1;
        /// <summary>Time since the throttle was on, s, and the revs then.</summary>
        float sinceOn = float.MaxValue, onRpm;
        float recentRpm, liftRest, shiftRest, limiterRest, stepIn, burstIn, offTime;
        bool wasCutting, armed;

        public BackfireTrigger(Random random)
        {
            this.random = random;
        }

        /// <summary>Antilag is banging.</summary>
        public bool Banging { get; private set; }

        public void Load(IniFile ini)
        {
            Mode = Enum.TryParse(ini.GetValue("Backfire", "Mode", "Off").Trim(), true, out BackfireMode mode) && Enum.IsDefined(typeof(BackfireMode), mode) ? mode : BackfireMode.Off;
            LiftOff = ini.GetValue("Backfire", "LiftOff", true);
            Shifts = ini.GetValue("Backfire", "Shifts", true);
            Limiter = ini.GetValue("Backfire", "Limiter", true);
        }

        /// <summary>A replay car's: the player's choices, and its own mode, or null for the player's.</summary>
        public void Follow(BackfireTrigger player, BackfireMode? own)
        {
            Mode = own ?? player.Mode;
            LiftOff = player.LiftOff;
            Shifts = player.Shifts;
            Limiter = player.Limiter;
        }

        /// <summary>Forgets the car, as when it changes; its next frame starts over.</summary>
        public void Reset()
        {
            shots.Clear();
            later.Clear();
            gear = -1;
            sinceOn = float.MaxValue;
            recentRpm = stepIn = burstIn = offTime = 0f;
            wasCutting = armed = Banging = false;
        }

        /// <summary>Shots that start this frame; the list is reused.</summary>
        public List<BackfireShot> Update(float dt, BackfireInput car)
        {
            shots.Clear();
            liftRest -= dt;
            shiftRest -= dt;
            limiterRest -= dt;
            recentRpm = Math.Max(car.Rpm, recentRpm - RpmMemory * dt);
            if (car.Held)
            {
                later.Clear();
                Banging = false;
                Step(dt);
            }
            else
            {
                stepIn = 0f;
                if (Mode == BackfireMode.Off)
                {
                    later.Clear();
                    Banging = false;
                }
                else
                {
                    Lift(dt, car);
                    Shift(car);
                    Limit(car);
                    Antilag(dt, car);
                }
            }
            if (car.Throttle >= ThrottleOn)
            {
                sinceOn = 0f;
                onRpm = car.Rpm;
                offTime = 0f;
                armed = true;
            }
            else if (sinceOn < float.MaxValue)
            {
                sinceOn += dt;
            }
            gear = car.Gear;
            wasCutting = car.Cutting;
            return shots;
        }

        void Step(float dt)
        {
            stepIn -= dt;
            if (stepIn > 0f)
            {
                return;
            }
            shots.Add(new BackfireShot { Kind = BackfireKind.Step, Number = Next(ref lastStep, BackfireShot.Steps), Level = Between(0.6f, 0.8f) });
            // From when it was due, so the pace doesn't follow the frame rate.
            stepIn = Math.Max(0f, stepIn + StepGap + Between(-StepUneven, StepUneven));
        }

        void Lift(float dt, BackfireInput car)
        {
            if (car.Throttle >= BothPedals)
            {
                later.Clear();
            }
            for (int i = later.Count - 1; i >= 0; i--)
            {
                Later l = later[i];
                l.In -= dt;
                later[i] = l;
                if (l.In <= 0f)
                {
                    later.RemoveAt(i);
                    Pop(l.Level);
                }
            }
            if (Mode != BackfireMode.Normal || !LiftOff || car.Throttle > ThrottleOff || sinceOn > LiftTime || onRpm < LiftRpm || car.Gear == 0 || liftRest > 0f)
            {
                return;
            }
            liftRest = LiftRest;
            sinceOn = float.MaxValue;
            Pop(0.9f);
            int more = random.Next(2, 5);
            float at = 0f;
            for (int i = 0; i < more; i++)
            {
                at += Between(0.16f, 0.34f);
                later.Add(new Later { In = at, Level = Between(0.35f, 0.55f) });
            }
        }

        void Shift(BackfireInput car)
        {
            if (!Shifts || gear < 1 || car.Gear < 1 || car.Gear == gear || shiftRest > 0f)
            {
                return;
            }
            if (car.Gear > gear)
            {
                if (recentRpm >= UpshiftRpm && car.Throttle >= BothPedals)
                {
                    shiftRest = ShiftRest;
                    Pop(0.7f);
                }
            }
            else if (recentRpm >= DownshiftRpm)
            {
                shiftRest = ShiftRest;
                Pop(0.45f);
                if (random.Next(2) == 0)
                {
                    later.Add(new Later { In = Between(0.12f, 0.2f), Level = 0.35f });
                }
            }
        }

        void Limit(BackfireInput car)
        {
            if (Limiter && car.Cutting && !wasCutting && limiterRest <= 0f)
            {
                limiterRest = LimiterRest;
                Pop(Between(0.5f, 0.65f));
            }
        }

        void Antilag(float dt, BackfireInput car)
        {
            bool off = armed && car.Throttle <= ThrottleOff;
            if (off)
            {
                offTime += dt;
                if (offTime > AntilagTime || car.Rpm < AntilagLowRpm)
                {
                    // Until the throttle is on again.
                    armed = off = false;
                }
            }
            bool both = car.Throttle >= BothPedals && car.Brake >= BothPedals;
            bool bang = Mode == BackfireMode.Antilag && (off || both) && car.Gear != 0 && car.Speed >= AntilagSpeed
                && car.Rpm >= (Banging ? AntilagLowRpm : AntilagRpm);
            if (bang && !Banging)
            {
                burstIn = 0f;
            }
            Banging = bang;
            if (!bang)
            {
                return;
            }
            burstIn -= dt;
            if (burstIn > 0f)
            {
                return;
            }
            var shot = new BackfireShot
            {
                Kind = BackfireKind.Burst,
                Number = Next(ref lastBurst, BackfireShot.Bursts),
                Speed = random.Next(BackfireShot.BurstSpeeds),
                Level = Between(0.7f, 0.9f),
            };
            shots.Add(shot);
            burstIn = shot.Hits[shot.Hits.Length - 1] + Between(BurstGapMin, BurstGapMax);
        }

        void Pop(float level) => shots.Add(new BackfireShot { Kind = BackfireKind.Pop, Number = Next(ref lastPop, BackfireShot.Pops), Level = level });

        /// <summary>A number from 1 to count other than last, which becomes it.</summary>
        int Next(ref int last, int count)
        {
            int next = last == 0 ? random.Next(1, count + 1) : random.Next(1, count);
            last = last != 0 && next >= last ? next + 1 : next;
            return last;
        }

        float Between(float low, float high) => low + (high - low) * (float)random.NextDouble();
    }
}
