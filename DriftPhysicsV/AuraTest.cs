// Car aura's render test, milestone 1, in the Debug submenu. Plan: references/car-aura-plan.md.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;

namespace DriftPhysics
{
    enum AuraTestShape { Off, Tongues, Curtains }

    enum AuraDepthWriting { Default, On, Off }

    /// <summary>
    /// A still aura around the car, from aura_test in driftfx.ytd, to find how see-through triangles draw: core pass, depth
    /// writing, paint lights, and alpha. Not saved.
    /// </summary>
    sealed class AuraTest
    {
        const string Dict = "driftfx";
        const Hash SetDepthWriting = (Hash)0xC5C8F970D4EDFF71;

        /// <summary>Wisps around the car, and how far outside its box their ring is, m.</summary>
        const int Tongues = 24, Curtains = 10;
        const float RingMin = 0.1f, RingMax = 0.3f;
        /// <summary>Wisp sizes, m: a tongue's width, and its height over the car's; a curtain's width and height over the car's.</summary>
        const float TongueWidth = 0.5f, TongueHeight = 2f, CurtainWidth = 1.4f, CurtainHeight = 3f;
        /// <summary>How fast the wisps' heights breathe, Hz, and by how much.</summary>
        const float TongueHz = 2.5f, CurtainHz = 0.5f, Breath = 0.12f;
        /// <summary>Paint lights' distance outside the car's sides, m.</summary>
        const float LightOut = 0.6f;

        static readonly Color Purple = Color.FromArgb(0xB8, 0x78, 0xFF);

        public AuraTestShape Shape;
        public bool Core = true;
        public AuraDepthWriting DepthWriting;
        /// <summary>Paint lights, 0 to 4.</summary>
        public int Lights;
        public float Alpha = 1f;

        float lightRange, lightIntensity;

        struct Wisp
        {
            public float X, Y, Height, Phase;
            public bool Mirror;
            public float Distance;
        }

        readonly List<Wisp> wisps = new List<Wisp>();
        int wispCar;
        AuraTestShape wispShape;

        readonly InputArgument[] args = new InputArgument[24];
        IntPtr dictName = Marshal.StringToHGlobalAnsi(Dict), fillName = Marshal.StringToHGlobalAnsi("aura_test"), coreName = Marshal.StringToHGlobalAnsi("aura_test_core");
        bool requested, checkedTexture, missing;
        int triangles;

        readonly Stopwatch clock = Stopwatch.StartNew();
        double windowStart, scriptTime;
        int windowFrames;
        float fps, scriptMs;
        readonly TextElement text = new TextElement("", new PointF(500f, 30f), 0.32f, Color.White, GTA.UI.Font.ChaletLondon) { Shadow = true, Outline = true };

        public void Load(IniFile ini)
        {
            lightRange = CarShots.Clamp(ini.GetValue("Debug", "TestAuraLightRange", 4f), 0.1f, 50f);
            lightIntensity = CarShots.Clamp(ini.GetValue("Debug", "TestAuraLightIntensity", 2f), 0f, 100f);
        }

        /// <summary>Draws the test aura on the car each frame while on; car can be null. Call after the other effects draw.</summary>
        public void Update(Vehicle car)
        {
            if (Shape == AuraTestShape.Off || car == null || !car.Exists())
            {
                return;
            }
            double start = clock.Elapsed.TotalSeconds;
            if (!requested)
            {
                // Its own request, so the game doesn't unload the textures while they're drawn.
                requested = true;
                Function.Call(Hash.REQUEST_STREAMED_TEXTURE_DICT, Dict, false);
            }
            if (!Function.Call<bool>(Hash.HAS_STREAMED_TEXTURE_DICT_LOADED, Dict))
            {
                Function.Call(Hash.REQUEST_STREAMED_TEXTURE_DICT, Dict, false);
                return;
            }
            if (!checkedTexture)
            {
                // A missing texture reads as 4 by 4.
                checkedTexture = true;
                missing = Function.Call<Vector3>(Hash.GET_TEXTURE_RESOLUTION, Dict, "aura_test").X <= 4f;
                if (missing)
                {
                    GameApi.Notify("~b~DriftPhysicsV~w~: aura_test isn't in driftfx.ytd. Install the test build.");
                }
            }
            if (missing)
            {
                return;
            }

            car.Model.GetDimensions(out Vector3 min, out Vector3 max);
            if (car.Handle != wispCar || Shape != wispShape)
            {
                PlaceWisps(car.Handle, min, max);
            }
            DrawLights(car, min, max);
            DrawWisps(car, min, max);
            Measure(start);
            text.Caption = $"aura test   {fps:F0} FPS   script {scriptMs:F2} ms   {triangles} triangles";
            text.Draw();
        }

        /// <summary>Wisps at random places on a ring around the car's box, with random heights, the same each time for a car.</summary>
        void PlaceWisps(int handle, Vector3 min, Vector3 max)
        {
            wispCar = handle;
            wispShape = Shape;
            wisps.Clear();
            var random = new Random(1);
            int count = Shape == AuraTestShape.Tongues ? Tongues : Curtains;
            float width = max.X - min.X, length = max.Y - min.Y;
            for (int i = 0; i < count; i++)
            {
                // Evenly around the box's outline, with a random shift, then pushed out.
                float t = (i + (float)random.NextDouble() * 0.8f) / count * 2f * (width + length);
                float x, y;
                if (t < width)
                {
                    x = min.X + t;
                    y = max.Y;
                }
                else if (t < width + length)
                {
                    x = max.X;
                    y = max.Y - (t - width);
                }
                else if (t < 2f * width + length)
                {
                    x = max.X - (t - width - length);
                    y = min.Y;
                }
                else
                {
                    x = min.X;
                    y = min.Y + (t - 2f * width - length);
                }
                float push = RingMin + (RingMax - RingMin) * (float)random.NextDouble();
                var away = new Vector2(x - (min.X + max.X) / 2f, y - (min.Y + max.Y) / 2f);
                away.Normalize();
                wisps.Add(new Wisp
                {
                    X = x + away.X * push,
                    Y = y + away.Y * push,
                    Height = 0.7f + 0.3f * (float)random.NextDouble(),
                    Phase = (float)(random.NextDouble() * 2.0 * Math.PI),
                    Mirror = random.Next(2) == 0,
                });
            }
        }

        void DrawLights(Vehicle car, Vector3 min, Vector3 max)
        {
            if (Lights <= 0)
            {
                return;
            }
            float midY = (min.Y + max.Y) / 2f, midZ = (min.Z + max.Z) / 2f;
            // Order of use: sides, then the roof, then front and rear in place of the roof.
            var places = Lights == 1 ? new[] { new Vector3(0f, midY, max.Z + LightOut) }
                : Lights == 2 ? new[] { new Vector3(min.X - LightOut, midY, midZ), new Vector3(max.X + LightOut, midY, midZ) }
                : Lights == 3 ? new[] { new Vector3(min.X - LightOut, midY, midZ), new Vector3(max.X + LightOut, midY, midZ), new Vector3(0f, midY, max.Z + LightOut) }
                : new[] { new Vector3(min.X - LightOut, midY, midZ), new Vector3(max.X + LightOut, midY, midZ), new Vector3(0f, max.Y + LightOut, midZ), new Vector3(0f, min.Y - LightOut, midZ) };
            foreach (Vector3 place in places)
            {
                Vector3 at = car.GetOffsetPosition(place);
                Function.Call(Hash.DRAW_LIGHT_WITH_RANGE, at.X, at.Y, at.Z, (int)Purple.R, (int)Purple.G, (int)Purple.B, lightRange, lightIntensity);
            }
        }

        void DrawWisps(Vehicle car, Vector3 min, Vector3 max)
        {
            Vector3 camera = Function.Call<Vector3>(Hash.GET_FINAL_RENDERED_CAM_COORD);
            Vector3 position = car.Position, right = car.RightVector, forward = car.ForwardVector, up = car.UpVector;
            bool tongues = Shape == AuraTestShape.Tongues;
            float carHeight = max.Z - min.Z, width = tongues ? TongueWidth : CurtainWidth;
            float tall = (tongues ? TongueHeight : CurtainHeight) * carHeight, hz = tongues ? TongueHz : CurtainHz;
            float time = Game.GameTime / 1000f;

            for (int i = 0; i < wisps.Count; i++)
            {
                Wisp w = wisps[i];
                w.Distance = (position + right * w.X + forward * w.Y - camera).Length();
                wisps[i] = w;
            }
            wisps.Sort((a, b) => b.Distance.CompareTo(a.Distance));

            if (DepthWriting != AuraDepthWriting.Default)
            {
                Function.Call(SetDepthWriting, DepthWriting == AuraDepthWriting.On);
            }
            triangles = 0;
            int alpha = (int)(Alpha * 255f + 0.5f);
            // The cell, half a texel in from its edges.
            float u0 = (tongues ? 0f : 0.5f) + 0.001f, u1 = u0 + 0.498f;
            foreach (Wisp w in wisps)
            {
                Vector3 bottom = position + right * w.X + forward * w.Y + up * min.Z;
                // Turned about the car's up axis to face the camera.
                Vector3 across = Vector3.Cross(up, camera - bottom);
                if (across.LengthSquared() < 1e-6f)
                {
                    continue;
                }
                across.Normalize();
                across *= width / 2f;
                float height = tall * w.Height * (1f + Breath * (float)Math.Sin(2.0 * Math.PI * hz * time + w.Phase));
                Vector3 top = bottom + up * height;
                float left = w.Mirror ? u1 : u0, rightU = w.Mirror ? u0 : u1;
                Face(fillName, Purple, alpha, top - across, top + across, bottom - across, bottom + across, left, rightU);
                if (Core)
                {
                    Face(coreName, Color.White, alpha, top - across, top + across, bottom - across, bottom + across, left, rightU);
                }
            }
        }

        /// <summary>A textured rectangle, as two triangles counterclockwise from its front.</summary>
        void Face(IntPtr texture, Color color, int alpha, Vector3 topLeft, Vector3 topRight, Vector3 bottomLeft, Vector3 bottomRight, float u0, float u1)
        {
            const float v0 = 0.001f, v1 = 0.999f;
            Triangle(texture, color, alpha, topLeft, u0, v0, bottomRight, u1, v1, topRight, u1, v0);
            Triangle(texture, color, alpha, topLeft, u0, v0, bottomLeft, u0, v1, bottomRight, u1, v1);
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
            triangles++;
        }

        void Set(int i, Vector3 v)
        {
            args[i] = v.X;
            args[i + 1] = v.Y;
            args[i + 2] = v.Z;
        }

        /// <summary>Frame rate, and the test's time per frame, averaged over half a second.</summary>
        void Measure(double start)
        {
            double now = clock.Elapsed.TotalSeconds;
            scriptTime += now - start;
            windowFrames++;
            if (now - windowStart >= 0.5)
            {
                fps = (float)(windowFrames / (now - windowStart));
                scriptMs = (float)(scriptTime / windowFrames * 1000.0);
                windowStart = now;
                windowFrames = 0;
                scriptTime = 0.0;
            }
        }

        /// <summary>Turns the test off, and looks for aura_test again when it's next on.</summary>
        public void Stop()
        {
            Shape = AuraTestShape.Off;
            checkedTexture = false;
        }

        public void Dispose()
        {
            if (requested)
            {
                Function.Call(Hash.SET_STREAMED_TEXTURE_DICT_AS_NO_LONGER_NEEDED, Dict);
            }
            foreach (IntPtr name in new[] { dictName, fillName, coreName })
            {
                Marshal.FreeHGlobal(name);
            }
            dictName = fillName = coreName = IntPtr.Zero;
        }
    }
}
