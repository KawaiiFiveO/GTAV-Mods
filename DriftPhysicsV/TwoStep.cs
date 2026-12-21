using System;

namespace DriftPhysics
{
    /// <summary>
    /// 2-step launch control, with no game calls: with brake and throttle held at a standstill, the car is held still and its
    /// revs bounce around the launch revs, until either pedal is released.
    /// </summary>
    sealed class TwoStep
    {
        /// <summary>Fastest the car can roll when it starts, and before it lets go, as when pushed, m/s.</summary>
        public const float StartSpeed = 0.83f, StopSpeed = 3f;
        /// <summary>Each pedal to start, and to go on.</summary>
        public const float StartPedal = 0.5f, KeepPedal = 0.3f;
        /// <summary>Middle of the revs, how far they bounce either way, and how often, Hz.</summary>
        public const float LaunchRpm = 0.7f, Bounce = 0.05f, BounceRate = 6.75f;

        /// <summary>[Backfire] TwoStep.</summary>
        public bool On;
        float time;

        public bool Holding { get; private set; }

        /// <summary>Revs for this frame while holding.</summary>
        public float Rpm => LaunchRpm + Bounce * (4f * Math.Abs(time * BounceRate % 1f - 0.5f) - 1f);

        /// <summary>Each frame; can is false for a car that can't launch, such as one in reverse or in the air.</summary>
        public bool Update(bool can, float speed, float throttle, float brake, float dt)
        {
            float pedal = Math.Min(throttle, brake);
            bool hold = On && can && pedal >= (Holding ? KeepPedal : StartPedal) && Math.Abs(speed) <= (Holding ? StopSpeed : StartSpeed);
            time = hold && Holding ? time + dt : 0f;
            Holding = hold;
            return hold;
        }
    }
}
