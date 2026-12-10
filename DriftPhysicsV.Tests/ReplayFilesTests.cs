using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using GTA.Math;
using Xunit;

namespace DriftPhysics.Tests
{
    public class ReplayFilesTests
    {
        [Fact]
        public void SavesAndLoadsEveryField()
        {
            using (var dir = new TempDir())
            {
                List<ReplayFrame> take = Take(3);
                string name = ReplayFiles.Save(dir.Path, "run", take, Look("Futo"));
                List<ReplayFrame> loaded = ReplayFiles.Load(dir.File(name + ".dpvreplay"), out VehicleLook look);

                Assert.Equal("Futo", look.Name);
                Assert.Equal(1234, look.Model);
                Assert.Equal(take.Count, loaded.Count);
                for (int i = 0; i < take.Count; i++)
                {
                    ReplayFrame a = take[i], b = loaded[i];
                    Assert.Equal(a.Time, b.Time);
                    Assert.Equal(a.Position, b.Position);
                    Assert.Equal(a.Velocity, b.Velocity);
                    Assert.Equal(a.Rotation, b.Rotation);
                    Assert.Equal(a.Spin, b.Spin);
                    Assert.Equal(new[] { a.Steer, a.Throttle, a.Brake, a.SteerAngle, a.NitroLevel }, new[] { b.Steer, b.Throttle, b.Brake, b.SteerAngle, b.NitroLevel });
                    Assert.Equal(a.Handbrake, b.Handbrake);
                    Assert.Equal(a.Nitro, b.Nitro);
                    Assert.Equal(a.Gear, b.Gear);
                }
            }
        }

        [Fact]
        public void SavesWithoutLook()
        {
            using (var dir = new TempDir())
            {
                string name = ReplayFiles.Save(dir.Path, "run", Take(2), null);
                ReplayFiles.Load(dir.File(name + ".dpvreplay"), out VehicleLook look);
                Assert.Null(look);
            }
        }

        [Fact]
        public void CleansAndNumbersNames()
        {
            using (var dir = new TempDir())
            {
                Assert.Equal("ab c", ReplayFiles.Save(dir.Path, "a/b: c.", Take(2), null));
                Assert.Equal("ab c 2", ReplayFiles.Save(dir.Path, "ab c", Take(2), null));
                Assert.Equal("ab c 3", ReplayFiles.Save(dir.Path, "ab c", Take(2), null));
            }
        }

        [Fact]
        public void EmptyNameIsDateAndTime()
        {
            using (var dir = new TempDir())
            {
                string name = ReplayFiles.Save(dir.Path, " .. ", Take(2), null);
                Assert.Matches(@"^\d{4}-\d\d-\d\d \d\d-\d\d-\d\d$", name);
            }
        }

        [Theory]
        [InlineData("th-TH")]
        [InlineData("ar-SA")]
        [InlineData("fa-IR")]
        public void DefaultNameIsGregorianInAnyCulture(string culture)
        {
            Culture.Run(culture, () => Assert.StartsWith(DateTime.Now.Year + "-", ReplayFiles.DefaultName()));
        }

        [Fact]
        public void ListsNewestFirstAndSkipsUnreadable()
        {
            using (var dir = new TempDir())
            {
                ReplayFiles.Save(dir.Path, "old", Take(2), Look("Futo"));
                ReplayFiles.Save(dir.Path, "new", Take(5), null);
                File.WriteAllBytes(dir.File("junk.dpvreplay"), new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
                File.SetLastWriteTimeUtc(dir.File("old.dpvreplay"), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
                File.SetLastWriteTimeUtc(dir.File("new.dpvreplay"), new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));

                List<ReplayFileInfo> list = ReplayFiles.List(dir.Path);

                Assert.Equal(new[] { "new", "old" }, list.ConvertAll(f => f.Name));
                Assert.Equal(0.4f, list[0].Length, 4);
                Assert.Equal("", list[0].Car);
                Assert.Equal("Futo", list[1].Car);
            }
        }

        [Fact]
        public void ListOfMissingFolderIsEmpty()
        {
            Assert.Empty(ReplayFiles.List(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
        }

        [Fact]
        public void LoadRejectsOtherFiles()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File("junk.dpvreplay");
                File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
                Assert.Throws<InvalidDataException>(() => ReplayFiles.Load(path, out _));
            }
        }

        [Fact]
        public void LoadRejectsNewerVersion()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File(ReplayFiles.Save(dir.Path, "run", Take(2), null) + ".dpvreplay");
                byte[] bytes = File.ReadAllBytes(path);
                BitConverter.GetBytes(ReplayFiles.Version + 1).CopyTo(bytes, 4);
                File.WriteAllBytes(path, bytes);
                Assert.Throws<InvalidDataException>(() => ReplayFiles.Load(path, out _));
            }
        }

        [Fact]
        public void LoadRejectsOneFrame()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File(ReplayFiles.Save(dir.Path, "run", Take(1), null) + ".dpvreplay");
                Assert.Throws<InvalidDataException>(() => ReplayFiles.Load(path, out _));
            }
        }

        [Fact]
        public void LoadOfCutFileThrowsEndOfStream()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File(ReplayFiles.Save(dir.Path, "run", Take(3), null) + ".dpvreplay");
                byte[] bytes = File.ReadAllBytes(path);
                Array.Resize(ref bytes, bytes.Length - 10);
                File.WriteAllBytes(path, bytes);
                Assert.Throws<EndOfStreamException>(() => ReplayFiles.Load(path, out _));
            }
        }

        /// <summary>Take of count frames, 0.1 s apart, with a different value in every field.</summary>
        static List<ReplayFrame> Take(int count)
        {
            var take = new List<ReplayFrame>();
            for (int i = 0; i < count; i++)
            {
                float k = i + 1;
                take.Add(new ReplayFrame
                {
                    Time = i * 0.1f,
                    Position = new Vector3(k, k * 2f, k * 3f),
                    Velocity = new Vector3(k * 4f, k * 5f, k * 6f),
                    Rotation = new Quaternion(0.1f * k, 0.2f, 0.3f, 0.9f),
                    Spin = new Vector3(k * 7f, k * 8f, k * 9f),
                    Steer = -0.5f,
                    Throttle = 0.25f * k,
                    Brake = 0.125f,
                    SteerAngle = 30f,
                    NitroLevel = 0.75f,
                    Handbrake = i % 2 == 0,
                    Nitro = i % 2 == 1,
                    Gear = i - 1,
                });
            }
            return take;
        }

        /// <summary>Look with a model and name, and colors set, as VehicleLook.Of gives in the game.</summary>
        static VehicleLook Look(string name)
        {
            var look = new VehicleLook { Model = 1234, Name = name };
            foreach (string field in new[] { "primaryRgb", "secondaryRgb", "smokeRgb" })
            {
                typeof(VehicleLook).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(look, new[] { 10, 20, 30 });
            }
            return look;
        }
    }
}
