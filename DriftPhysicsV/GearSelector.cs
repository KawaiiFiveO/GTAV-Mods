using System;

namespace DriftPhysics
{
    /// <summary>How a manual car goes into reverse.</summary>
    enum ReverseMode
    {
        /// <summary>The game's: holding brake when stopped in 1st, and throttle to go back to 1st.</summary>
        Brake,
        /// <summary>Shifting down from 1st when stopped; in reverse, brake backs the car up and throttle holds it.</summary>
        Shift,
    }

    /// <summary>Pedal taken from the game to hold a nearly stopped car still, against the gear's direction.</summary>
    enum StillPedal
    {
        None,
        Brake,
        Throttle,
    }

    /// <summary>Manual gear, from shifts and the game's gear, with no game calls. 0 is reverse; there's no neutral.</summary>
    sealed class GearSelector
    {
        /// <summary>Most forward speed for reverse, m/s: for shifting into it, for following the game's, and at the start.</summary>
        public const float ReverseSpeed = 1.5f;
        const float PedalHeld = 0.05f;

        public ReverseMode Reverse = ReverseMode.Brake;

        /// <summary>Gear held; -1 until the first update.</summary>
        public int Gear { get; private set; } = -1;
        /// <summary>The last update shifted.</summary>
        public bool Shifted { get; private set; }

        /// <summary>Starts over from the game's gear, as for another car.</summary>
        public void Reset()
        {
            Gear = -1;
            Shifted = false;
        }

        /// <summary>
        /// Takes a frame's shift, 1 up, -1 down, or 0; gameGear is the gear the game's gearbox shifts to, its next gear,
        /// since the last update. Returns the gear to hold.
        /// </summary>
        public int Update(int gameGear, int topGear, float forwardSpeed, int shift)
        {
            topGear = Math.Max(1, topGear);
            Shifted = false;
            if (Gear < 0)
            {
                // A car the game has just placed can show reverse while still or going forward.
                Gear = gameGear >= 1 ? Math.Min(gameGear, topGear) : forwardSpeed < -ReverseSpeed ? 0 : 1;
            }
            else if (Reverse == ReverseMode.Brake && ((Gear == 1 && gameGear == 0 && forwardSpeed < ReverseSpeed) || (Gear == 0 && gameGear == 1)))
            {
                // The game's switch between 1st and reverse.
                Gear = gameGear;
            }
            int next = Gear;
            if (shift > 0)
            {
                next = Math.Min(Gear + 1, topGear);
            }
            else if (shift < 0 && Gear > 1)
            {
                next = Gear - 1;
            }
            else if (shift < 0 && Gear == 1 && Reverse == ReverseMode.Shift && forwardSpeed < ReverseSpeed)
            {
                next = 0;
            }
            Shifted = next != Gear;
            Gear = Math.Min(next, topGear);
            return Gear;
        }

        /// <summary>
        /// The pedal that would move a nearly stopped car against its gear: brake in a gear with no reverse from it, every
        /// forward gear with Shift and above 1st with Brake, which the game turns into reverse throttle; and throttle in
        /// reverse with Shift, which the game turns into forward throttle.
        /// </summary>
        public StillPedal HoldsStill(float forwardSpeed, float throttleInput, float brakeInput)
        {
            if (Gear >= (Reverse == ReverseMode.Brake ? 2 : 1) && brakeInput > PedalHeld && forwardSpeed < ReverseSpeed)
            {
                return StillPedal.Brake;
            }
            bool reverse = Gear == 0 && Reverse == ReverseMode.Shift;
            return reverse && throttleInput > PedalHeld && forwardSpeed > -ReverseSpeed ? StillPedal.Throttle : StillPedal.None;
        }

        /// <summary>Holds gear, as recorded in a replay.</summary>
        public void Follow(int gear)
        {
            Shifted = gear != Gear && Gear >= 0;
            Gear = gear;
        }
    }
}
