using GTA;
using Xunit;

namespace DriftPhysics.Tests
{
    public class RuleSettingsTests
    {
        const string Text = "[Rules]\nClasses = Sports, muscle, Spaceships\nStrength = 0.25\nfSteeringLock = 40.0\nfHandBrakeForce =\n"
            + "[Rules.Sports]\nfSteeringLock = 0.5\n[Rules.FWD]\nfSteeringLock = 1.5\n";

        [Theory]
        [InlineData("en-US")]
        [InlineData("pt-BR")]
        public void TargetIsBaseTimesClassTimesDrivetrain(string culture)
        {
            Culture.Run(culture, () => IniFileTests.WithIni(Text, ini =>
            {
                RuleSettings rules = RuleSettings.Read(ini);
                Assert.Equal(0.25f, rules.Strength);
                Assert.Equal(40f, rules.Target("fSteeringLock", VehicleClass.Muscle, "RWD"));
                Assert.Equal(40f, rules.Target("fSteeringLock", null, "RWD"));
                Assert.Equal(20f, rules.Target("fSteeringLock", VehicleClass.Sports, "RWD"));
                Assert.Equal(30f, rules.Target("fSteeringLock", VehicleClass.Sports, "FWD"));
            }));
        }

        [Fact]
        public void EmptyTargetLeavesItsFieldOutAndUnknownClassesAreSkipped()
        {
            IniFileTests.WithIni(Text, ini =>
            {
                RuleSettings rules = RuleSettings.Read(ini);
                Assert.False(rules.Targets.ContainsKey("fHandBrakeForce"));
                Assert.True(rules.Targets.ContainsKey("fBrakeBiasFront"));
                Assert.Equal(new[] { VehicleClass.Muscle, VehicleClass.Sports }, new System.Collections.Generic.SortedSet<VehicleClass>(rules.Classes));
            });
        }

        [Fact]
        public void EveryTargetIsAHandlingFieldOrARatio()
        {
            IniFileTests.WithIni("", ini =>
            {
                foreach (string key in RuleSettings.Read(ini).Targets.Keys)
                {
                    Assert.True(key == RuleSettings.GripFalloff || key == RuleSettings.YawInertia || HandlingFields.All.ContainsKey(key), key);
                }
            });
        }

        [Theory]
        [InlineData(0f, "RWD")]
        [InlineData(0.2f, "AWD")]
        [InlineData(0.5f, "AWD")]
        [InlineData(0.8f, "AWD")]
        [InlineData(1f, "FWD")]
        public void DrivetrainFollowsTheDriveBias(float driveBiasFront, string expected)
        {
            Assert.Equal(expected, RuleSettings.Drivetrain(driveBiasFront));
        }
    }
}
