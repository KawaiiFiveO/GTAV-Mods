using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;

namespace DriftPhysics.Tests
{
    /// <summary>The fallbacks in code, for keys an installed INI lacks, against the shipped INI's values.</summary>
    public class DefaultsTests
    {
        static readonly string Shipped = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DriftPhysicsV.ini");

        /// <summary>Settings as read from an INI, by the name shown for a difference.</summary>
        static readonly Dictionary<string, Func<Config, object>> Readers = new Dictionary<string, Func<Config, object>>
        {
            ["Config"] = c => c,
            ["HandlingLayer"] = c => Loaded(new HandlingLayer(Array.Empty<IntPtr>()), m => m.Apply(c)),
            ["Rules"] = c => RuleSettings.Read(c.Ini),
            ["AdaptiveMode"] = c => Loaded(new AdaptiveMode(), m => m.Load(c.Ini)),
            ["AirControl"] = c => Loaded(new AirControl(), m => m.Load(c.Ini)),
            ["AirDetector"] = c => Loaded(new AirDetector(), m => m.Load(c.Ini)),
            ["Aura"] = c => Loaded(new AuraFx(), m => m.Load(c.Ini)),
            ["AuraTrigger"] = c => Loaded(new AuraTrigger(new Random(1)), m => m.Load(c.Ini)),
            ["Backfire"] = c => Loaded(new BackfireFx(new ScriptAudio("")), m => m.Load(c.Ini)),
            ["BackfireTrigger"] = c => Loaded(new BackfireTrigger(new Random(1)), m => m.Load(c.Ini)),
            ["CarCamera"] = c => Loaded(new CarCamera(), m => m.Load(c.Ini)),
            ["DriftAssist"] = c => Loaded(new DriftAssist(), m => m.Load(c.Ini, true)),
            ["DriftBoost"] = c => Loaded(new DriftBoost(), m => m.Load(c.Ini)),
            ["DriftDetector"] = c => Loaded(new DriftDetector(), m => m.Load(c.Ini)),
            ["DriftFx"] = c => Loaded(new DriftFx(), m => m.Load(c.Ini)),
            ["DriftLamp"] = c => Loaded(new DriftLamp(), m => m.Load(c.Ini)),
            ["DriftSet"] = c => Loaded(new DriftSet(), m => m.Load(c.Ini)),
            ["Headlights"] = c => Loaded(new Headlights(), m => m.Load(c.Ini)),
            ["ManualTransmission"] = c => Loaded(new ManualTransmission(), m => m.Load(c.Ini)),
            ["NearMissDetector"] = c => Loaded(new NearMissDetector(), m => m.Load(c.Ini)),
            ["NightLook"] = c => Loaded(new NightLookFx(), m => m.Load(c.Ini)),
            ["Nitro"] = c => Loaded(new Nitro(), m => m.Load(c.Ini)),
            ["NitroFx"] = c => Loaded(new NitroFx(new ScriptAudio("")), m => m.Load(c.Ini)),
            ["NpcTrails"] = c => Loaded(new NpcTrails(), m => m.Load(c.Ini)),
            ["PoliceBumpFix"] = c => Loaded(new PoliceBumpFix(), m => m.Load(c.Ini)),
            ["RealisticPower"] = c => Loaded(new RealisticPower(), m => m.Load(c.Ini)),
            ["RenderTest"] = c => Loaded(new RenderTest(), m => m.Load(c.Ini)),
            ["Replay"] = c => Loaded(new Replay(), m => m.Load(c.Ini)),
            ["ShaderBridge"] = c => Loaded(new ShaderBridge(), m => m.Load(c.Ini)),
            ["SlidePower"] = c => Loaded(new SlidePower(), m => m.Load(c.Ini)),
            ["StabilityAssist"] = c => Loaded(new StabilityAssist(), m => m.Load(c.Ini)),
            ["Stamp"] = c => Loaded(new StampFx(""), m => m.Load(c.Ini)),
            ["SteeringAssist"] = c => Loaded(new SteeringAssist(), m => m.Load(c.Ini)),
            ["Weight"] = c => Loaded(new Weight(), m => m.Load(c.Ini)),
            ["YawAssist"] = c => Loaded(new YawAssist(), m => m.Load(c.Ini)),
        };

        public static IEnumerable<object[]> Names => Readers.Keys.Select(k => new object[] { k });

        [Theory]
        [MemberData(nameof(Names))]
        public void FallbacksMatchTheShippedIni(string name)
        {
            using (var dir = new TempDir())
            {
                string empty = dir.File("DriftPhysicsV.ini");
                File.WriteAllText(empty, "");
                Dictionary<string, string> differences = Compare(name, Read(name, empty), Read(name, Shipped));
                // Without ColorMiddle, the Custom palette has two smoke colors.
                differences.Remove("DriftFx.palettes[].smoke");
                Assert.True(differences.Count == 0, "In code, then in the INI:\n" + string.Join("\n", differences.Select(d => d.Key + ": " + d.Value)));
            }
        }

        static object Read(string name, string ini)
        {
            Config config = Config.Load(ini);
            // The shipped INI's example cars.
            config.HandlingSections.Clear();
            return Readers[name](config);
        }

        static T Loaded<T>(T module, Action<T> load)
        {
            load(module);
            return module;
        }

        /// <summary>Fields that differ between two of the mod's objects, through the ones they hold, with the first difference in each.</summary>
        static Dictionary<string, string> Compare(string name, object a, object b)
        {
            var differences = new Dictionary<string, string>();
            Compare(a, b, name, differences, new HashSet<object>(new ByReference()));
            return differences;
        }

        static void Compare(object a, object b, string field, Dictionary<string, string> differences, HashSet<object> seen)
        {
            Type type = (a ?? b)?.GetType();
            // Pointers are to texture names, in memory of their own.
            if (type == null || type == typeof(IntPtr) || differences.ContainsKey(field))
            {
                return;
            }
            if (a == null || b == null || type.IsPrimitive || type.IsEnum || a is string || a is DateTime || a is Color)
            {
                if (!Equals(a, b))
                {
                    differences[field] = FormattableString.Invariant($"{a ?? "none"}, {b ?? "none"}");
                }
            }
            else if (a is IDictionary)
            {
                // Values by handling or model, empty until the game runs.
            }
            else if (a is IEnumerable list)
            {
                List<object> x = list.Cast<object>().ToList(), y = ((IEnumerable)b).Cast<object>().ToList();
                if (x.Count != y.Count)
                {
                    differences[field] = $"{x.Count} values, {y.Count} values";
                    return;
                }
                for (int i = 0; i < x.Count; i++)
                {
                    Compare(x[i], y[i], field + "[]", differences, seen);
                }
            }
            else if (type.Assembly == typeof(IniFile).Assembly && type != typeof(IniFile) && type != typeof(ScriptAudio) && (type.IsValueType || seen.Add(a)))
            {
                // Settings of these are public, and their private fields random.
                bool random = type == typeof(RoadModel) || type == typeof(Wind);
                foreach (FieldInfo f in type.GetFields(BindingFlags.Instance | BindingFlags.Public | (random ? 0 : BindingFlags.NonPublic)))
                {
                    Compare(f.GetValue(a), f.GetValue(b), field + "." + f.Name, differences, seen);
                }
            }
        }

        sealed class ByReference : IEqualityComparer<object>
        {
            bool IEqualityComparer<object>.Equals(object x, object y) => ReferenceEquals(x, y);
            int IEqualityComparer<object>.GetHashCode(object x) => RuntimeHelpers.GetHashCode(x);
        }
    }
}
