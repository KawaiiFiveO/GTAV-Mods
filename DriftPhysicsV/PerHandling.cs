using System;
using System.Collections.Generic;
using GTA;

namespace DriftPhysics
{
    /// <summary>
    /// A module's settings: the global [Section], with per-car overrides as Section.Key in [Handling.NAME].
    /// </summary>
    sealed class PerHandling<T> where T : class
    {
        /// <summary>Reads settings from section, keys with prefix, over fallback; fallback null means built-in defaults.</summary>
        public delegate T Reader(ScriptSettings ini, string section, string prefix, T fallback);

        readonly string section;
        readonly Reader read;
        readonly Dictionary<string, T> cache = new Dictionary<string, T>();
        ScriptSettings ini;
        T global;

        public PerHandling(string section, Reader read)
        {
            this.section = section;
            this.read = read;
        }

        public void Load(ScriptSettings ini)
        {
            this.ini = ini;
            global = read(ini, section, "", null);
            cache.Clear();
        }

        public T For(string handlingName)
        {
            if (!cache.TryGetValue(handlingName, out T s))
            {
                s = read(ini, "Handling." + handlingName, section + ".", global);
                cache[handlingName] = s;
            }
            return s;
        }
    }

    static class MathUtil
    {
        public static float Map(float x, float inMin, float inMax, float outMin, float outMax)
        {
            return inMax == inMin ? outMax : (x - inMin) * (outMax - outMin) / (inMax - inMin) + outMin;
        }

        public static float Clamp(float x, float min, float max) => x < min ? min : x > max ? max : x;

        /// <summary>Linear from outMin at inMin to outMax at inMax, held outside that range.</summary>
        public static float Ramp(float x, float inMin, float inMax, float outMin, float outMax)
        {
            return Clamp(Map(x, inMin, inMax, outMin, outMax), Math.Min(outMin, outMax), Math.Max(outMin, outMax));
        }

        public const float Rad = (float)(Math.PI / 180.0);
    }
}
