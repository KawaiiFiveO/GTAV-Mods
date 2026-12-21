using System;
using System.Globalization;
using System.Linq;

namespace DriftPhysics
{
    /// <summary>
    /// Finds the game's gearbox in a car's memory, with no game calls: the next gear as a 16-bit number, the top gear's
    /// byte at TopGearAt, each gear's ratio from RatiosAt, reverse first, the speed at full revs in a gear of ratio 1 at
    /// DriveSpeedAt, and the clutch at ClutchAt. The same in Legacy 3725 and Enhanced 1.0.1158.13.
    /// </summary>
    static class GearboxLayout
    {
        public const int TopGearAt = 6, RatiosAt = 0xC, DriveSpeedAt = 0x40, ClutchAt = 0x54;
        /// <summary>Bytes of the gearbox read for its ratios and speeds.</summary>
        public const int Length = DriveSpeedAt + 4;
        /// <summary>Bytes of a car's memory searched, from its start.</summary>
        public const int SearchLength = 0x2000;
        const float MaxRatio = 20f;

        /// <summary>
        /// The gearbox's offset in car, a copy of the car's first bytes, from the script hook's next gear, top gear, and
        /// clutch, read in the same frame; -1 for no match, or more than one.
        /// </summary>
        public static int Find(byte[] car, int nextGear, int topGear, float clutch)
        {
            if (topGear < 2)
            {
                return -1;
            }
            int found = -1;
            for (int at = 0; at + Length <= car.Length && at + ClutchAt + 4 <= car.Length; at += 2)
            {
                if (Problem(car, at, nextGear, topGear, clutch) != null)
                {
                    continue;
                }
                if (found >= 0)
                {
                    return -1;
                }
                found = at;
            }
            return found;
        }

        /// <summary>
        /// What doesn't match the script hook's values in a gearbox at at in car, read in the same frame; null when it all
        /// does.
        /// </summary>
        public static string Problem(byte[] car, int at, int nextGear, int topGear, float clutch)
        {
            if (topGear < 2 || at < 0 || at + Math.Max(Length, ClutchAt + 4) > car.Length)
            {
                return "too few gears, or out of range";
            }
            if (BitConverter.ToInt16(car, at) != nextGear)
            {
                return $"next gear {BitConverter.ToInt16(car, at)}, not {nextGear}";
            }
            if (car[at + TopGearAt] != topGear)
            {
                return $"top gear {car[at + TopGearAt]}, not {topGear}";
            }
            float atClutch = BitConverter.ToSingle(car, at + ClutchAt);
            if (atClutch != clutch)
            {
                return $"clutch {atClutch.ToString("G4", CultureInfo.InvariantCulture)}, not {clutch.ToString("G4", CultureInfo.InvariantCulture)}";
            }
            return RatiosFall(car, at, topGear) ? null : "ratios " + string.Join(" ",
                Enumerable.Range(1, topGear).Select(g => BitConverter.ToSingle(car, at + RatiosAt + 4 * g).ToString("G3", CultureInfo.InvariantCulture)));
        }

        /// <summary>Gear's ratio in a copy of the gearbox from its start.</summary>
        public static float Ratio(byte[] gearbox, int gear) => BitConverter.ToSingle(gearbox, RatiosAt + 4 * gear);

        /// <summary>Gear's speed at full revs, m/s, as the game's gearbox works out revs; 0 for reverse or no ratio.</summary>
        public static float TopSpeed(byte[] gearbox, int gear)
        {
            float ratio = gear >= 1 ? Ratio(gearbox, gear) : 0f;
            return ratio > 0f ? BitConverter.ToSingle(gearbox, DriveSpeedAt) / ratio : 0f;
        }

        /// <summary>Forward gears' ratios are each lower than the one before, from 1st, which is at most MaxRatio.</summary>
        static bool RatiosFall(byte[] car, int at, int topGear)
        {
            float last = MaxRatio;
            for (int gear = 1; gear <= topGear; gear++)
            {
                float ratio = BitConverter.ToSingle(car, at + RatiosAt + 4 * gear);
                if (!(ratio > 0f && ratio < last))
                {
                    return false;
                }
                last = ratio;
            }
            return true;
        }
    }
}
