using System;
using System.Globalization;

namespace DriftPhysics
{
    /// <summary>Where recording with replay cars starts.</summary>
    enum ReplayStart { Behind, Here, Mark }

    /// <summary>
    /// A marked place for the car: position, m, and heading, deg; written in the INI as "x, y, z, heading". No game calls.
    /// </summary>
    readonly struct ReplayMark
    {
        public readonly float X, Y, Z, Heading;

        public ReplayMark(float x, float y, float z, float heading)
        {
            X = x;
            Y = y;
            Z = z;
            Heading = heading;
        }

        public string Format() => string.Format(CultureInfo.InvariantCulture, "{0:0.00}, {1:0.00}, {2:0.00}, {3:0.0}", X, Y, Z, Heading);

        /// <summary>False for empty text, or anything other than four finite numbers.</summary>
        public static bool TryParse(string text, out ReplayMark mark)
        {
            mark = default;
            string[] parts = (text ?? "").Split(',');
            if (parts.Length != 4)
            {
                return false;
            }
            var v = new float[4];
            for (int i = 0; i < 4; i++)
            {
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])
                    || float.IsNaN(v[i]) || float.IsInfinity(v[i]))
                {
                    return false;
                }
            }
            mark = new ReplayMark(v[0], v[1], v[2], v[3]);
            return true;
        }
    }
}
