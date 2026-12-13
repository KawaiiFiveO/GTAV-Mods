using System;

namespace DriftPhysics
{
    /// <summary>Dash cam wipers: Auto picks a mode from rain and speed.</summary>
    enum WiperSetting { Auto, Off, Intermittent, Low, High }

    /// <summary>Wiper layout: Auto mirrors it for a car with its driver on the right.</summary>
    enum WiperSide { Auto, Normal, Mirrored }

    /// <summary>
    /// Dash cam wipers' blade position, in game time: strokes up and back with a pause between, by mode. A mode change
    /// waits for the blade to park, as a car's wipers do. No game calls.
    /// </summary>
    sealed class WiperClock
    {
        /// <summary>One way of a stroke and the pause after it, s: High about 65 wipes a minute, Low about 45.</summary>
        public const float HighStroke = 0.45f, HighPause = 0.05f, LowStroke = 0.55f, LowPause = 0.25f, IntermittentPause = 4f;
        /// <summary>Auto's rain levels for Intermittent, Low, and High; and the speed, km/h, above which it steps up one.</summary>
        public const float AutoIntermittent = 0.05f, AutoLow = 0.3f, AutoHigh = 0.65f, AutoFast = 80f;

        /// <summary>Mode running: Off, Intermittent, Low, or High.</summary>
        public WiperSetting Running { get; private set; } = WiperSetting.Off;
        /// <summary>Blade's place in its sweep: 0 parked, 1 at the top.</summary>
        public float Position { get; private set; }
        /// <summary>Factor on the strokes' speed; the pauses between them stay.</summary>
        public float Speed = 1f;
        /// <summary>One way of the running mode's stroke, s, at Speed.</summary>
        public float StrokeSeconds => StrokeTime(Running) / Speed;

        /// <summary>Time into the stroke, s; negative while parked.</summary>
        float stroke = -1f;
        float pauseLeft;

        public void Reset()
        {
            Running = WiperSetting.Off;
            Position = 0f;
            stroke = -1f;
            pauseLeft = 0f;
        }

        /// <summary>One frame: the setting; rain on the glass, 0 to 1; the car's speed, km/h; and the frame's length, s.</summary>
        public void Update(WiperSetting setting, float rain, float speed, float dt)
        {
            if (stroke >= 0f)
            {
                stroke += dt;
                float u = stroke * Speed / StrokeTime(Running);
                if (u < 2f)
                {
                    Position = Ease(u < 1f ? u : 2f - u);
                    return;
                }
                stroke = -1f;
                pauseLeft = PauseTime(Running);
            }
            Position = 0f;
            WiperSetting mode = setting == WiperSetting.Auto ? AutoMode(rain, speed) : setting;
            if (mode != Running)
            {
                pauseLeft = Running == WiperSetting.Off ? 0f : Math.Min(pauseLeft, PauseTime(mode));
                Running = mode;
            }
            if (Running == WiperSetting.Off)
            {
                return;
            }
            pauseLeft -= dt;
            if (pauseLeft <= 0f)
            {
                stroke = 0f;
            }
        }

        /// <summary>Whether the wipers are mirrored, for the setting and the car's driver's side.</summary>
        internal static bool Mirrored(WiperSide side, bool driverOnRight) => side == WiperSide.Mirrored || (side == WiperSide.Auto && driverOnRight);

        internal static WiperSetting AutoMode(float rain, float speed)
        {
            int step = rain >= AutoHigh ? 3 : rain >= AutoLow ? 2 : rain >= AutoIntermittent ? 1 : 0;
            if (step > 0 && speed > AutoFast)
            {
                step = Math.Min(3, step + 1);
            }
            return step == 0 ? WiperSetting.Off : step == 1 ? WiperSetting.Intermittent : step == 2 ? WiperSetting.Low : WiperSetting.High;
        }

        static float StrokeTime(WiperSetting mode) => mode == WiperSetting.High ? HighStroke : LowStroke;

        static float PauseTime(WiperSetting mode) =>
            mode == WiperSetting.High ? HighPause : mode == WiperSetting.Low ? LowPause : IntermittentPause;

        /// <summary>Slow to start and to stop at each end of the sweep, with no jolt.</summary>
        static float Ease(float u) => Math.Min(1f, Math.Max(0f, u * u * u * (u * (u * 6f - 15f) + 10f)));
    }
}
