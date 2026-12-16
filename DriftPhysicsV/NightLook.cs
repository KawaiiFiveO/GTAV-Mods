// Dash cam's night look, without game calls. Plan: references/dashcam-realism-plan.md.

using System;
using System.Collections.Generic;

namespace DriftPhysics
{
    enum NightLookChoice
    {
        Off,
        Dark,
        Contrast,
        Overexposed,
    }

    /// <summary>Coronas: the game's; off on near lights, distant ones kept; or AllOff, distant ones hidden too.</summary>
    enum CoronaChoice
    {
        Normal,
        Off,
        AllOff,
    }

    /// <summary>
    /// Views that count as dash cams, for the night look, coronas, and stamp, from [DashCam] Cameras: Car Camera's shots by
    /// name, CarCamera for every shot, and All for every view, the game's too; DashCam alone when none of them is read.
    /// </summary>
    sealed class DashCamViews
    {
        public bool All { get; private set; }
        public bool CarCamera { get; private set; }
        readonly HashSet<CarShot> shots = new HashSet<CarShot>();

        public static DashCamViews Parse(string text)
        {
            var views = new DashCamViews();
            foreach (string part in (text ?? "").Split(','))
            {
                string name = part.Trim();
                if (name.Equals("All", StringComparison.OrdinalIgnoreCase))
                {
                    views.All = true;
                }
                else if (name.Equals("CarCamera", StringComparison.OrdinalIgnoreCase))
                {
                    views.CarCamera = true;
                }
                else if (Enum.TryParse(name, true, out CarShot shot) && Enum.IsDefined(typeof(CarShot), shot) && !int.TryParse(name, out _))
                {
                    views.shots.Add(shot);
                }
            }
            if (!views.All && !views.CarCamera && views.shots.Count == 0)
            {
                views.shots.Add(CarShot.DashCam);
            }
            return views;
        }

        /// <summary>The view is one of them: carCamera is Car Camera showing, shot the shot it shows.</summary>
        public bool Shows(bool carCamera, CarShot shot) => All || (carCamera && (CarCamera || shots.Contains(shot)));
    }

    /// <summary>
    /// The timecycle modifier from DriftPhysicsV's dlcpack for the night look and coronas, and its strength from the game
    /// hour, faded in and out with the dash cam. Coronas set for every view apply outside the dash cam too.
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
        /// <summary>Coronas in the dash cam, and in every view; the dash cam takes the one that hides more.</summary>
        public CoronaChoice Coronas, EveryViewCoronas;
        /// <summary>Game hours, 0 to 24: darkness grows from DuskStart to DuskEnd and fades from DawnStart to DawnEnd.</summary>
        public float DuskStart = 19f, DuskEnd = 21f, DawnStart = 5f, DawnEnd = 7f;

        float blend;

        /// <summary>Modifier for the choices; null for none.</summary>
        public string Modifier { get; private set; }
        /// <summary>Modifier's strength, 0 to 1; 0 when none applies.</summary>
        public float Strength { get; private set; }
        /// <summary>Night look's own strength, 0 to 1; 0 with coronas alone.</summary>
        public float LookStrength { get; private set; }

        /// <summary>Moves the fade on by dt, with the dash cam on or off, at hour, 0 to 24.</summary>
        public void Update(bool on, float hour, float dt)
        {
            // A fade from 0 would show coronas that are off in every view.
            bool everyView = EveryViewCoronas != CoronaChoice.Normal;
            float step = everyView ? 1f : FadeRate * dt;
            blend = on ? Math.Min(1f, blend + step) : Math.Max(0f, blend - step);
            bool inView = blend > 0f;
            NightLookChoice look = inView ? Look : NightLookChoice.Off;
            Modifier = Name(look, inView && Coronas > EveryViewCoronas ? Coronas : EveryViewCoronas);
            float night = look == NightLookChoice.Off ? 1f : Math.Max(MinStrength, Darkness(hour));
            Strength = Modifier == null ? 0f : night * (everyView ? 1f : blend);
            LookStrength = look == NightLookChoice.Off ? 0f : Strength;
        }

        public static string Name(NightLookChoice look, CoronaChoice coronas)
        {
            string corona = coronas.ToString().ToLowerInvariant();
            if (look == NightLookChoice.Off)
            {
                return coronas == CoronaChoice.Normal ? null : "dpv_coronas_" + corona;
            }
            return "dpv_" + look.ToString().ToLowerInvariant() + "_" + corona;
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
