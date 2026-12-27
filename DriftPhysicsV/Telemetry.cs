using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using GTA;
using GTA.Native;
using GTA.UI;

namespace DriftPhysics
{
    /// <summary>On-screen overlay and CSV log of the player's car.</summary>
    sealed class Telemetry : IDisposable
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const float LineHeight = 60f;
        /// <summary>Distance between tab-separated cells at scale 0.3, in pixels of 1280×720.</summary>
        const float ColumnWidth = 60f;

        readonly string logDir;
        readonly List<TextElement> cells = new List<TextElement>();
        readonly List<string> text = new List<string>();
        readonly StringBuilder row = new StringBuilder(512);

        public OverlayMode Overlay;
        /// <summary>No overlay or gauge this frame; set by the script.</summary>
        public bool Hidden;
        readonly MinimalHud hud = new MinimalHud();
        readonly Gauge gauge;
        /// <summary>Mode shown and logged, and what started the current Adaptive mode drift; set by the script each frame.</summary>
        public string ModeName = "Grip", AdaptiveTrigger = "";
        /// <summary>Police bump fix is active; set by the script each frame.</summary>
        public bool PoliceBumpFix;
        /// <summary>Manual transmission's gear, -1 when off; set by the script each frame.</summary>
        public int ManualGear = -1;
        /// <summary>Manual transmission's rev limiter is cutting the throttle; set by the script each frame.</summary>
        public bool RevCut;
        /// <summary>Manual transmission is matching revs for a downshift; set by the script each frame.</summary>
        public bool RevMatch;
        /// <summary>Manual transmission's engine braking, m/s², and the gear's top speed, m/s; set by the script each frame.</summary>
        public float EngineBrake, GearTop;
        /// <summary>
        /// Nitro's gamepad binding: each button held, as 0 and 1 in its order; whether it counts; a gamepad as last
        /// input; drive-by aim held, and as the game sees it after the mod's disabling; and the player doing a drive-by.
        /// Set by the script each frame.
        /// </summary>
        public string NitroButtons = "";
        public bool NitroPad, PadLast, AimHeld, AimGame, DriveBy;
        StreamWriter log;
        string logPath;
        int mark;
        string label = "";

        public bool IsLogging => log != null;

        /// <summary>Whether driftgauge.ytd is installed, for the overlay choices.</summary>
        public GaugeTexturesState GaugeTextures => gauge.Textures;

        /// <summary>For the Full overlay; set by the script.</summary>
        public NearMissDetector NearMiss;
        /// <summary>The gauge drew this frame, with the nitro level.</summary>
        public bool GaugeShown { get; private set; }
        /// <summary>Where the gauge drew in the last Update, as shares of the screen, or Empty.</summary>
        public RectangleF GaugeArea => GaugeShown ? gauge.Area : RectangleF.Empty;

        public Telemetry(string logDir, ScriptAudio audio)
        {
            this.logDir = logDir;
            gauge = new Gauge(audio);
        }

        public void Update(VehicleState s, SlidePower power, YawAssist yaw, SteeringAssist steering, DriftAssist drift, AirControl air, StabilityAssist stability, DriftSet driftSet, DriftBoost boost, Nitro nitro, Config config, bool hasCar)
        {
            if (log != null && hasCar)
            {
                WriteRow(s, power, yaw, steering, drift, air, stability, driftSet, boost, nitro);
            }
            gauge.Probe();
            if (Overlay == OverlayMode.Gauge && gauge.Textures == GaugeTexturesState.Missing)
            {
                // Asked for at start in the INI, but not installed.
                Overlay = OverlayMode.Off;
                GameApi.Notify("~b~DriftPhysicsV~w~: gauge textures not found. Install driftgauge.ytd.");
            }
            bool gaugeOn = Overlay == OverlayMode.Gauge && !Hidden;
            if (gaugeOn)
            {
                gauge.Update(s, hasCar, config, nitro);
            }
            gauge.RevBeep(s, gaugeOn && gauge.Showing, config);
            GaugeShown = gaugeOn && gauge.Drawn;
            if (!Hidden && Overlay == OverlayMode.Minimal)
            {
                hud.X = config.MinimalX;
                hud.Y = config.MinimalY;
                hud.Scale = config.MinimalScale;
                hud.Mph = config.SpeedMph;
                // Realistic power's boost, else the game's.
                float turbo = !hasCar || !s.TurboInstalled ? float.NaN : power.Realistic ? power.Boost : s.Turbo;
                hud.Draw(s, ModeName, AdaptiveTrigger, nitro.Firing, hasCar, turbo);
            }
            else if (!Hidden && Overlay == OverlayMode.Full)
            {
                DrawOverlay(s, power, yaw, steering, drift, air, stability, driftSet, boost, nitro, config, hasCar);
            }
        }

        void DrawOverlay(VehicleState s, SlidePower power, YawAssist yaw, SteeringAssist steering, DriftAssist drift, AirControl air, StabilityAssist stability, DriftSet driftSet, DriftBoost boost, Nitro nitro, Config config, bool hasCar)
        {
            text.Clear();
            text.Add("DriftPhysicsV telemetry" + (log != null ? $"  ~r~REC~w~ mark {mark} {label}" : ""));
            if (!hasCar)
            {
                text.Add("Not in a car");
            }
            else
            {
                HandlingData h = s.Handling;
                SlidePowerResult p = power.Player;
                text.Add($"{s.ModelName}  handling {s.HandlingName}  policy {s.Policy.ToString().ToLowerInvariant()}  {ModeName.ToLowerInvariant()} mode  drift {s.DriftBlend:F2}{(AdaptiveTrigger.Length > 0 ? " (" + AdaptiveTrigger + ")" : "")}");
                if (s.Diagnosis != null)
                {
                    text.Add("Class " + s.Diagnosis.ClassLine);
                    foreach (string line in s.Diagnosis.Lines)
                    {
                        text.Add("  ~y~" + line + "~w~");
                    }
                }
                text.Add($"Speed {s.Speed * 3.6f,6:F1} km/h  fwd {s.LocalVelocity.Y * 3.6f,6:F1}  side {s.LocalVelocity.X * 3.6f,6:F1}");
                text.Add($"Slip  {s.SlipAngle,6:F1} deg   yaw {s.YawRate,6:F1} deg/s{(s.InAir ? "  ~y~AIR~w~" : "")}");
                text.Add($"Steer in {s.SteerInput,5:F2}  wheel {s.SteeringAngle,5:F1} deg");
                text.Add($"In  thr {s.ThrottleInput:F2} brk {s.BrakeInput:F2} hb {(s.HandbrakeInput ? 1 : 0)}");
                text.Add($"Car thr {s.Throttle:F2} brk {s.Brake:F2} gear {s.Gear} next {s.NextGear}{(ManualGear >= 0 ? " manual " + ManualGear : "")} clutch {s.Clutch:F2} rpm {s.Rpm:F2}  turbo {(s.TurboInstalled ? s.Turbo.ToString("F2", Inv) : "none")}");
                text.Add($"Drive wheels {s.WheelSpeed * 3.6f,6:F1} km/h  spin {(s.WheelSpeed - s.LocalVelocity.Y) * 3.6f,6:F1}");
                // A trainer's top speed stays on the car through handling changes.
                string limit = float.IsNaN(s.TopSpeedLimit) ? "?" : s.TopSpeedLimit < 0f ? "none"
                    : $"~y~{s.TopSpeedLimit * 3.6f:F0} km/h~w~";
                text.Add($"Top speed  estimate {s.EstimatedMaxSpeed * 3.6f:F0} km/h  car's own {limit}");
                text.Add((power.On ? "Slide power" : "Slide power ~y~off~w~")
                    + $"  angle {p.Angle:F1}  speed x{p.SpeedFactor:F2}  angle x{p.AngleFactor:F2}  = {p.Multiplier:F2}");
                text.Add($"Torque  nitro {power.Nitro:F2}  total {power.Total:F2}");
                DriftBoostResult db = boost.Player;
                text.Add((boost.On ? "Drift boost" : "Drift boost ~y~off~w~") + $"  charge {db.Charge:F2}  torque +{db.Torque:F2}  pull {db.Pull:F1} m/s2");
                if (nitro.Vehicle != null)
                {
                    text.Add($"Nitro  level {nitro.Level:F2}"
                        + (nitro.Charges > 0 ? $"  charges {nitro.Ready}/{nitro.Charges}  ring {nitro.Ring:F2}" : "")
                        + (nitro.Firing ? "  ~b~firing~w~" : "")
                        + $"  last trick {(nitro.LastTrick.Length > 0 ? nitro.LastTrick : "-")}" + PassText());
                }
                text.Add("Profile settings 300-310 " + ProfileSettings());
                YawAssistResult ya = yaw.Player;
                text.Add((yaw.On ? "Yaw assist" : "Yaw assist ~y~off~w~")
                    + $"  {(ya.State == 1 ? "on" : ya.State == 2 ? "damp" : "-")}  c {ya.C:F1}  damp {ya.YawDampRate:F1}/s  roll/pitch c {ya.RollPitchC:F1}  align {ya.AlignAccel:F0} deg/s2");
                SteeringAssistResult c = steering.Player;
                text.Add((steering.On ? "Steering" : "Steering ~y~off~w~")
                    + $"  latch {(c.Latched ? "yes" : "no")}  counter {(c.Countersteering ? "~g~yes~w~" : "no")}  lock {c.Lock:F1} base {c.BaseLock:F1}  target {c.Target:F1}  front slip {c.FrontSlip:F1} cap {c.SlipCap:F1}");
                DriftAssistResult d = drift.Player;
                text.Add((drift.Blend > 0f ? "Drift assist" : "Drift assist ~y~off~w~")
                    + (d.Active ? $"  {d.Class.ToString().ToUpperInvariant()}  rear grip x{d.GripFactor:F3} (in {d.GripInput:F2})  yaw damp {d.YawDampRate:F1}/s  momentum {d.Momentum:F1} turn {d.MomentumTurn:F1} m/s2" : ""));
                StabilityAssistResult sa = stability.Player;
                DriftSetResult ds = driftSet.Player;
                text.Add((sa.Active ? $"Stability assist  rear grip x{sa.GripFactor:F3}  collision {sa.Pulse:F2}  front grip x{sa.FrontFactor:F3}  edge trim x{sa.EdgeTrim:F3} limit {sa.EdgeLimit:F2}" : "Stability assist -")
                    + (ds.Active ? $"  Drift set  drive F {ds.DriveBiasFront:F2}" : "") + $"  downforce x{ds.DownforceFactor:F2}");
                AirControlResult a = air.Player;
                text.Add((air.On ? "Air control limit" : "Air control limit ~y~off~w~")
                    + (a.Active ? $"  removed pitch {a.Removed.X:F0} roll {a.Removed.Y:F0} yaw {a.Removed.Z:F0} deg/s" : ""));
                text.Add("Wheel	LF	RF	LR	RR");
                text.Add("Ground" + WheelColumns(s, w => w.Exists ? (w.Contact ? "yes" : "~y~no~w~") : "-"));
                text.Add("Driven" + WheelColumns(s, w => w.Exists ? (w.Driven ? "yes" : "no") : "-"));
                text.Add("Slip" + WheelColumns(s, w => w.Exists ? w.SlipAngle.ToString("F1", Inv) : "-"));
                text.Add($"Mass {h.Mass:F0}  drive F {HandlingInfo.DriveBiasFront(h):F2}  force {h.InitialDriveForce:F3}  inertia {h.DriveInertia:F2}  top {HandlingInfo.MaxFlatVel(h):F0}");
                text.Add($"Grip max {h.TractionCurveMax:F2} min {h.TractionCurveMin:F2} lat {HandlingInfo.Degrees(h.TractionCurveLateral):F1}  bias F {h.TractionBiasFront / 2f:F3}");
                text.Add($"Loss {h.TractionLossMultiplier:F2} low-speed {h.LowSpeedTractionLossMultiplier:F2}  lock {HandlingInfo.Degrees(h.SteeringLock):F1}");
                text.Add($"Brake {h.BrakeForce:F2} bias F {h.BrakeBiasFront / 2f:F2}  hb {h.HandBrakeForce:F2}  drag {HandlingInfo.DragCoeff(h):F2}");
                text.Add($"Inertia {h.InertiaMultiplier.X:F2} {h.InertiaMultiplier.Y:F2} {h.InertiaMultiplier.Z:F2}  CoM z {h.CenterOfMassOffset.Z:F2}");
            }

            float scale = config.OverlayScale;
            float step = LineHeight * scale;
            float x = config.OverlayX, y = config.OverlayY;

            // Background, in screen fractions of the 1280×720 overlay space.
            float width = 470f * scale / 0.3f, height = step * text.Count + 6f;
            Function.Call(Hash.DRAW_RECT, (x - 4f + width / 2f) / 1280f, (y - 3f + height / 2f) / 720f,
                width / 1280f, height / 720f, 0, 0, 0, 140, false);

            // Cells split by tabs are drawn in fixed columns; the font is proportional.
            int used = 0;
            float column = ColumnWidth * scale / 0.3f;
            for (int i = 0; i < text.Count; i++)
            {
                string[] parts = text[i].Split('	');
                for (int k = 0; k < parts.Length; k++)
                {
                    if (used == cells.Count)
                    {
                        cells.Add(new TextElement("", PointF.Empty, scale, Color.White, GTA.UI.Font.ChaletLondon) { Shadow = true, Outline = true });
                    }
                    TextElement cell = cells[used++];
                    cell.Caption = parts[k];
                    cell.Scale = scale;
                    cell.Position = new PointF(x + k * column, y + i * step);
                    cell.Draw();
                }
            }
        }

        string PassText()
        {
            if (!NearMiss.HasLastPass)
            {
                return "";
            }
            NearMissPass p = NearMiss.LastPass;
            return $"  last pass gap {p.Gap:F2} m  rel {p.RelativeSpeed:F1} m/s  "
                + (p.NearMiss ? "~g~near miss~w~" : p.Touched ? "~r~touched~w~" : "too slow");
        }

        /// <summary>GET_PROFILE_SETTING 300 to 310, to find the game's SFX volume.</summary>
        static string ProfileSettings()
        {
            var sb = new StringBuilder();
            for (int id = 300; id <= 310; id++)
            {
                sb.Append(' ').Append(Function.Call<int>(Hash.GET_PROFILE_SETTING, id));
            }
            return sb.ToString();
        }

        static string WheelColumns(VehicleState s, Func<WheelState, string> cell)
        {
            var sb = new StringBuilder();
            foreach (WheelState w in s.Wheels)
            {
                sb.Append('	').Append(cell(w));
            }
            return sb.ToString();
        }

        public void StartLog()
        {
            Directory.CreateDirectory(logDir);
            logPath = Path.Combine(logDir, "telemetry-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", Inv) + ".csv");
            log = new StreamWriter(logPath, false, new UTF8Encoding(false), 1 << 16);
            mark = 0;
            label = "";

            var header = new List<string>
            {
                "game_ms", "frame_s", "mark", "label", "model", "handling", "policy",
                "pos_x", "pos_y", "pos_z", "heading",
                "right_x", "right_y", "right_z", "fwd_x", "fwd_y", "fwd_z", "up_x", "up_y", "up_z",
                "speed", "vel_fwd", "vel_side", "vel_up", "slip_angle", "yaw_rate", "pitch_rate", "roll_rate",
                "native_pitch_rate", "native_roll_rate", "native_yaw_rate", "in_air",
                "steer_in", "throttle_in", "brake_in", "handbrake_in",
                "steer_angle", "throttle", "brake", "gear", "rpm", "turbo_installed", "turbo", "wheel_speed",
                "top_speed_limit", "est_max_speed",
                "slide_angle", "slide_speed_factor", "slide_angle_factor", "slide_multiplier", "nitro_multiplier", "torque_multiplier", "nitro_level", "nitro_firing", "nitro_charges", "nitro_ready", "nitro_ring",
                "yaw_on", "yaw_assist", "yaw_c", "yaw_rollpitch_c", "yaw_damp_rate", "yaw_align_accel", "yaw_rate_world",
                "cs_on", "cs_latch", "cs_counter", "cs_lock", "cs_base_lock", "cs_target", "cs_correction", "cs_front_slip", "cs_slip_cap",
                "da_on", "da_active", "da_class", "da_grip_input", "da_grip_factor", "da_yaw_damp_rate", "da_momentum", "da_momentum_turn",
                "air_on", "air_active", "air_removed_pitch", "air_removed_roll", "air_removed_yaw",
                "mode", "drift_blend", "adaptive_trigger", "sa_active", "sa_pulse", "sa_grip_factor", "gb_front_factor", "edge_trim", "edge_limit", "edge_damp_rate", "edge_fade", "ds_active", "ds_drive_bias_front", "df_factor", "rain_level", "power", "power_boost", "police_bump_fix", "next_gear", "clutch", "manual_gear", "rev_cut", "rev_match", "engine_brake", "gear_top", "nitro_buttons", "nitro_pad", "pad_last", "aim_held", "aim_game", "driveby", "boost_charge", "boost_torque", "boost_pull",
            };
            foreach (string w in VehicleState.WheelNames)
            {
                header.Add("contact_" + w.ToLowerInvariant());
                header.Add("driven_" + w.ToLowerInvariant());
                header.Add("slip_" + w.ToLowerInvariant());
                header.Add("surface_" + w.ToLowerInvariant());
            }
            foreach (var f in HandlingInfo.Fields)
            {
                header.Add("h_" + f.Name);
            }
            log.WriteLine(string.Join(",", header));
        }

        /// <summary>Closes the log; returns its path.</summary>
        public string StopLog()
        {
            log?.Dispose();
            log = null;
            return logPath;
        }

        /// <summary>Starts the next maneuver: adds 1 to the mark column and sets the label column.</summary>
        public void Mark(string label)
        {
            mark++;
            this.label = (label ?? "").Trim();
        }

        public int CurrentMark => mark;
        public string CurrentLabel => label;

        void WriteRow(VehicleState s, SlidePower power, YawAssist yaw, SteeringAssist steering, DriftAssist drift, AirControl air, StabilityAssist stability, DriftSet driftSet, DriftBoost boost, Nitro nitro)
        {
            Vehicle v = s.Vehicle;
            GTA.Math.Vector3 pos = v.Position;
            row.Clear();
            Add(Game.GameTime); Add(Game.LastFrameTime); Add(mark); Add(Csv(label));
            Add(Csv(s.ModelName)); Add(Csv(s.HandlingName)); Add(s.Policy.ToString().ToLowerInvariant());
            Add(pos.X); Add(pos.Y); Add(pos.Z); Add(v.Heading);
            GTA.Math.Vector3 right = v.RightVector, fwd = v.ForwardVector, up = v.UpVector;
            Add(right.X); Add(right.Y); Add(right.Z); Add(fwd.X); Add(fwd.Y); Add(fwd.Z); Add(up.X); Add(up.Y); Add(up.Z);
            Add(s.Speed); Add(s.LocalVelocity.Y); Add(s.LocalVelocity.X); Add(s.LocalVelocity.Z);
            Add(s.SlipAngle); Add(s.YawRate); Add(Deg(s.LocalSpin.X)); Add(Deg(s.LocalSpin.Y));
            Add(Deg(s.NativeSpin.X)); Add(Deg(s.NativeSpin.Y)); Add(Deg(s.NativeSpin.Z)); Add(s.InAir ? 1 : 0);
            Add(s.SteerInput); Add(s.ThrottleInput); Add(s.BrakeInput); Add(s.HandbrakeInput ? 1 : 0);
            Add(s.SteeringAngle); Add(s.Throttle); Add(s.Brake); Add(s.Gear); Add(s.Rpm); Add(s.TurboInstalled ? 1 : 0); Add(s.Turbo); Add(s.WheelSpeed);
            Add(s.TopSpeedLimit); Add(s.EstimatedMaxSpeed);
            SlidePowerResult p = power.Player;
            Add(p.Angle); Add(p.SpeedFactor); Add(p.AngleFactor); Add(p.Multiplier); Add(power.Nitro); Add(power.Total); Add(nitro.Level); Add(nitro.Firing ? 1 : 0);
            Add(nitro.Charges); Add(nitro.Ready); Add(nitro.Ring);
            YawAssistResult y = yaw.Player;
            Add(yaw.On ? 1 : 0); Add(y.State); Add(y.C); Add(y.RollPitchC); Add(y.YawDampRate); Add(y.AlignAccel); Add(s.WorldYawRate);
            SteeringAssistResult c = steering.Player;
            Add(steering.On ? 1 : 0); Add(c.Latched ? 1 : 0); Add(c.Countersteering ? 1 : 0); Add(c.Lock); Add(c.BaseLock); Add(c.Target); Add(c.Correction); Add(c.FrontSlip); Add(c.SlipCap);
            DriftAssistResult d = drift.Player;
            Add(drift.Blend); Add(d.Active ? 1 : 0); Add(d.Active ? d.Class.ToString().ToUpperInvariant() : "");
            Add(d.GripInput); Add(d.GripFactor); Add(d.YawDampRate); Add(d.Momentum); Add(d.MomentumTurn);
            AirControlResult a = air.Player;
            Add(air.On ? 1 : 0); Add(a.Active ? 1 : 0); Add(a.Removed.X); Add(a.Removed.Y); Add(a.Removed.Z);
            StabilityAssistResult sa = stability.Player;
            DriftSetResult ds = driftSet.Player;
            Add(ModeName.ToLowerInvariant()); Add(s.DriftBlend); Add(AdaptiveTrigger); Add(sa.Active ? 1 : 0); Add(sa.Pulse); Add(sa.GripFactor); Add(sa.FrontFactor); Add(sa.EdgeTrim); Add(sa.EdgeLimit); Add(sa.EdgeDampRate); Add(sa.EdgeFade);
            Add(ds.Active ? 1 : 0); Add(ds.DriveBiasFront); Add(ds.DownforceFactor); Add(Function.Call<float>((Hash)0x96695E368AD855F3)); // GET_RAIN_LEVEL
            Add(power.Power); Add(power.Boost); Add(PoliceBumpFix ? 1 : 0); Add(s.NextGear); Add(s.Clutch); Add(ManualGear); Add(RevCut ? 1 : 0); Add(RevMatch ? 1 : 0); Add(EngineBrake); Add(GearTop);
            Add(NitroButtons); Add(NitroPad ? 1 : 0); Add(PadLast ? 1 : 0); Add(AimHeld ? 1 : 0); Add(AimGame ? 1 : 0); Add(DriveBy ? 1 : 0);
            DriftBoostResult db = boost.Player;
            Add(db.Charge); Add(db.Torque); Add(db.Pull);
            foreach (WheelState w in s.Wheels)
            {
                if (w.Exists)
                {
                    Add(w.Contact ? 1 : 0);
                    Add(w.Driven ? 1 : 0);
                    Add(w.SlipAngle);
                    Add(w.Surface);
                }
                else
                {
                    Add(""); Add(""); Add(""); Add("");
                }
            }
            foreach (var f in HandlingInfo.Fields)
            {
                Add(f.Get(s.Handling));
            }
            row.Length--; // trailing comma
            log.WriteLine(row);
        }

        static float Deg(float radians) => radians / MathUtil.Rad;

        void Add(float value) => row.Append(value.ToString("G6", Inv)).Append(',');
        void Add(int value) => row.Append(value.ToString(Inv)).Append(',');
        void Add(string value) => row.Append(value).Append(',');

        static string Csv(string value)
        {
            return value.IndexOfAny(new[] { ',', '"', '\n' }) < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        public void Dispose()
        {
            StopLog();
            gauge.Release();
        }
    }
}
