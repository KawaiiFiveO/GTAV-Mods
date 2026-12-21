// Exhaust flames' drawing and sound. Plan: references/car-aura-plan.md, milestone 4.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>Flame colors, after those of burning metals; or DriftFX's accent color.</summary>
    enum BackfireColor { Lithium, Sodium, Potassium, Rubidium, Cesium, DriftFX }

    /// <summary>Backfire's settings for one car.</summary>
    sealed class BackfireCarSettings
    {
        public const float MaxOffset = 0.5f;

        /// <summary>Where flames start, m behind the car's exhaust points; negative for in front of them.</summary>
        public float FlameOffset;
        /// <summary>Exhaust points close together share one flame.</summary>
        public bool MergeFlames;

        public static BackfireCarSettings Read(IniFile ini, string section, string prefix, BackfireCarSettings fallback)
        {
            return new BackfireCarSettings
            {
                FlameOffset = MathUtil.Clamp(ini.GetValue(section, prefix + "FlameOffset", fallback?.FlameOffset ?? 0f), -MaxOffset, MaxOffset),
                MergeFlames = ini.GetValue(section, prefix + "MergeFlames", fallback?.MergeFlames ?? false),
            };
        }
    }

    /// <summary>
    /// Draws backfire's flames, nitro's drawn flame, and their sparks, as textured triangles from driftfx.ytd, and plays
    /// backfire's sounds. Shares DriftFx's triangle limit.
    /// </summary>
    sealed class BackfireFx
    {
        const string Dict = "driftfx";
        static readonly string[] Textures = { "backfire", "backfire_core", "backfire_spark", "nitro_flame" };
        /// <summary>Jet atlases' cells across and down, and size in pixels, as in build_backfire_textures.py; and the spark's size.</summary>
        const int Columns = 2, CellRows = 8;
        const float AtlasSize = 1024f, SparkSize = 256f;
        /// <summary>Most exhausts with a flame, for the triangles of cars with many pipes.</summary>
        const int MaxExhausts = 4;
        /// <summary>Farthest apart that exhaust points share a flame, with MergeFlames, m: over twin tips' distance, and under that of pipes at both sides.</summary>
        const float MergeDistance = 0.3f;
        /// <summary>How far a jet's base is moved toward a camera behind it, m, so the pipe's rim doesn't cover it.</summary>
        const float RimDepth = 0.04f;
        /// <summary>A spark's length per m/s, and its least and most; and its cell's height, m, of which the streak is a tenth.</summary>
        const float SparkStretch = 0.016f, SparkShort = 0.027f, SparkLong = 0.133f, SparkHeight = 0.137f;
        /// <summary>Flames' light: m behind the pipes and over them.</summary>
        const float LightBack = 0.45f, LightUp = 0.05f;
        /// <summary>How long to wait for driftfx.ytd to load before taking the textures as missing.</summary>
        const int MissingAfterMs = 5000;

        /// <summary>Each BackfireColor but DriftFX: the flame, its hot middle, and its sparks as they cool.</summary>
        static readonly Color[] Flames = { Rgb(0xFF3C18), Rgb(0xFFB010), Rgb(0xB878FF), Rgb(0xD82C90), Rgb(0x4A66FF) };
        static readonly Color[] Hots = { Rgb(0xFFF4DC), Rgb(0xFFFCDC), Rgb(0xFBF2FF), Rgb(0xFFEAF4), Rgb(0xEAF2FF) };
        static readonly Color[][] FlameSparks =
        {
            new[] { Rgb(0xFFF4B0), Rgb(0xFFB030), Rgb(0xFF5018) },
            new[] { Rgb(0xFFFBD0), Rgb(0xFFD840), Rgb(0xFF9A10) },
            new[] { Rgb(0xF8ECFF), Rgb(0xD8A8FF), Rgb(0xA860F0) },
            new[] { Rgb(0xFFE0F0), Rgb(0xFF70B8), Rgb(0xC02080) },
            new[] { Rgb(0xE4EEFF), Rgb(0x80A0FF), Rgb(0x3C50E8) },
        };
        static readonly Color[] NitroSparks = { Color.FromArgb(0xF4, 0xC8, 0xFF), Color.FromArgb(0xD0, 0x60, 0xFF), Color.FromArgb(0x90, 0x38, 0xF0) };

        static readonly Color NitroLightColor = Rgb(0xB878FF);

        readonly ScriptAudio audio;
        readonly BackfireMotion motion = new BackfireMotion(new Random());
        readonly List<Vector3> exhausts = new List<Vector3>();
        readonly Color[] driftFxSparks = { Hots[0], Color.White, Color.White };
        readonly InputArgument[] args = new InputArgument[24];
        IntPtr dictName = Marshal.StringToHGlobalAnsi(Dict), jetName = Marshal.StringToHGlobalAnsi(Textures[0]), coreName = Marshal.StringToHGlobalAnsi(Textures[1]),
            sparkName = Marshal.StringToHGlobalAnsi(Textures[2]), nitroName = Marshal.StringToHGlobalAnsi(Textures[3]);
        bool requested, checkedTextures, missing;
        int requestTime, carHandle, popsCar;
        Vector3 camera;
        /// <summary>The car this frame; flames to draw this frame; and smoke drawn over them.</summary>
        FxCar frame;
        bool ready, covered;
        /// <summary>Under the exhaust drawn.</summary>
        FxRoad road;

        public BackfireColor ColorChoice = BackfireColor.Sodium;
        /// <summary>DriftFX's color, for ColorChoice.</summary>
        public Color DriftFxColor = Color.White;
        public float Volume = 0.2f;
        /// <summary>Opacity of flames seen through DriftFX's smoke, 0 to 1.</summary>
        public float ThroughSmoke = 0.3f;
        public BackfireTone Tone = BackfireTone.Bright;
        /// <summary>Time from a sound's start to its flame, s: sound waits in a queue before it's heard.</summary>
        public float FlameDelay = 0.08f;
        /// <summary>Light of the flames on the road and the car: range, m, and intensity; 0 for none.</summary>
        public float LightRange = 3f, LightIntensity = 1f;
        /// <summary>A lighter replay car's share of the intensity.</summary>
        public float LightShare = 1f;
        /// <summary>Each car's settings; a replay car's are the player's.</summary>
        readonly PerHandling<BackfireCarSettings> cars;
        BackfireCarSettings carSettings = new BackfireCarSettings();

        /// <summary>For the readout: the last frame's triangles, the car's exhausts, and the camera inside its box, where no flames are drawn.</summary>
        public int Triangles { get; private set; }
        public int Exhausts => exhausts.Count;
        public bool Inside { get; private set; }
        /// <summary>For the readout: the lowest exhaust and the lowest part of the jets' far halves over the road, m, when last drawn.</summary>
        public float PipeHeight { get; private set; }
        public float LowestJet { get; private set; }

        public BackfireFx(ScriptAudio audio)
        {
            this.audio = audio;
            cars = new PerHandling<BackfireCarSettings>("Backfire", BackfireCarSettings.Read);
        }

        /// <summary>A replay car's: flames only, with the texture dictionary owned by the player's.</summary>
        public BackfireFx(BackfireFx player)
        {
            cars = player.cars;
        }

        /// <summary>The car's settings, by its handling's name, to read or change; null when it has none.</summary>
        public BackfireCarSettings SettingsOf(Vehicle car, out string handlingName)
        {
            HandlingData handling = car.HandlingData;
            handlingName = handling.IsValid ? HandlingInfo.Name(car, handling) : null;
            return handlingName == null ? null : cars.For(handlingName);
        }

        bool Player => audio != null;

        /// <summary>The textures were looked for and are missing.</summary>
        public bool Missing => missing;

        public void Load(IniFile ini)
        {
            ColorChoice = Enum.TryParse(ini.GetValue("Backfire", "Color", "Sodium").Trim(), true, out BackfireColor color) && Enum.IsDefined(typeof(BackfireColor), color)
                ? color : BackfireColor.Sodium;
            ThroughSmoke = CarShots.Clamp(ini.GetValue("Backfire", "ThroughSmoke", 0.3f), 0f, 1f);
            Tone = Enum.TryParse(ini.GetValue("Backfire", "Tone", "Bright").Trim(), true, out BackfireTone tone) && Enum.IsDefined(typeof(BackfireTone), tone) ? tone : BackfireTone.Bright;
            Volume = CarShots.Clamp(ini.GetValue("Backfire", "Volume", 0.2f), 0f, 1f);
            FlameDelay = CarShots.Clamp(ini.GetValue("Backfire", "FlameDelay", 0.08f), 0f, 0.5f);
            LightRange = CarShots.Clamp(ini.GetValue("Backfire", "LightRange", 3f), 0.1f, 50f);
            LightIntensity = CarShots.Clamp(ini.GetValue("Backfire", "LightIntensity", 1f), 0f, 100f);
            cars.Load(ini);
            // Finds the car's settings again.
            carHandle = 0;
        }

        /// <summary>Loads every sound, so the first of each plays on time.</summary>
        public void LoadSounds()
        {
            foreach (string name in BackfireShot.SoundNames())
            {
                audio.Load(name);
            }
        }

        /// <summary>
        /// Turns the game's own exhaust pops off on car, and back on for the car before; null for no car.
        /// </summary>
        public void HideGamePops(Vehicle car)
        {
            int handle = car != null && car.Exists() ? car.Handle : 0;
            if (handle == popsCar)
            {
                return;
            }
            if (popsCar != 0 && Function.Call<bool>(Hash.DOES_ENTITY_EXIST, popsCar))
            {
                Function.Call(Hash.ENABLE_VEHICLE_EXHAUST_POPS, popsCar, true);
            }
            popsCar = handle;
            if (handle != 0)
            {
                Function.Call(Hash.ENABLE_VEHICLE_EXHAUST_POPS, handle, false);
            }
        }

        /// <summary>Lights a shot's flames, and for the player's, plays its sound, which they wait for.</summary>
        public void Fire(BackfireShot shot)
        {
            if (Player)
            {
                audio.Play(audio.Load(shot.SoundName(Tone)), false, Volume * shot.Level);
            }
            motion.Fire(shot, Player ? FlameDelay : 0f);
        }

        /// <summary>
        /// Moves the flames for this frame; car can be null. nitro shows nitro's drawn flame. Call before the car's DriftFX,
        /// which draws them behind the smoke in front of them, by DrawBehind; then Finish draws the rest.
        /// </summary>
        public void Update(Vehicle car, bool nitro, float dt)
        {
            Triangles = 0;
            Inside = ready = covered = false;
            bool hasCar = car != null && car.Exists();
            if (!hasCar || car.Handle != carHandle)
            {
                motion.Clear();
                exhausts.Clear();
                carHandle = hasCar ? car.Handle : 0;
                carSettings = (hasCar ? SettingsOf(car, out _) : null) ?? new BackfireCarSettings();
            }
            if (!hasCar)
            {
                return;
            }
            car.Model.GetDimensions(out Vector3 min, out Vector3 max);
            camera = Function.Call<Vector3>(Hash.GET_FINAL_RENDERED_CAM_COORD);
            Vector3 local = car.GetPositionOffset(camera);
            Inside = local.X > min.X && local.X < max.X && local.Y > min.Y && local.Y < max.Y && local.Z > min.Z && local.Z < max.Z;
            if (!motion.Busy && !nitro)
            {
                return;
            }
            FindExhausts(car);
            bool drawable = LoadTextures();
            frame = new FxCar { Position = car.Position, Right = car.RightVector, Forward = car.ForwardVector, Up = car.UpVector, Velocity = car.Velocity };
            motion.Update(dt, frame, exhausts, nitro && drawable);
            ready = drawable && !Inside;
            if (drawable && exhausts.Count > 0 && LightIntensity > 0f)
            {
                Light(motion.FlashLight(), ColorChoice == BackfireColor.DriftFX ? DriftFxColor : Flames[(int)ColorChoice]);
                Light(motion.NitroLight(), NitroLightColor);
            }
        }

        /// <summary>A light behind the middle of the pipes, as triangles give none; brightness is 0 to 1.</summary>
        void Light(float brightness, Color color)
        {
            if (brightness <= 0f)
            {
                return;
            }
            Vector3 at = Vector3.Zero;
            foreach (Vector3 exhaust in exhausts)
            {
                at += exhaust;
            }
            at = at / exhausts.Count - frame.Forward * LightBack + frame.Up * LightUp;
            Function.Call(Hash.DRAW_LIGHT_WITH_RANGE, at.X, at.Y, at.Z, (int)color.R, (int)color.G, (int)color.B, LightRange, LightIntensity * LightShare * brightness);
        }

        /// <summary>
        /// Called with the depth of each of the smoke's puffs, far to near, before it's drawn: draws the flames before the
        /// first that covers them.
        /// </summary>
        public void DrawBehind(float puffDepth, Vector3 forward)
        {
            if (!ready || covered || exhausts.Count == 0)
            {
                return;
            }
            float depth = float.MaxValue;
            foreach (Vector3 exhaust in exhausts)
            {
                depth = Math.Min(depth, Vector3.Dot(exhaust - camera, forward));
            }
            if (BackfireMotion.Covers(puffDepth, depth))
            {
                covered = true;
                DrawJets(1f);
            }
        }

        /// <summary>
        /// Draws the flames not yet drawn, or those under smoke again, faintly, and the sparks. Call after the car's DriftFX and
        /// before the auras, which fit in the triangles left.
        /// </summary>
        public void Finish()
        {
            if (!ready)
            {
                return;
            }
            // Smoke leaves room for them next frame, as for the auras.
            DriftFx.AuraWants(motion.Triangles(exhausts.Count, covered && ThroughSmoke > 0f));
            if (!covered || ThroughSmoke > 0f)
            {
                DrawJets(covered ? ThroughSmoke : 1f);
            }
            DrawSparks();
            ready = false;
        }

        void FindExhausts(Vehicle car)
        {
            exhausts.Clear();
            foreach (string name in NitroFx.Exhausts)
            {
                EntityBone bone = car.Bones[name];
                if (bone.IsValid)
                {
                    exhausts.Add(bone.Position - car.ForwardVector * carSettings.FlameOffset);
                }
            }
            if (carSettings.MergeFlames)
            {
                BackfireMotion.Merge(exhausts, MergeDistance);
            }
            if (exhausts.Count > MaxExhausts)
            {
                exhausts.RemoveRange(MaxExhausts, exhausts.Count - MaxExhausts);
            }
        }

        void DrawJets(float alpha)
        {
            bool metal = ColorChoice != BackfireColor.DriftFX;
            Color jet = metal ? Flames[(int)ColorChoice] : DriftFxColor, hot = metal ? Hots[(int)ColorChoice] : Hots[0];
            BackfireMotion.SortFarFirst(exhausts, camera);
            PipeHeight = LowestJet = float.MaxValue;
            foreach (Vector3 exhaust in exhausts)
            {
                MeasureRoad(exhaust);
                Vector3 toCamera = camera - exhaust;
                toCamera.Normalize();
                JetCurve curve = BackfireMotion.Curve(-frame.Forward, toCamera, frame.Up);
                foreach (BackfireFlame f in motion.Flames)
                {
                    if (!f.Lit)
                    {
                        continue;
                    }
                    int cell = BackfireMotion.Cell(f);
                    float length = BackfireMotion.Length(f), width = BackfireMotion.Width(f), start = BackfireMotion.Start(f);
                    Jet(jetName, cell, jet, alpha, exhaust, curve, start, length, width);
                    Jet(coreName, cell, hot, alpha, exhaust, curve, start, length, width);
                }
                if (motion.Nitro > 0f)
                {
                    Jet(nitroName, motion.NitroCell, Color.White, alpha, exhaust, curve, 0f, BackfireMotion.NitroLength * motion.Nitro, BackfireMotion.NitroWidth * (0.5f + 0.5f * motion.Nitro));
                }
            }
        }

        /// <summary>Over the smoke, which they fly out of.</summary>
        void DrawSparks()
        {
            driftFxSparks[1] = driftFxSparks[2] = DriftFxColor;
            Color[] colors = ColorChoice == BackfireColor.DriftFX ? driftFxSparks : FlameSparks[(int)ColorChoice];
            foreach (BackfireSpark s in motion.Sparks)
            {
                Spark(s, frame.Velocity, s.Nitro ? NitroSparks : colors);
            }
        }

        /// <summary>
        /// A jet's cell, from start, in cell widths, on a curve from an exhaust: in sections, each row turned about the jet to
        /// face the camera, leveling off over the road.
        /// </summary>
        void Jet(IntPtr texture, int cell, Color color, float alpha, Vector3 exhaust, JetCurve curve, float start, float length, float width)
        {
            // Half a texel in from the cell's edges.
            float u0 = (float)(cell % Columns) / Columns + 0.5f / AtlasSize, wide = 1f / Columns - 1f / AtlasSize;
            float v0 = (float)(cell / Columns) / CellRows + 0.5f / AtlasSize, v1 = v0 + 1f / CellRows - 1f / AtlasSize;
            const int sections = BackfireMotion.Sections;
            Vector3 lastLeft = Vector3.Zero, lastRight = Vector3.Zero;
            for (int i = 0; i <= sections; i++)
            {
                float share = (1f - start) * i / sections;
                if (!BackfireMotion.Row(curve, exhaust, share, length, width, camera, road, out Vector3 left, out Vector3 right))
                {
                    return;
                }
                if (i == 0)
                {
                    left = BackfireMotion.Closer(left, camera, RimDepth * curve.Behind);
                    right = BackfireMotion.Closer(right, camera, RimDepth * curve.Behind);
                }
                else if (road.Known && share >= 0.5f)
                {
                    Vector3 middle = (left + right) * 0.5f;
                    LowestJet = Math.Min(LowestJet, middle.Z - road.At(middle) - BackfireMotion.Visible * Math.Abs(left.Z - middle.Z));
                }
                if (i > 0)
                {
                    float from = start + (1f - start) * (i - 1) / sections, to = start + share;
                    Face(texture, color, alpha, lastLeft, left, lastRight, right, u0 + wide * from, v0, u0 + wide * to, v1);
                }
                lastLeft = left;
                lastRight = right;
            }
        }

        void MeasureRoad(Vector3 exhaust)
        {
            Vector3 back = -frame.Forward;
            road = FxRoad.Under(exhaust, back, Replay.Ground(exhaust), Replay.Ground(exhaust + back * FxRoad.Reach));
            if (road.Known)
            {
                PipeHeight = Math.Min(PipeHeight, exhaust.Z - road.Near);
            }
        }

        /// <summary>A spark as a streak along its travel past the car, cooling through colors.</summary>
        void Spark(BackfireSpark s, Vector3 carVelocity, Color[] colors)
        {
            Vector3 along = s.Velocity - carVelocity;
            float speed = along.Length();
            Vector3 across = Vector3.Cross(camera - s.Position, along);
            if (speed < 1e-3f || across.LengthSquared() < 1e-6f)
            {
                return;
            }
            across.Normalize();
            float age = s.Age / s.Life, length = CarShots.Clamp(speed * SparkStretch, SparkShort, SparkLong) * s.Size;
            float place = age * (colors.Length - 1);
            int i = Math.Min(colors.Length - 2, (int)place);
            Vector3 x = along * (length / 2f / speed), y = across * (SparkHeight * s.Size * (1f - 0.6f * age) / 2f), at = s.Position;
            const float low = 0.5f / SparkSize, high = 1f - low;
            Face(sparkName, Mix(colors[i], colors[i + 1], place - i), BackfireMotion.Fade(s), at - x + y, at + x + y, at - x - y, at + x - y, low, low, high, high);
        }

        static Color Rgb(int rgb) => Color.FromArgb(rgb >> 16 & 255, rgb >> 8 & 255, rgb & 255);

        static Color Mix(Color a, Color b, float share)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * share), (int)(a.G + (b.G - a.G) * share), (int)(a.B + (b.B - a.B) * share));
        }

        /// <summary>A textured rectangle, as two triangles counterclockwise from its front.</summary>
        void Face(IntPtr texture, Color color, float alpha, Vector3 topLeft, Vector3 topRight, Vector3 bottomLeft, Vector3 bottomRight, float u0, float v0, float u1, float v1)
        {
            int a = (int)(alpha * 255f + 0.5f);
            Triangle(texture, color, a, topLeft, u0, v0, bottomRight, u1, v1, topRight, u1, v0);
            Triangle(texture, color, a, topLeft, u0, v0, bottomLeft, u0, v1, bottomRight, u1, v1);
        }

        void Triangle(IntPtr texture, Color color, int alpha, Vector3 a, float ua, float va, Vector3 b, float ub, float vb, Vector3 c, float uc, float vc)
        {
            if (!DriftFx.TakeTriangle())
            {
                return;
            }
            Set(0, a);
            Set(3, b);
            Set(6, c);
            args[9] = (int)color.R;
            args[10] = (int)color.G;
            args[11] = (int)color.B;
            args[12] = alpha;
            args[13] = dictName;
            args[14] = texture;
            Set(15, new Vector3(ua, va, 0f));
            Set(18, new Vector3(ub, vb, 0f));
            Set(21, new Vector3(uc, vc, 0f));
            Function.Call(Hash.DRAW_TEXTURED_POLY, args);
            Triangles++;
        }

        void Set(int i, Vector3 v)
        {
            args[i] = v.X;
            args[i + 1] = v.Y;
            args[i + 2] = v.Z;
        }

        /// <summary>True once driftfx.ytd is loaded with the flames' textures; notifies once when they're missing.</summary>
        bool LoadTextures()
        {
            if (!requested)
            {
                // Its own request, so the game doesn't unload the textures while they're drawn.
                requested = true;
                requestTime = Game.GameTime;
                Function.Call(Hash.REQUEST_STREAMED_TEXTURE_DICT, Dict, false);
            }
            if (!Function.Call<bool>(Hash.HAS_STREAMED_TEXTURE_DICT_LOADED, Dict))
            {
                Function.Call(Hash.REQUEST_STREAMED_TEXTURE_DICT, Dict, false);
                if (!missing && Game.GameTime - requestTime > MissingAfterMs)
                {
                    SetMissing("exhaust flame textures not found. Install driftfx.ytd.");
                }
                return false;
            }
            if (!checkedTextures)
            {
                checkedTextures = true;
                missing = false;
                foreach (string name in Textures)
                {
                    // A missing texture reads as 4 by 4.
                    if (Function.Call<Vector3>(Hash.GET_TEXTURE_RESOLUTION, Dict, name).X <= 4f)
                    {
                        SetMissing("driftfx.ytd has no " + name + " texture. Install the current one.");
                        break;
                    }
                }
            }
            return !missing;
        }

        void SetMissing(string message)
        {
            missing = true;
            if (Player)
            {
                GameApi.Notify("~b~DriftPhysicsV~w~: " + message);
            }
        }

        /// <summary>Looks for the textures again, and can notify again.</summary>
        public void Retry()
        {
            checkedTextures = missing = false;
            requestTime = Game.GameTime;
        }

        public void Dispose()
        {
            if (Player)
            {
                HideGamePops(null);
                if (requested)
                {
                    Function.Call(Hash.SET_STREAMED_TEXTURE_DICT_AS_NO_LONGER_NEEDED, Dict);
                }
            }
            foreach (IntPtr name in new[] { dictName, jetName, coreName, sparkName, nitroName })
            {
                Marshal.FreeHGlobal(name);
            }
            dictName = jetName = coreName = sparkName = nitroName = IntPtr.Zero;
        }
    }
}
