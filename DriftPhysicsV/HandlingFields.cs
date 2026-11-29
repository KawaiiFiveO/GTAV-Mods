using System;
using System.Collections.Generic;
using System.Globalization;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>
    /// CHandlingData fields by handling.meta name, in handling.meta units, for build 3725.
    /// Layout and units: references/gta5-handling-memory.md.
    /// </summary>
    static class HandlingFields
    {
        public enum Kind { Float, Int, Hex, Vector }

        /// <summary>A handling's values, by handling.meta name: float, int, or Vector3.</summary>
        public sealed class Values : Dictionary<string, object>
        {
            public Values() : base(StringComparer.OrdinalIgnoreCase) { }
            public Values(Values other) : base(other, StringComparer.OrdinalIgnoreCase) { }
            public float F(string name) => (float)this[name];
        }

        /// <summary>Writes into a copy of the CHandlingData block.</summary>
        public sealed class Block
        {
            public readonly byte[] Bytes;
            public Block(byte[] bytes) { Bytes = bytes; }
            public float GetF(int offset) => BitConverter.ToSingle(Bytes, offset);
            public int GetI(int offset) => BitConverter.ToInt32(Bytes, offset);
            public void SetF(int offset, float value) => Array.Copy(BitConverter.GetBytes(value), 0, Bytes, offset, 4);
            public void SetI(int offset, int value) => Array.Copy(BitConverter.GetBytes(value), 0, Bytes, offset, 4);
        }

        public sealed class Field
        {
            public string Name;
            public Kind Kind;
            public Func<Block, object> Read;
            /// <summary>Writes the field and the fields the game derives from it; reads other fields from the values.</summary>
            public Action<Block, Values> Write;
        }

        /// <summary>Bytes of CHandlingData that the layer keeps and writes.</summary>
        public const int BlockSize = 0x170;

        const float Deg = (float)(Math.PI / 180.0);

        public static readonly Dictionary<string, Field> All = new Dictionary<string, Field>(StringComparer.OrdinalIgnoreCase);

        static HandlingFields()
        {
            Plain("fMass", 0x0C);
            Scaled("fInitialDragCoeff", 0x10, 0.0001f);
            Plain("fDownforceModifier", 0x14);
            Plain("fPopUpLightRotation", 0x18);
            Add("vecCentreOfMassOffset", Kind.Vector, b => V(b, 0x20), (b, v) => SetV(b, 0x20, (Vector3)v["vecCentreOfMassOffset"]));
            Add("vecInertiaMultiplier", Kind.Vector, b => V(b, 0x30), (b, v) =>
            {
                var x = (Vector3)v["vecInertiaMultiplier"];
                SetV(b, 0x30, x);
                b.SetF(0x3C, x.X);
            });
            Add("fPercentSubmerged", Kind.Float, b => b.GetF(0x40), (b, v) =>
            {
                b.SetF(0x40, v.F("fPercentSubmerged"));
                b.SetF(0x44, 100f / v.F("fPercentSubmerged"));
            });
            Add("fDriveBiasFront", Kind.Float, b => b.GetF(0x48) == 0f ? 0f : b.GetF(0x4C) == 0f ? 1f : b.GetF(0x48) / 2f, (b, v) =>
            {
                float x = v.F("fDriveBiasFront");
                b.SetF(0x48, x <= 0f ? 0f : x >= 1f ? 1f : 2f * x);
                b.SetF(0x4C, x <= 0f ? 1f : x >= 1f ? 0f : 2f * (1f - x));
            });
            Add("nInitialDriveGears", Kind.Int, b => b.GetI(0x50), (b, v) => b.SetI(0x50, (int)v["nInitialDriveGears"]));
            Plain("fDriveInertia", 0x54);
            Plain("fClutchChangeRateScaleUpShift", 0x58);
            Plain("fClutchChangeRateScaleDownShift", 0x5C);
            Plain("fInitialDriveForce", 0x60);
            Add("fInitialDriveMaxFlatVel", Kind.Float, b => b.GetF(0x68) * 3.6f, (b, v) =>
            {
                float x = v.F("fInitialDriveMaxFlatVel");
                b.SetF(0x68, x / 3.6f);
                b.SetF(0x64, x * 1.2f / 3.6f);
            });
            Plain("fBrakeForce", 0x6C);
            Bias("fBrakeBiasFront", 0x74);
            Plain("fHandBrakeForce", 0x7C);
            Add("fSteeringLock", Kind.Float, b => b.GetF(0x80) / Deg, (b, v) =>
            {
                float x = v.F("fSteeringLock") * Deg;
                b.SetF(0x80, x);
                b.SetF(0x84, 1f / x);
            });
            Add("fTractionCurveMax", Kind.Float, b => b.GetF(0x88), (b, v) =>
            {
                b.SetF(0x88, v.F("fTractionCurveMax"));
                b.SetF(0x8C, 1f / v.F("fTractionCurveMax"));
                TractionRange(b, v);
            });
            Add("fTractionCurveMin", Kind.Float, b => b.GetF(0x90), (b, v) =>
            {
                b.SetF(0x90, v.F("fTractionCurveMin"));
                TractionRange(b, v);
            });
            Add("fTractionCurveLateral", Kind.Float, b => b.GetF(0x98) / Deg, (b, v) =>
            {
                float x = v.F("fTractionCurveLateral") * Deg;
                b.SetF(0x98, x);
                b.SetF(0x9C, 1f / x);
            });
            Add("fTractionSpringDeltaMax", Kind.Float, b => b.GetF(0xA0), (b, v) =>
            {
                b.SetF(0xA0, v.F("fTractionSpringDeltaMax"));
                b.SetF(0xA4, 1f / v.F("fTractionSpringDeltaMax"));
            });
            Plain("fLowSpeedTractionLossMult", 0xA8);
            Plain("fCamberStiffnesss", 0xAC);
            Bias("fTractionBiasFront", 0xB0);
            Plain("fTractionLossMult", 0xB8);
            Plain("fSuspensionForce", 0xBC);
            Scaled("fSuspensionCompDamp", 0xC0, 0.1f);
            Scaled("fSuspensionReboundDamp", 0xC4, 0.1f);
            Plain("fSuspensionUpperLimit", 0xC8);
            Plain("fSuspensionLowerLimit", 0xCC);
            Plain("fSuspensionRaise", 0xD0);
            Bias("fSuspensionBiasFront", 0xD4);
            Plain("fAntiRollBarForce", 0xDC);
            Bias("fAntiRollBarBiasFront", 0xE0);
            Plain("fRollCentreHeightFront", 0xE8);
            Plain("fRollCentreHeightRear", 0xEC);
            Plain("fCollisionDamageMult", 0xF0);
            Plain("fWeaponDamageMult", 0xF4);
            Plain("fDeformationDamageMult", 0xF8);
            Plain("fEngineDamageMult", 0xFC);
            Plain("fPetrolTankVolume", 0x100);
            Plain("fOilVolume", 0x104);
            Plain("fSeatOffsetDistX", 0x10C);
            Plain("fSeatOffsetDistY", 0x110);
            Plain("fSeatOffsetDistZ", 0x114);
            Add("nMonetaryValue", Kind.Int, b => b.GetI(0x118), (b, v) => b.SetI(0x118, (int)v["nMonetaryValue"]));
            Hex("strModelFlags", 0x124);
            Hex("strHandlingFlags", 0x128);
            Hex("strDamageFlags", 0x12C);
        }

        static void Add(string name, Kind kind, Func<Block, object> read, Action<Block, Values> write)
        {
            All[name] = new Field { Name = name, Kind = kind, Read = read, Write = write };
        }

        static void Plain(string name, int offset) => Scaled(name, offset, 1f);

        static void Scaled(string name, int offset, float scale)
        {
            Add(name, Kind.Float, b => b.GetF(offset) / scale, (b, v) => b.SetF(offset, v.F(name) * scale));
        }

        /// <summary>Front field 2v, rear field 2(1 − v).</summary>
        static void Bias(string name, int offset)
        {
            Add(name, Kind.Float, b => b.GetF(offset) / 2f, (b, v) =>
            {
                b.SetF(offset, 2f * v.F(name));
                b.SetF(offset + 4, 2f * (1f - v.F(name)));
            });
        }

        static void Hex(string name, int offset)
        {
            Add(name, Kind.Hex, b => b.GetI(offset), (b, v) => b.SetI(offset, (int)v[name]));
        }

        static void TractionRange(Block b, Values v)
        {
            float range = v.F("fTractionCurveMax") - v.F("fTractionCurveMin");
            b.SetF(0x94, range > 0f ? 1f / range : 1e8f);
        }

        static Vector3 V(Block b, int offset) => new Vector3(b.GetF(offset), b.GetF(offset + 4), b.GetF(offset + 8));

        static void SetV(Block b, int offset, Vector3 v)
        {
            b.SetF(offset, v.X);
            b.SetF(offset + 4, v.Y);
            b.SetF(offset + 8, v.Z);
        }

        /// <summary>Every field's value in the block, in handling.meta units.</summary>
        public static Values Read(Block block)
        {
            var values = new Values();
            foreach (Field f in All.Values)
            {
                values[f.Name] = f.Read(block);
            }
            return values;
        }

        /// <summary>Parses an INI value for the field; false when it can't be read.</summary>
        public static bool TryParse(Field field, string text, out object value)
        {
            value = null;
            CultureInfo inv = CultureInfo.InvariantCulture;
            text = text.Trim();
            switch (field.Kind)
            {
                case Kind.Float:
                    if (float.TryParse(text, NumberStyles.Float, inv, out float f)) { value = f; return true; }
                    return false;
                case Kind.Int:
                    if (int.TryParse(text, NumberStyles.Integer, inv, out int i)) { value = i; return true; }
                    return false;
                case Kind.Hex:
                    if (uint.TryParse(text, NumberStyles.HexNumber, inv, out uint x)) { value = unchecked((int)x); return true; }
                    return false;
                default:
                    string[] parts = text.Split(',');
                    if (parts.Length == 3
                        && float.TryParse(parts[0].Trim(), NumberStyles.Float, inv, out float vx)
                        && float.TryParse(parts[1].Trim(), NumberStyles.Float, inv, out float vy)
                        && float.TryParse(parts[2].Trim(), NumberStyles.Float, inv, out float vz))
                    {
                        value = new Vector3(vx, vy, vz);
                        return true;
                    }
                    return false;
            }
        }
    }
}
