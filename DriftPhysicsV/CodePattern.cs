using System.Globalization;
using System.Linq;

namespace DriftPhysics
{
    /// <summary>Byte patterns of game code; -1 is any byte.</summary>
    static class CodePattern
    {
        /// <summary>Hex bytes separated by spaces; ?? is any byte.</summary>
        public static short[] Parse(string pattern)
        {
            return pattern.Split(' ').Select(b => b == "??" ? (short)-1 : short.Parse(b, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
        }

        /// <summary>The whole pattern is in code at at.</summary>
        public static bool IsAt(byte[] code, int at, short[] pattern)
        {
            if (at + pattern.Length > code.Length)
            {
                return false;
            }
            for (int k = 0; k < pattern.Length; k++)
            {
                if (pattern[k] >= 0 && pattern[k] != code[at + k])
                {
                    return false;
                }
            }
            return true;
        }
    }
}
