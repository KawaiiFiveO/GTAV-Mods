using GTA;

namespace DriftPhysics
{
    /// <summary>
    /// Realistic power on the player's car: engines pull by revs, and turbos build boost, through slide power's torque
    /// multiplier. With the game's turbo upgrade, its own boost is held at 0, where it adds no power, keeping its sound.
    /// </summary>
    sealed class RealisticPower
    {
        public bool On;

        readonly PerHandling<PowerSettings> settings = new PerHandling<PowerSettings>("Power", PowerSettings.Read);
        readonly PowerCurve curve = new PowerCurve();

        public void Load(IniFile ini)
        {
            On = ini.GetValue("Power", "Realistic", false);
            settings.Load(ini);
        }

        /// <summary>Each frame, before slide power; driving is the player at the wheel of state's car, with physics on.</summary>
        public void Update(VehicleState state, SlidePower slide, bool driving)
        {
            if (!On || !driving)
            {
                curve.Reset();
                slide.Realistic = false;
                slide.Power = 1f;
                slide.Boost = 0f;
                slide.SlideDeadZone = 0f;
                return;
            }
            PowerSettings s = settings.For(state.HandlingName);
            slide.Realistic = true;
            slide.Power = curve.Update(s, state.Rpm, state.ThrottleInput, state.TurboInstalled, Game.LastFrameTime);
            slide.Boost = curve.Boost;
            slide.SlideDeadZone = s.SlideDeadZone;
            if (state.TurboInstalled && state.Vehicle.Turbo > 0f)
            {
                state.Vehicle.Turbo = 0f;
            }
        }
    }
}
