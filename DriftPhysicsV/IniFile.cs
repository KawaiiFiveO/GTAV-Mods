using System.Globalization;
using GTA;

namespace DriftPhysics
{
    /// <summary>
    /// The INI, read through ScriptSettings, with decimals parsed in the invariant culture. ScriptSettings parses them in
    /// Windows' regional format, where "1.0" can read as 10.
    /// </summary>
    sealed class IniFile
    {
        readonly ScriptSettings settings;

        IniFile(ScriptSettings settings)
        {
            this.settings = settings;
        }

        public static IniFile Load(string path) => new IniFile(ScriptSettings.Load(path));

        /// <summary>The value of name in section; fallback when it's missing, can't be read, or isn't finite.</summary>
        public T GetValue<T>(string section, string name, T fallback)
        {
            if (typeof(T) == typeof(float))
            {
                return float.TryParse(Text(section, name), NumberStyles.Float, CultureInfo.InvariantCulture, out float f)
                    && !float.IsNaN(f) && !float.IsInfinity(f) ? (T)(object)f : fallback;
            }
            if (typeof(T) == typeof(double))
            {
                return double.TryParse(Text(section, name), NumberStyles.Float, CultureInfo.InvariantCulture, out double d)
                    && !double.IsNaN(d) && !double.IsInfinity(d) ? (T)(object)d : fallback;
            }
            return settings.GetValue(section, name, fallback);
        }

        string Text(string section, string name) => settings.GetValue(section, name, "").Trim();
    }
}
