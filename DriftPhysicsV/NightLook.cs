// Dash cam's night look, without game calls. Plan: references/dashcam-realism-plan.md.

using System;

namespace DriftPhysics
{
    enum NightLookChoice
    {
        Off,
        Dark,
        Contrast,
        Overexposed,
    }

    /// <summary>Views with the night look and coronas: the dash cam, every Car Camera shot, or every view, the game's too.</summary>
    enum NightLookCameras
    {
        DashCam,
        CarCamera,
        All,
    }

    /// <summary>
    /// The timecycle modifier from DriftPhysicsV's dlcpack for the night look and coronas, and its strength from the game
    /// hour, faded in and out with the dash cam.
    /// </summary>
    sealed class NightLook
    {
        /// <summary>
        /// Strength by day with a look on: the dlcpack's coronas off stay clamped at 0 at any strength above about 1%, and
        /// fade back in at 0.
        /// </summary>
        public const float MinStrength = 0.02f;
        /// <summary>Rate of the fade when the dash cam turns on or off, 1/s.</summary>
        const float FadeRate = 2f;

        public NightLookChoice Look;
        public bool CoronasOff;
        /// <summary>Game hours, 0 to 24: darkness grows from DuskStart to DuskEnd and fades from DawnStart to DawnEnd.</summary>
        public float DuskStart = 19f, DuskEnd = 21f, DawnStart = 5f, DawnEnd = 7f;

        float blend;

        /// <summary>Modifier for the choices; null for none.</summary>
        public string Modifier { get; private set; }
        /// <summary>Modifier's strength, 0 to 1; 0 when none applies.</summary>
        public float Strength { get; private set; }

        /// <summary>Moves the fade on by dt, with the dash cam on or off, at hour, 0 to 24.</summary>
        public void Update(bool on, float hour, float dt)
        {
            blend = on ? Math.Min(1f, blend + FadeRate * dt) : Math.Max(0f, blend - FadeRate * dt);
            Modifier = Name(Look, CoronasOff);
            float night = Look == NightLookChoice.Off ? 1f : Math.Max(MinStrength, Darkness(hour));
            Strength = Modifier == null ? 0f : night * blend;
        }

        public static string Name(NightLookChoice look, bool coronasOff)
        {
            if (look == NightLookChoice.Off)
            {
                return coronasOff ? "dpv_coronas_off" : null;
            }
            return "dpv_" + look.ToString().ToLowerInvariant() + (coronasOff ? "_off" : "_normal");
        }

        /// <summary>Night's share at hour: 0 by day, 1 at night, eased over dusk and dawn; spans can cross midnight.</summary>
        public float Darkness(float hour)
        {
            if (Within(hour, DuskStart, DuskEnd))
            {
                return Smooth(Share(hour, DuskStart, DuskEnd));
            }
            if (Within(hour, DuskEnd, DawnStart))
            {
                return 1f;
            }
            if (Within(hour, DawnStart, DawnEnd))
            {
                return 1f - Smooth(Share(hour, DawnStart, DawnEnd));
            }
            return 0f;
        }

        static float Wrap(float hours) => ((hours % 24f) + 24f) % 24f;

        static bool Within(float hour, float from, float to) => Wrap(hour - from) <= Wrap(to - from);

        static float Share(float hour, float from, float to)
        {
            float span = Wrap(to - from);
            return span <= 0f ? 1f : Wrap(hour - from) / span;
        }

        static float Smooth(float x) => x * x * (3f - 2f * x);
    }
}
