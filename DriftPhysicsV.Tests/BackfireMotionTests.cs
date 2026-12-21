using System;
using System.Collections.Generic;
using System.Linq;
using DriftPhysics;
using GTA.Math;
using Xunit;

namespace DriftPhysics.Tests
{
    public class BackfireMotionTests
    {
        const float Dt = 1f / 60f;
        static readonly List<Vector3> Pipes = new List<Vector3> { new Vector3(-0.5f, -2f, 0.3f), new Vector3(0.5f, -2f, 0.3f) };

        static FxCar Car(float speed = 0f)
        {
            return new FxCar { Right = new Vector3(1f, 0f, 0f), Forward = new Vector3(0f, 1f, 0f), Up = new Vector3(0f, 0f, 1f), Velocity = new Vector3(0f, speed, 0f) };
        }

        static BackfireShot Burst => new BackfireShot { Kind = BackfireKind.Burst, Number = 3, Level = 0.8f };

        [Theory]
        [InlineData(Dt)]
        [InlineData(0.1f)]
        public void EachBangLightsOneFlameAfterTheDelay(float dt)
        {
            const float Delay = 0.08f;
            var m = new BackfireMotion(new Random(1));
            m.Fire(Burst, Delay);
            var lit = new Dictionary<BackfireFlame, float>();
            for (float t = dt; t < 1f; t += dt)
            {
                m.Update(dt, Car(), Pipes, false);
                foreach (BackfireFlame f in m.Flames.Where(f => f.Lit && !lit.ContainsKey(f)))
                {
                    lit[f] = t;
                    Assert.Equal(0, BackfireMotion.Frame(f));
                }
            }
            float[] times = lit.Values.OrderBy(t => t).ToArray();
            Assert.Equal(Burst.Hits.Length, times.Length);
            for (int i = 0; i < times.Length; i++)
            {
                Assert.InRange(times[i] - Delay - Burst.Hits[i], -1e-3f, dt + 1e-3f);
            }
            Assert.Empty(m.Flames);
        }

        [Fact]
        public void EveryFramesJetStartsInItsCellsFirstHalf()
        {
            var m = new BackfireMotion(new Random(1));
            m.Fire(Burst, 0f);
            var frames = new HashSet<int>();
            for (int i = 0; i < 60; i++)
            {
                m.Update(Dt / 2f, Car(), Pipes, false);
                foreach (BackfireFlame f in m.Flames.Where(f => f.Lit))
                {
                    frames.Add(BackfireMotion.Frame(f));
                    Assert.InRange(BackfireMotion.Start(f), 0f, 0.5f);
                }
            }
            Assert.Equal(BackfireMotion.Frames, frames.Count);
        }

        [Fact]
        public void EverythingEnds()
        {
            var m = new BackfireMotion(new Random(1));
            m.Fire(Burst, 0f);
            for (int i = 0; i < 30; i++)
            {
                m.Update(Dt, Car(), Pipes, true);
            }
            Assert.Equal(1f, m.Nitro);
            for (int i = 0; i < 60; i++)
            {
                m.Update(Dt, Car(), Pipes, false);
            }
            Assert.False(m.Busy);
        }

        [Fact]
        public void PausingStopsEverything()
        {
            var m = new BackfireMotion(new Random(1));
            m.Fire(Burst, 0f);
            m.Update(Dt, Car(20f), Pipes, false);
            Vector3[] before = m.Sparks.Select(s => s.Position).ToArray();
            int flames = m.Flames.Count;
            for (int i = 0; i < 100; i++)
            {
                m.Update(0f, Car(20f), Pipes, false);
            }
            Assert.NotEmpty(before);
            Assert.Equal(before, m.Sparks.Select(s => s.Position));
            Assert.Equal(flames, m.Flames.Count);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(60f)]
        public void SparksFallBehindTheCar(float speed)
        {
            var m = new BackfireMotion(new Random(1));
            m.Fire(Burst, 0f);
            float travel = 0f;
            for (int i = 0; i < 6; i++)
            {
                m.Update(Dt, Car(speed), Pipes.Select(p => p + new Vector3(0f, travel, 0f)).ToList(), false);
                travel += speed * Dt;
            }
            Assert.NotEmpty(m.Sparks);
            Assert.All(m.Sparks, s => Assert.True(s.Position.Y < Pipes[0].Y + travel, $"{s.Position.Y} at {travel} m"));
        }

        [Fact]
        public void SparksStayWithinTheirLimit()
        {
            var m = new BackfireMotion(new Random(1));
            for (int i = 0; i < 120; i++)
            {
                m.Fire(Burst, 0f);
                m.Update(Dt, Car(), Pipes, true);
                Assert.True(m.Sparks.Count <= BackfireMotion.MaxSparks);
            }
            Assert.Equal(BackfireMotion.MaxSparks, m.Sparks.Count);
        }

        [Fact]
        public void CarsWithNoExhaustThrowNothing()
        {
            var m = new BackfireMotion(new Random(1));
            m.Fire(Burst, 0f);
            m.Update(Dt, Car(), new List<Vector3>(), true);
            Assert.Empty(m.Sparks);
            Assert.Equal(0f, m.Nitro);
        }

        [Fact]
        public void CellsStayInTheAtlas()
        {
            var m = new BackfireMotion(new Random(1));
            for (int i = 0; i < 300; i++)
            {
                m.Fire(Burst, 0f);
                m.Update(Dt, Car(), Pipes, true);
                Assert.All(m.Flames.Where(f => f.Lit), f => Assert.InRange(BackfireMotion.Cell(f), 0, BackfireMotion.Variants * BackfireMotion.Frames - 1));
                Assert.InRange(m.NitroCell, 0, BackfireMotion.NitroFrames - 1);
            }
        }

        /// <summary>A camera at this angle, deg, from the jet's line, up from it, or to the side when turned 90.</summary>
        static Vector3 CameraAt(double angle, double turned = 0.0)
        {
            double a = angle * Math.PI / 180.0, r = turned * Math.PI / 180.0;
            return new Vector3((float)(Math.Sin(a) * Math.Sin(r)), (float)-Math.Cos(a), (float)(Math.Sin(a) * Math.Cos(r)));
        }

        static double Angle(Vector3 a, Vector3 b) => Math.Acos(Math.Max(-1.0, Math.Min(1.0, Vector3.Dot(a, b)))) * 180.0 / Math.PI;

        static readonly Vector3 Back = new Vector3(0f, -1f, 0f), Up = new Vector3(0f, 0f, 1f);

        static Vector3 Tip(Vector3 toCamera) => BackfireMotion.Curve(Back, toCamera, Up).At(1f, out _);

        [Fact]
        public void JetsCurveAwayFromACameraBehindOnly()
        {
            foreach (double turned in new[] { 0.0, 45.0, 90.0, 270.0 })
            {
                for (double angle = 0.0; angle <= 180.0; angle += 5.0)
                {
                    Vector3 toCamera = CameraAt(angle, turned), tip = Vector3.Normalize(Tip(toCamera));
                    JetCurve curve = BackfireMotion.Curve(Back, toCamera, Up);
                    curve.At(1f, out Vector3 along);
                    string at = $"{angle} deg, turned {turned}";
                    Assert.True(Angle(along, Back) <= BackfireMotion.CurveMost + 0.1, at);
                    Assert.True(Angle(tip, toCamera) >= angle - 0.1, at);
                    Assert.InRange(curve.Behind, 0f, 1f);
                    if (angle >= BackfireMotion.CurveNone)
                    {
                        Assert.Equal(0f, curve.Turn);
                        Assert.Equal(0f, curve.Behind);
                    }
                }
            }
        }

        [Fact]
        public void CurvesLeaveThePipeStraightAndKeepTheirLength()
        {
            JetCurve curve = BackfireMotion.Curve(Back, Back, Up);
            Assert.Equal(Vector3.Zero, curve.At(0f, out Vector3 along));
            Assert.True(Angle(along, Back) < 0.1);
            Vector3 last = Vector3.Zero;
            float length = 0f;
            double turn = 0.0;
            for (int i = 1; i <= 100; i++)
            {
                Vector3 point = curve.At(i / 100f, out along);
                length += (point - last).Length();
                Assert.True(Angle(along, Back) > turn, $"{i} cm");
                turn = Angle(along, Back);
                last = point;
            }
            Assert.Equal(1f, length, 2);
            Assert.Equal(BackfireMotion.CurveMost, turn, 0);
            Assert.True(last.Z < 0f);
        }

        [Fact]
        public void CurvesDoNotJumpAsTheCameraMoves()
        {
            // Around the pipe's line from 10 deg above it, as the chase camera swings, and over it from the side.
            Vector3 last = Tip(CameraAt(10.0, -90.0));
            for (double turned = -89.0; turned <= 90.0; turned += 1.0)
            {
                Vector3 tip = Tip(CameraAt(10.0, turned));
                Assert.True((tip - last).Length() < 0.02f, $"turned {turned}");
                last = tip;
            }
            last = Tip(CameraAt(0.0));
            for (double angle = 0.5; angle <= 90.0; angle += 0.5)
            {
                Vector3 tip = Tip(CameraAt(angle, 90.0));
                Assert.True((tip - last).Length() < 0.04f, $"{angle} deg");
                last = tip;
            }
        }

        [Fact]
        public void CloserStaysInPlaceOnTheScreen()
        {
            var camera = new Vector3(3f, -7f, 2f);
            Vector3 near = BackfireMotion.Closer(Pipes[0], camera, 0.08f);
            Assert.Equal(0.08f, (near - Pipes[0]).Length(), 3);
            Assert.True(Angle(Vector3.Normalize(near - camera), Vector3.Normalize(Pipes[0] - camera)) < 0.1);
            // Never past a camera at the pipe.
            Vector3 close = Pipes[0] + new Vector3(0f, -0.05f, 0f);
            Assert.True(Vector3.Dot(close - BackfireMotion.Closer(Pipes[0], close, 0.08f), close - Pipes[0]) > 0f);
            Assert.Equal(Pipes[0], BackfireMotion.Closer(Pipes[0], Pipes[0], 0.08f));
        }

        [Theory]
        [InlineData(-8f)]
        [InlineData(8f)]
        public void TheFarExhaustIsDrawnFirstFromEitherSide(float side)
        {
            var pipes = new List<Vector3>(Pipes);
            BackfireMotion.SortFarFirst(pipes, new Vector3(side, -4f, 1f));
            Assert.Equal(side < 0f ? Pipes[1] : Pipes[0], pipes[0]);
        }

        [Fact]
        public void OnlySmokeWellInFrontCoversFlames()
        {
            Assert.False(BackfireMotion.Covers(7f, 6f));
            Assert.False(BackfireMotion.Covers(6f - BackfireMotion.SmokeClear / 2f, 6f));
            Assert.True(BackfireMotion.Covers(6f - BackfireMotion.SmokeClear - 0.1f, 6f));
        }

        [Fact]
        public void DrawingThroughSmokeCountsJetsTwiceAndSparksOnce()
        {
            var m = new BackfireMotion(new Random(1));
            m.Fire(Burst, 0f);
            m.Update(Dt, Car(), Pipes, false);
            int once = m.Triangles(Pipes.Count, false);
            Assert.True(m.Sparks.Count > 0 && once > 2 * m.Sparks.Count);
            Assert.Equal(2 * once - 2 * m.Sparks.Count, m.Triangles(Pipes.Count, true));
        }

        [Fact]
        public void NoJetsFarHalfGoesUnderTheRoadFromAnyCamera()
        {
            foreach (float slope in new[] { -0.15f, 0f, 0.15f })
            {
                foreach (float height in new[] { 0.1f, 0.15f, 0.27f, 0.6f })
                {
                    var exhaust = new Vector3(0f, 0f, height);
                    var road = new FxRoad { From = exhaust, Back = Back, Near = 0f, Far = slope };
                    for (double angle = 0.0; angle <= 90.0; angle += 5.0)
                    {
                        for (double turned = -90.0; turned <= 90.0; turned += 15.0)
                        {
                            Vector3 toCamera = CameraAt(angle, turned), camera = exhaust + toCamera * 5f;
                            JetCurve curve = BackfireMotion.Curve(Back, toCamera, Up);
                            for (int i = BackfireMotion.Sections / 2; i <= BackfireMotion.Sections; i++)
                            {
                                if (BackfireMotion.Row(curve, exhaust, (float)i / BackfireMotion.Sections, BackfireMotion.NitroLength, BackfireMotion.NitroWidth, camera, road, out Vector3 left, out Vector3 right))
                                {
                                    Vector3 middle = (left + right) * 0.5f;
                                    float low = middle.Z - road.At(middle) - BackfireMotion.Visible * Math.Abs(left.Z - middle.Z);
                                    Assert.True(low > 0f, $"{low} m, pipe {height} m, slope {slope}, camera {angle} deg, turned {turned}, row {i}");
                                }
                            }
                        }
                    }
                }
            }
        }

        [Fact]
        public void JetsFromAPipeCloseToTheGroundDoNotBendSharply()
        {
            // As over a sidewalk behind the car, level or rising from the road.
            foreach (float rise in new[] { 0f, 0.15f })
            {
                foreach (float height in new[] { 0.05f, 0.09f, 0.15f, 0.27f })
                {
                    var exhaust = new Vector3(0f, 0f, height);
                    var road = new FxRoad { From = exhaust, Back = Back, Near = 0f, Far = rise };
                    for (double angle = 10.0; angle <= 90.0; angle += 10.0)
                    {
                        for (double turned = 0.0; turned <= 90.0; turned += 15.0)
                        {
                            Vector3 toCamera = CameraAt(angle, turned), last = exhaust, way = Back;
                            JetCurve curve = BackfireMotion.Curve(Back, toCamera, Up);
                            for (int i = 1; i <= BackfireMotion.Sections; i++)
                            {
                                BackfireMotion.Row(curve, exhaust, (float)i / BackfireMotion.Sections, BackfireMotion.NitroLength, BackfireMotion.NitroWidth, exhaust + toCamera * 5f, road, out Vector3 left, out Vector3 right);
                                Vector3 middle = (left + right) * 0.5f, next = Vector3.Normalize(middle - last);
                                Assert.True(Angle(way, next) < 20.0, $"{Angle(way, next)} deg, pipe {height} m, rise {rise}, camera {angle} deg, turned {turned}, row {i}");
                                last = middle;
                                way = next;
                            }
                        }
                    }
                }
            }
        }

        [Theory]
        [InlineData(0.9f)]
        [InlineData(-3f)]
        [InlineData(float.NaN)]
        public void WallsAndDropsBehindTheCarAreNotRoad(float far)
        {
            var exhaust = new Vector3(0f, 0f, 0.2f);
            foreach (float slope in new[] { -0.3f, 0f, 0.3f })
            {
                Vector3 back = Vector3.Normalize(new Vector3(0f, -1f, slope));
                FxRoad road = FxRoad.Under(exhaust, back, 0f, far + slope);
                Assert.True(road.Known);
                Assert.Equal(back.Z, road.Far, 3);
            }
        }

        [Fact]
        public void CurbsAndHillsBehindTheCarAreRoad()
        {
            var exhaust = new Vector3(0f, 0f, 0.2f);
            Assert.Equal(0.18f, FxRoad.Under(exhaust, Back, 0f, 0.18f).Far);
            Vector3 up = Vector3.Normalize(new Vector3(0f, -1f, 0.35f));
            Assert.Equal(0.36f, FxRoad.Under(exhaust, up, 0f, 0.36f).Far);
            // Ground found over the pipe, as under a low roof.
            Assert.False(FxRoad.Under(exhaust, Back, 1.5f, 1.5f).Known);
        }

        [Fact]
        public void HighJetsKeepTheirCurveAndUnknownRoadsChangeNothing()
        {
            var exhaust = new Vector3(0f, 0f, 1.5f);
            JetCurve curve = BackfireMotion.Curve(Back, Back, Up);
            Vector3 camera = exhaust + CameraAt(15.0) * 5f, tip = exhaust + curve.At(1f, out _);
            foreach (float height in new[] { 0f, float.NaN })
            {
                var road = new FxRoad { From = exhaust, Back = Back, Near = height, Far = height };
                Assert.True(BackfireMotion.Row(curve, exhaust, 1f, 1f, 0.3f, camera, road, out Vector3 left, out Vector3 right));
                Assert.True(((left + right) * 0.5f - tip).Length() < 1e-3f, $"road {height}");
            }
        }

        [Fact]
        public void LightFlashesWithEachBangAndEnds()
        {
            var m = new BackfireMotion(new Random(1));
            Assert.Equal(0f, m.FlashLight());
            m.Fire(Burst, 0f);
            int flashes = 0;
            float last = 0f;
            for (float t = 0f; t < 1f; t += Dt)
            {
                m.Update(Dt, Car(), Pipes, false);
                float light = m.FlashLight();
                Assert.InRange(light, 0f, Burst.Level);
                flashes += light > last ? 1 : 0;
                last = light;
            }
            Assert.Equal(Burst.Hits.Length, flashes);
            Assert.Equal(0f, last);
            Assert.Equal(0f, m.NitroLight());
        }

        [Fact]
        public void NitroLightFollowsItsFlameAndFlickersALittle()
        {
            var m = new BackfireMotion(new Random(1));
            float least = 1f, most = 0f;
            for (float t = 0f; t < 2f; t += Dt)
            {
                m.Update(Dt, Car(), Pipes, true);
                Assert.InRange(m.NitroLight(), m.Nitro * (1f - BackfireMotion.NitroFlicker) - 1e-4f, m.Nitro + 1e-4f);
                if (m.Nitro >= 1f)
                {
                    least = Math.Min(least, m.NitroLight());
                    most = Math.Max(most, m.NitroLight());
                }
            }
            Assert.True(most > least);
            for (float t = 0f; t < 0.5f; t += Dt)
            {
                m.Update(Dt, Car(), Pipes, false);
            }
            Assert.Equal(0f, m.NitroLight());
        }

        [Fact]
        public void MergeJoinsTwinTipsAndKeepsPipesApart()
        {
            const float Distance = 0.3f;
            // Twin tips at both sides, 10 cm apart, in any order.
            var pipes = new List<Vector3> { new Vector3(-0.55f, -2f, 0.3f), new Vector3(0.45f, -2f, 0.3f), new Vector3(-0.45f, -2f, 0.3f), new Vector3(0.55f, -2f, 0.3f) };
            BackfireMotion.Merge(pipes, Distance);
            Assert.Equal(new[] { -0.5, 0.5 }, pipes.Select(p => Math.Round(p.X, 3)).OrderBy(x => x));
            BackfireMotion.Merge(pipes, Distance);
            Assert.Equal(2, pipes.Count);
            var none = new List<Vector3>();
            BackfireMotion.Merge(none, Distance);
            Assert.Empty(none);
        }
    }
}
