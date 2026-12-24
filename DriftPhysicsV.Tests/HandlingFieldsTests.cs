using System;
using GTA.Math;
using Xunit;

namespace DriftPhysics.Tests
{
    public class HandlingFieldsTests
    {
        static HandlingFields.Block Car()
        {
            using (var h = new FakeHandling())
            {
                return new HandlingFields.Block(h.Bytes);
            }
        }

        [Fact]
        public void EveryFieldReadsBackWhatWasWritten()
        {
            foreach (HandlingFields.Field field in HandlingFields.All.Values)
            {
                HandlingFields.Block block = Car();
                HandlingFields.Values values = HandlingFields.Read(block);
                object value = field.Kind == HandlingFields.Kind.Float ? 0.4f
                    : field.Kind == HandlingFields.Kind.Vector ? new Vector3(0.1f, 0.2f, 0.3f) : (object)5;
                values[field.Name] = value;
                field.Write(block, values);
                object read = field.Read(block);
                bool same = value is float f ? Math.Abs(f - (float)read) < 1e-5f : value.Equals(read);
                Assert.True(same, $"{field.Name}: {value} reads back as {read}");
            }
        }

        [Fact]
        public void WritingAFieldLeavesTheOthersAsTheyWere()
        {
            foreach (HandlingFields.Field field in HandlingFields.All.Values)
            {
                HandlingFields.Block block = Car();
                HandlingFields.Values before = HandlingFields.Read(block), values = new HandlingFields.Values(before);
                values[field.Name] = field.Kind == HandlingFields.Kind.Float ? 0.4f
                    : field.Kind == HandlingFields.Kind.Vector ? new Vector3(0.1f, 0.2f, 0.3f) : (object)5;
                field.Write(block, values);
                foreach (var after in HandlingFields.Read(block))
                {
                    Assert.True(after.Key == field.Name || after.Value.Equals(before[after.Key]), $"{field.Name} changed {after.Key} from {before[after.Key]} to {after.Value}");
                }
            }
        }

        [Fact]
        public void DerivedFieldsFollow()
        {
            HandlingFields.Block block = Car();
            HandlingFields.Values values = HandlingFields.Read(block);
            values["fSteeringLock"] = 45f;
            values["fTractionCurveMax"] = 3f;
            values["fTractionCurveMin"] = 2.5f;
            foreach (string name in new[] { "fSteeringLock", "fTractionCurveMax", "fTractionCurveMin" })
            {
                HandlingFields.All[name].Write(block, values);
            }
            Assert.Equal(1f, block.GetF(0x80) * block.GetF(0x84), 5);
            Assert.Equal(1f, block.GetF(0x88) * block.GetF(0x8C), 5);
            Assert.Equal(2f, block.GetF(0x94), 4);
        }

        [Theory]
        [InlineData(0f, 0f, 1f)]
        [InlineData(1f, 1f, 0f)]
        [InlineData(0.25f, 0.5f, 1.5f)]
        public void DriveBiasIsStoredPerAxle(float bias, float front, float rear)
        {
            HandlingFields.Block block = Car();
            HandlingFields.Values values = HandlingFields.Read(block);
            values["fDriveBiasFront"] = bias;
            HandlingFields.All["fDriveBiasFront"].Write(block, values);
            Assert.Equal(front, block.GetF(0x48));
            Assert.Equal(rear, block.GetF(0x4C));
        }

        [Theory]
        [InlineData("en-US")]
        [InlineData("de-DE")]
        public void ParsesEachKindInAnyCulture(string culture)
        {
            Culture.Run(culture, () =>
            {
                Assert.Equal(1.5f, Parse("fMass", " 1.5 "));
                Assert.Equal(6, Parse("nInitialDriveGears", "6"));
                Assert.Equal(0x440010, Parse("strModelFlags", "440010"));
                Assert.Equal(unchecked((int)0x80000000), Parse("strHandlingFlags", "80000000"));
                Assert.Equal(new Vector3(1.2f, -0.5f, 1.3f), Parse("vecInertiaMultiplier", "1.2, -0.5, 1.3"));
            });
        }

        [Theory]
        [InlineData("fMass", "heavy")]
        [InlineData("nInitialDriveGears", "5.5")]
        [InlineData("strModelFlags", "0x44")]
        [InlineData("vecInertiaMultiplier", "1, 2")]
        [InlineData("vecInertiaMultiplier", "1, 2, wide")]
        public void RejectsUnreadableValues(string name, string text)
        {
            Assert.False(HandlingFields.TryParse(HandlingFields.All[name], text, out _));
        }

        static object Parse(string name, string text)
        {
            Assert.True(HandlingFields.TryParse(HandlingFields.All[name], text, out object value), $"{name} = {text}");
            return value;
        }
    }
}
