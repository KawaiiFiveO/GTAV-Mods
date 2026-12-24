using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    enum HandlingPolicy { None, Rules, Profile }

    /// <summary>
    /// Edits handling in memory after the game loads. Each handling gets a policy: rules (shape fields moved toward
    /// targets for the car's class and drivetrain, from [Rules]), profile (values from its [Handling.NAME] section, in
    /// handling.meta units), or none. Changes are computed from the values as loaded, which the layer keeps; a reload
    /// restores them and applies the policies again. Every car with the same handling changes, AI traffic included.
    /// </summary>
    sealed class HandlingLayer
    {
        sealed class Entry
        {
            public IntPtr Address;
            public byte[] Loaded;
            /// <summary>Offsets the layer has written, with the value as loaded.</summary>
            public readonly List<int> Written = new List<int>();
        }

        /// <summary>
        /// Fields a profile can't change in game: the model keeps the value from the first car spawned with it until the
        /// game restarts, so a restore doesn't reach it.
        /// </summary>
        static readonly HashSet<string> ModelFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "vecCentreOfMassOffset" };

        readonly Dictionary<IntPtr, Entry> entries = new Dictionary<IntPtr, Entry>();
        readonly Dictionary<IntPtr, HandlingPolicy> policies = new Dictionary<IntPtr, HandlingPolicy>();
        HashSet<IntPtr> vanilla;
        /// <summary>Vehicle classes of the vanilla models that use each handling.</summary>
        readonly Dictionary<IntPtr, List<VehicleClass>> vanillaClasses = new Dictionary<IntPtr, List<VehicleClass>>();
        RuleSettings rules;
        /// <summary>Handlings with a steering lock above driftTuneLock degrees as loaded: Rockstar's drift tunes.</summary>
        readonly HashSet<IntPtr> driftTunes = new HashSet<IntPtr>();
        bool driftTunesOn = true;
        float driftTuneLock = 60f;
        HandlingPolicy vanillaPolicy = HandlingPolicy.Rules, addOnPolicy = HandlingPolicy.None;
        /// <summary>Classes from a Class key in [Handling.NAME].</summary>
        readonly Dictionary<IntPtr, VehicleClass> classOverrides = new Dictionary<IntPtr, VehicleClass>();
        /// <summary>Section names of handlings with a [Handling.NAME] section.</summary>
        readonly Dictionary<IntPtr, string> sectionNames = new Dictionary<IntPtr, string>();
        /// <summary>Add-on classes, from vehicles.meta through the game.</summary>
        readonly Dictionary<IntPtr, VehicleClass> addOnClasses = new Dictionary<IntPtr, VehicleClass>();
        /// <summary>Add-on handlings seen on the player's car; AddOnPolicy applies to them.</summary>
        readonly HashSet<IntPtr> seenAddOns = new HashSet<IntPtr>();
        readonly Dictionary<IntPtr, Diagnosis> diagnoses = new Dictionary<IntPtr, Diagnosis>();

        /// <summary>A handling's class, its source, and, for add-ons, fixes and flags.</summary>
        public sealed class Diagnosis
        {
            public string ClassLine;
            public List<string> Lines = new List<string>();
        }

        public bool Enabled = true;

        /// <param name="vanilla">Vanilla handlings, for tests; null to find them from the game's models.</param>
        public HandlingLayer(IEnumerable<IntPtr> vanilla = null)
        {
            this.vanilla = vanilla == null ? null : new HashSet<IntPtr>(vanilla);
        }

        /// <summary>
        /// Heavy over the policy's values: brake force at most BrakeMost, as deceleration follows brake force alone, not
        /// the car's; clutch change rates times Clutch, 1 leaving them as they are.
        /// </summary>
        public struct Weighting
        {
            public float BrakeMost, Clutch;
            public static readonly Weighting None = new Weighting { BrakeMost = float.MaxValue, Clutch = 1f };
        }

        /// <summary>Handling Heavy is on, its factors, and the policy's values under them.</summary>
        IntPtr weighted;
        Weighting weighting = Weighting.None;
        HandlingFields.Values weightBase;
        static readonly string[] WeightFields = { "fBrakeForce", "fClutchChangeRateScaleUpShift", "fClutchChangeRateScaleDownShift" };

        /// <summary>Messages for the player from the last Apply, such as unknown fields.</summary>
        public readonly List<string> Messages = new List<string>();

        /// <summary>True when the handling belongs to a vanilla car model.</summary>
        public bool IsVanilla(IntPtr handling)
        {
            FindVanilla();
            return vanilla.Contains(handling);
        }

        public HandlingPolicy PolicyOf(IntPtr handling)
        {
            if (!Enabled)
            {
                return HandlingPolicy.None;
            }
            return policies.TryGetValue(handling, out HandlingPolicy p) ? p : IsDriftTune(handling) ? HandlingPolicy.None
                : IsVanilla(handling) ? vanillaPolicy : addOnPolicy;
        }

        /// <summary>True for a drift tune: a vanilla handling with a steering lock above [DriftTunes] MinLock as loaded.</summary>
        public bool IsDriftTune(IntPtr handling) => driftTunesOn && driftTunes.Contains(handling);

        /// <summary>
        /// Restores every handling the layer changed, then applies the policies in the INI.
        /// Returns the handlings whose memory changed.
        /// </summary>
        public HashSet<IntPtr> Apply(Config config)
        {
            Messages.Clear();
            IniFile ini = config.Ini;
            Enabled = ini.GetValue("HandlingLayer", "Enabled", true);
            vanillaPolicy = ParsePolicy(ini.GetValue("HandlingLayer", "VanillaPolicy", "rules"), HandlingPolicy.Rules);
            addOnPolicy = ParsePolicy(ini.GetValue("HandlingLayer", "AddOnPolicy", "none"), HandlingPolicy.None);

            driftTunesOn = ini.GetValue("DriftTunes", "Enabled", true);
            driftTuneLock = ini.GetValue("DriftTunes", "MinLock", 60f);

            var before = new Dictionary<IntPtr, byte[]>();
            foreach (Entry e in entries.Values)
            {
                before[e.Address] = Read(e.Address);
            }
            IntPtr reweigh = weighted;
            RestoreAll();
            FindDriftTunes();

            policies.Clear();
            classOverrides.Clear();
            sectionNames.Clear();
            diagnoses.Clear();
            foreach (string name in config.HandlingSections)
            {
                HandlingData h = HandlingData.GetByHash(HandlingInfo.Joaat(name));
                if (h == null || !h.IsValid)
                {
                    continue;
                }
                IntPtr address = h.MemoryAddress;
                sectionNames[address] = name;
                string clsText = ini.GetValue("Handling." + name, "Class", "");
                if (clsText.Length > 0)
                {
                    if (Enum.TryParse(clsText.Trim(), true, out VehicleClass c))
                    {
                        classOverrides[address] = c;
                    }
                    else
                    {
                        Messages.Add(name + ": unknown Class " + clsText);
                    }
                }
                string text = ini.GetValue("Handling." + name, "Policy", "");
                if (text.Length > 0)
                {
                    policies[address] = ParsePolicy(text, IsVanilla(address) ? vanillaPolicy : addOnPolicy);
                }
                if (PolicyOf(address) == HandlingPolicy.Profile)
                {
                    ApplyProfile(ini, name, address);
                }
            }
            rules = RuleSettings.Read(ini);
            FindVanilla();
            var ruled = new HashSet<IntPtr>(vanilla);
            ruled.UnionWith(policies.Keys);
            ruled.UnionWith(seenAddOns);
            foreach (IntPtr address in ruled)
            {
                if (PolicyOf(address) == HandlingPolicy.Rules)
                {
                    ApplyRules(address, policies.ContainsKey(address));
                }
            }

            // Heavy again, over the new policy values, so a reload with it on doesn't count as a change.
            if (reweigh != IntPtr.Zero)
            {
                WeighNow(reweigh);
            }

            var changed = new HashSet<IntPtr>();
            foreach (Entry e in entries.Values)
            {
                byte[] now = Read(e.Address);
                byte[] old = before.TryGetValue(e.Address, out byte[] b) ? b : e.Loaded;
                if (!Same(now, old))
                {
                    changed.Add(e.Address);
                }
            }
            return changed;
        }

        /// <summary>
        /// Moves the handling's shape fields toward its group's targets by the rules' strength. Vanilla handlings get
        /// rules when one of their models is in a ruled class; a handling given Policy = rules in its section always does.
        /// </summary>
        void ApplyRules(IntPtr address, bool explicitPolicy)
        {
            VehicleClass? cls = ClassOf(address, null, out _);
            bool ruledClass = cls is VehicleClass known && rules.Classes.Contains(known);
            if (!ruledClass && !explicitPolicy)
            {
                return;
            }

            Entry e = EntryFor(address);
            var block = new HandlingFields.Block((byte[])e.Loaded.Clone());
            HandlingFields.Values values = HandlingFields.Read(block);
            var set = new List<HandlingFields.Field>();
            if (!IsVanilla(address))
            {
                HandlingDiagnostics.Fix(values, set);
            }
            string drive = RuleSettings.Drivetrain(values.F("fDriveBiasFront"));
            float s = rules.Strength;
            foreach (var t in rules.Targets)
            {
                float target = rules.Target(t.Key, cls, drive);
                if (t.Key == RuleSettings.GripFalloff)
                {
                    float max = values.F("fTractionCurveMax");
                    if (max > 0f)
                    {
                        float ratio = values.F("fTractionCurveMin") / max;
                        values["fTractionCurveMin"] = max * Lerp(ratio, target, s);
                        set.Add(HandlingFields.All["fTractionCurveMin"]);
                    }
                }
                else if (t.Key == RuleSettings.YawInertia)
                {
                    var v = (Vector3)values["vecInertiaMultiplier"];
                    values["vecInertiaMultiplier"] = new Vector3(v.X, v.Y, Lerp(v.Z, target, s));
                    set.Add(HandlingFields.All["vecInertiaMultiplier"]);
                }
                else
                {
                    values[t.Key] = Lerp(values.F(t.Key), target, s);
                    set.Add(HandlingFields.All[t.Key]);
                }
            }
            foreach (HandlingFields.Field field in set)
            {
                field.Write(block, values);
            }
            WriteBlock(e, block);
        }

        static float Lerp(float from, float to, float t) => from + (to - from) * t;

        /// <summary>
        /// The handling's class: a Class key in its section, else the vanilla models' class (the first ruled one), else
        /// the class from vehicles.meta of an add-on model named like the handling or of a car seen with it.
        /// </summary>
        VehicleClass? ClassOf(IntPtr address, Vehicle vehicle, out string source)
        {
            source = "INI";
            if (classOverrides.TryGetValue(address, out VehicleClass c))
            {
                return c;
            }
            source = "vanilla";
            if (vanillaClasses.TryGetValue(address, out List<VehicleClass> classes) && classes.Count > 0)
            {
                foreach (VehicleClass x in classes)
                {
                    if (rules != null && rules.Classes.Contains(x))
                    {
                        return x;
                    }
                }
                return classes[0];
            }
            source = "vehicles.meta";
            if (addOnClasses.TryGetValue(address, out c))
            {
                return c;
            }
            if (sectionNames.TryGetValue(address, out string name))
            {
                int hash = HandlingInfo.Joaat(name);
                if (Function.Call<bool>(Hash.IS_MODEL_IN_CDIMAGE, hash) && Function.Call<bool>(Hash.IS_MODEL_A_VEHICLE, hash))
                {
                    c = (VehicleClass)Function.Call<int>(Hash.GET_VEHICLE_CLASS_FROM_NAME, hash);
                    addOnClasses[address] = c;
                    return c;
                }
            }
            if (vehicle != null && vehicle.Exists())
            {
                c = vehicle.ClassType;
                addOnClasses[address] = c;
                return c;
            }
            source = "unknown";
            return null;
        }

        /// <summary>
        /// Keeps the values as loaded of the player's car's handling; each frame, before the assists write to it, as the layer
        /// can first change it while they do.
        /// </summary>
        public void Keep(IntPtr address) => EntryFor(address);

        /// <summary>
        /// For an add-on handling seen on the player's car for the first time: records it and applies AddOnPolicy or its
        /// section's rules policy. Returns true when its memory changed, so the car needs a respawn.
        /// </summary>
        public bool EnsureApplied(Vehicle vehicle)
        {
            HandlingData h = vehicle.HandlingData;
            if (!Enabled || rules == null || !h.IsValid || IsVanilla(h.MemoryAddress) || !seenAddOns.Add(h.MemoryAddress))
            {
                return false;
            }
            IntPtr address = h.MemoryAddress;
            ClassOf(address, vehicle, out _);
            if (PolicyOf(address) != HandlingPolicy.Rules)
            {
                return false;
            }
            byte[] before = Read(address);
            ApplyRules(address, policies.ContainsKey(address));
            return !Same(before, Read(address));
        }

        /// <summary>The handling's class and, for add-ons, invalid values fixed or found and values unusual for vanilla road cars.</summary>
        public Diagnosis Diagnose(Vehicle vehicle)
        {
            HandlingData h = vehicle.HandlingData;
            IntPtr address = h.MemoryAddress;
            if (diagnoses.TryGetValue(address, out Diagnosis d))
            {
                return d;
            }
            d = new Diagnosis();
            VehicleClass? cls = ClassOf(address, vehicle, out string source);
            // A profile's values are checked as set; others as loaded, before the rules' fixes.
            byte[] bytes = PolicyOf(address) != HandlingPolicy.Profile && entries.TryGetValue(address, out Entry e) ? e.Loaded : Read(address);
            HandlingFields.Values values = HandlingFields.Read(new HandlingFields.Block(bytes));
            string drive = RuleSettings.Drivetrain(values.F("fDriveBiasFront"));
            d.ClassLine = (cls?.ToString() ?? "unknown") + " (" + source + ")  " + drive + (IsDriftTune(address) ? "  drift tune" : "");
            if (!IsVanilla(address))
            {
                bool fixing = PolicyOf(address) == HandlingPolicy.Rules;
                foreach (string fix in HandlingDiagnostics.Fix(new HandlingFields.Values(values), new List<HandlingFields.Field>()))
                {
                    d.Lines.Add("~r~" + (fixing ? fix : fix.Substring(0, fix.LastIndexOf(':')) + ": invalid"));
                }
                d.Lines.AddRange(HandlingDiagnostics.Check(values, cls));
            }
            diagnoses[address] = d;
            return d;
        }

        /// <summary>Finds the drift tunes among vanilla handlings, from their values as loaded; the assists are restored first.</summary>
        void FindDriftTunes()
        {
            FindVanilla();
            driftTunes.Clear();
            HandlingFields.Field lockField = HandlingFields.All["fSteeringLock"];
            foreach (IntPtr address in vanilla)
            {
                byte[] bytes = entries.TryGetValue(address, out Entry e) ? e.Loaded : Read(address);
                if ((float)lockField.Read(new HandlingFields.Block(bytes)) > driftTuneLock)
                {
                    driftTunes.Add(address);
                }
            }
        }

        void ApplyProfile(IniFile ini, string name, IntPtr address)
        {
            Entry e = EntryFor(address);
            var block = new HandlingFields.Block((byte[])e.Loaded.Clone());
            HandlingFields.Values values = HandlingFields.Read(block);
            var set = new List<HandlingFields.Field>();
            foreach (HandlingFields.Field field in HandlingFields.All.Values)
            {
                string text = ini.GetValue("Handling." + name, field.Name, "");
                if (text.Length == 0)
                {
                    continue;
                }
                if (ModelFields.Contains(field.Name))
                {
                    Messages.Add(name + ": " + field.Name + " can't change in game; set it in handling.meta");
                    continue;
                }
                if (!HandlingFields.TryParse(field, text, out object value))
                {
                    Messages.Add(name + ": can't read " + field.Name + " = " + text);
                    continue;
                }
                values[field.Name] = value;
                set.Add(field);
            }
            foreach (HandlingFields.Field field in set)
            {
                field.Write(block, values);
            }
            WriteBlock(e, block);
        }

        /// <summary>Writes each 4-byte word of the block that differs from the handling as loaded.</summary>
        static void WriteBlock(Entry e, HandlingFields.Block block)
        {
            IntPtr address = e.Address;
            for (int offset = 0; offset < HandlingFields.BlockSize; offset += 4)
            {
                int bits = BitConverter.ToInt32(block.Bytes, offset);
                if (bits != BitConverter.ToInt32(e.Loaded, offset))
                {
                    Marshal.WriteInt32(address + offset, bits);
                    if (!e.Written.Contains(offset))
                    {
                        e.Written.Add(offset);
                    }
                }
            }
        }

        /// <summary>
        /// Heavy: brake force and clutch change rates of the handling at address changed by w, over its policy's values, for every car with that handling; the handling it was on before goes back. IntPtr.Zero or
        /// Weighting.None for off. Each frame; changes only when address or w does.
        /// </summary>
        public void Weigh(IntPtr address, Weighting w)
        {
            if (address == weighted && w.Equals(weighting))
            {
                return;
            }
            Unweigh();
            weighting = w;
            if (address != IntPtr.Zero && !w.Equals(Weighting.None))
            {
                WeighNow(address);
            }
        }

        void WeighNow(IntPtr address)
        {
            var block = new HandlingFields.Block(Read(address));
            weightBase = HandlingFields.Read(block);
            HandlingFields.Values values = HandlingFields.Read(block);
            values["fBrakeForce"] = Math.Min((float)values["fBrakeForce"], weighting.BrakeMost);
            values["fClutchChangeRateScaleUpShift"] = (float)values["fClutchChangeRateScaleUpShift"] * weighting.Clutch;
            values["fClutchChangeRateScaleDownShift"] = (float)values["fClutchChangeRateScaleDownShift"] * weighting.Clutch;
            WriteWeightFields(address, block, values);
            weighted = address;
        }

        void Unweigh()
        {
            if (weighted == IntPtr.Zero)
            {
                return;
            }
            var block = new HandlingFields.Block(Read(weighted));
            WriteWeightFields(weighted, block, weightBase);
            weighted = IntPtr.Zero;
        }

        /// <summary>
        /// Writes Heavy's fields from values, each word that differs from memory as it is; WriteBlock compares with the
        /// values as loaded, which misses a field going back to them.
        /// </summary>
        void WriteWeightFields(IntPtr address, HandlingFields.Block block, HandlingFields.Values values)
        {
            foreach (string name in WeightFields)
            {
                HandlingFields.All[name].Write(block, values);
            }
            Entry e = EntryFor(address);
            byte[] now = Read(address);
            for (int offset = 0; offset < HandlingFields.BlockSize; offset += 4)
            {
                int bits = BitConverter.ToInt32(block.Bytes, offset);
                if (bits == BitConverter.ToInt32(now, offset))
                {
                    continue;
                }
                Marshal.WriteInt32(address + offset, bits);
                if (bits != BitConverter.ToInt32(e.Loaded, offset) && !e.Written.Contains(offset))
                {
                    e.Written.Add(offset);
                }
            }
        }

        /// <summary>Writes back the values as loaded of every field the layer changed.</summary>
        public void RestoreAll()
        {
            weighted = IntPtr.Zero;
            foreach (Entry e in entries.Values)
            {
                foreach (int offset in e.Written)
                {
                    Marshal.WriteInt32(e.Address + offset, BitConverter.ToInt32(e.Loaded, offset));
                }
                e.Written.Clear();
            }
        }

        Entry EntryFor(IntPtr address)
        {
            if (!entries.TryGetValue(address, out Entry e))
            {
                e = new Entry { Address = address, Loaded = Read(address) };
                entries[address] = e;
            }
            return e;
        }

        void FindVanilla()
        {
            if (vanilla != null)
            {
                return;
            }
            vanilla = new HashSet<IntPtr>();
            foreach (VehicleHash hash in Enum.GetValues(typeof(VehicleHash)))
            {
                try
                {
                    HandlingData h = HandlingData.GetByVehicleModel(new Model((int)hash));
                    if (h != null && h.IsValid)
                    {
                        vanilla.Add(h.MemoryAddress);
                        var cls = (VehicleClass)Function.Call<int>(Hash.GET_VEHICLE_CLASS_FROM_NAME, (int)hash);
                        if (!vanillaClasses.TryGetValue(h.MemoryAddress, out List<VehicleClass> list))
                        {
                            vanillaClasses[h.MemoryAddress] = list = new List<VehicleClass>();
                        }
                        if (!list.Contains(cls))
                        {
                            list.Add(cls);
                        }
                    }
                }
                catch (Exception)
                {
                    // Models missing from this game build.
                }
            }
        }

        static byte[] Read(IntPtr address)
        {
            var bytes = new byte[HandlingFields.BlockSize];
            Marshal.Copy(address, bytes, 0, bytes.Length);
            return bytes;
        }

        static bool Same(byte[] a, byte[] b)
        {
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }
            return true;
        }

        static HandlingPolicy ParsePolicy(string text, HandlingPolicy fallback)
        {
            switch (text.Trim().ToLowerInvariant())
            {
                case "none": return HandlingPolicy.None;
                case "rules": return HandlingPolicy.Rules;
                case "profile": return HandlingPolicy.Profile;
                default: return fallback;
            }
        }
    }
}
