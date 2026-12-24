using System;

namespace DriftPhysics
{
    enum WeightPreset { Normal, Heavy }

    /// <summary>
    /// The Heavy preset, for footage of a heavier car: brake force limited and clutch change rates lowered in the handling
    /// of the player's car, for every car with it. Debug tests override its values, and hold the game's turbo boost.
    /// </summary>
    sealed class Weight
    {
        public WeightPreset Preset = WeightPreset.Normal;
        /// <summary>Heavy's brake force at most, and its factor on the clutch change rates.</summary>
        public float BrakeForce = 0.15f, Clutch = 0.75f;
        /// <summary>Test brake force limit and clutch factor, in place of Heavy's, Normal included; NaN for off.</summary>
        public float TestBrake = float.NaN, TestClutch = float.NaN;
        /// <summary>Test turbo boost, -1 to 1, written each frame; NaN for off.</summary>
        public float TestTurbo = float.NaN;

        public void Load(IniFile ini)
        {
            Preset = Enum.TryParse(ini.GetValue("Weight", "Preset", "Normal").Trim(), true, out WeightPreset p) ? p : WeightPreset.Normal;
            BrakeForce = MathUtil.Clamp(ini.GetValue("Weight", "BrakeForce", 0.15f), 0.05f, 2f);
            Clutch = MathUtil.Clamp(ini.GetValue("Weight", "Clutch", 0.75f), 0.1f, 1f);
        }

        /// <summary>Each frame; driving is the player at the wheel of state's car.</summary>
        public void Update(VehicleState state, HandlingLayer layer, bool driving)
        {
            bool heavy = Preset == WeightPreset.Heavy;
            var w = new HandlingLayer.Weighting
            {
                BrakeMost = !float.IsNaN(TestBrake) ? TestBrake : heavy ? BrakeForce : float.MaxValue,
                Clutch = !float.IsNaN(TestClutch) ? TestClutch : heavy ? Clutch : 1f,
            };
            layer.Weigh(driving ? state.Handling.MemoryAddress : IntPtr.Zero, w);
            if (driving && !float.IsNaN(TestTurbo))
            {
                state.Vehicle.Turbo = TestTurbo;
            }
        }
    }
}
