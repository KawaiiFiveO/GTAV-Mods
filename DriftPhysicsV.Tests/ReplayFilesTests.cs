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

        [Theory]
        [InlineData(int.MinValue)]
        [InlineData(-1)]
        public void LoadRejectsNegativeFrameCount(int count)
        {
            Assert.Throws<InvalidDataException>(() => LoadChanged(CountAt, BitConverter.GetBytes(count)));
        }

        [Theory]
        [InlineData(4)]
        [InlineData(int.MaxValue)]
        public void LoadOfFewerFramesThanCountedThrowsEndOfStream(int count)
        {
            Assert.Throws<EndOfStreamException>(() => LoadChanged(CountAt, BitConverter.GetBytes(count)));
        }

        [Fact]
        public void LoadRejectsDamagedNameLength()
        {
            // 7 bits a byte, low first: five bytes are too long for a length, and four give 268 million characters.
            foreach (byte[] length in new[] { new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF }, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0x07 }, new byte[] { 0xFF, 0xFF, 0xFF, 0x7F } })
            {
                Exception e = Record.Exception(() => LoadChanged(NameAt, length));
                Assert.True(e is IOException || e is InvalidDataException, $"{BitConverter.ToString(length)}: {e?.GetType().Name ?? "no exception"}");
            }
        }

        [Fact]
        public void LoadsVersion1WithoutGears()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File(ReplayFiles.Save(dir.Path, "run", Take(3), null) + ".dpvreplay");
                byte[] bytes = File.ReadAllBytes(path);
                // Header without a look, then frames with the gear in their last byte.
                const int header = 17;
                int frame = (bytes.Length - header) / 3;
                var old = new List<byte>(new ArraySegment<byte>(bytes, 0, header));
                for (int i = 0; i < 3; i++)
                {
                    old.AddRange(new ArraySegment<byte>(bytes, header + i * frame, frame - 1));
                }
                byte[] changed = old.ToArray();
                BitConverter.GetBytes(1).CopyTo(changed, 4);
                File.WriteAllBytes(path, changed);

                List<ReplayFrame> loaded = ReplayFiles.Load(path, out _);
                Assert.Equal(new[] { -1, -1, -1 }, loaded.ConvertAll(f => (int)f.Gear));
                Assert.Equal(Take(3).ConvertAll(f => f.Position), loaded.ConvertAll(f => f.Position));
            }
        }

        [Theory]
        [InlineData("nul")]
        [InlineData("AUX")]
        [InlineData("com1")]
        [InlineData("LPT9.run")]
        [InlineData("con .run")]
        [InlineData("COM¹")]
        [InlineData("conin$")]
        public void ReservedNameIsDateAndTime(string name)
        {
            using (var dir = new TempDir())
            {
                Assert.Matches(@"^\d{4}-\d\d-\d\d \d\d-\d\d-\d\d$", ReplayFiles.Save(dir.Path, name, Take(2), null));
            }
        }

        [Fact]
        public void NamesThatStartWithReservedOnesAreKept()
        {
            using (var dir = new TempDir())
            {
                foreach (string name in new[] { "console", "nul 2", "com10", "auxiliary run" })
                {
                    Assert.Equal(name, ReplayFiles.Save(dir.Path, name, Take(2), null));
                    Assert.True(File.Exists(dir.File(name + ".dpvreplay")), name);
                }
            }
        }

        /// <summary>Places in a file: the frame count, after the tag and version; and the look's name, after its model.</summary>
        const int CountAt = 8, NameAt = 21;

        /// <summary>Loads a file of three frames, with bytes in place of its own from at.</summary>
        static void LoadChanged(int at, byte[] bytes)
        {
            using (var dir = new TempDir())
            {
                string path = dir.File(ReplayFiles.Save(dir.Path, "run", Take(3), Look("Futo")) + ".dpvreplay");
                byte[] file = File.ReadAllBytes(path);
                bytes.CopyTo(file, at);
                File.WriteAllBytes(path, file);
                ReplayFiles.Load(path, out _);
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
