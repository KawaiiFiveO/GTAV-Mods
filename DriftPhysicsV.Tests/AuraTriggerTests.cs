using System;
using DriftPhysics;
using GTA.Math;
using Xunit;

namespace DriftPhysics.Tests
{
    public class AuraTriggerTests
    {
        const float Dt = 1f / 60f;

        /// <summary>Runs seconds of one situation; returns the last level.</summary>
        static float Run(AuraTrigger t, float seconds, bool drifting = false, bool firing = false, float speed = 20f, bool near = true, float tail = 0f)
        {
            float level = 0f;
            for (float s = 0f; s < seconds - Dt / 2f; s += Dt)
            {
                level = t.Update(Dt, true, drifting, firing, speed, near, tail);
            }
            return level;
        }

        [Fact]
        public void NitroInADriftStartsACombo()
        {
            var t = new AuraTrigger(new Random(1));
            Run(t, 3.5f, drifting: true);
            Assert.Equal(3.5f / AuraTrigger.FullDrift, Run(t, 0.5f, drifting: true, firing: true), 2);
        }

        [Fact]
        public void LongDriftsGiveAFullCombo()
        {
            var t = new AuraTrigger(new Random(1));
            Run(t, AuraTrigger.FullDrift + 1f, drifting: true);
            Assert.Equal(1f, Run(t, 0.5f, drifting: true, firing: true));
        }

        [Fact]
        public void ShortDriftsGiveTheLeastCombo()
        {
            var t = new AuraTrigger(new Random(1));
            Run(t, 0.3f, drifting: true);
            Assert.Equal(AuraTrigger.ComboLeast, Run(t, 0.5f, drifting: true, firing: true));
        }

        [Fact]
        public void NitroSoonAfterADriftStillCounts()
        {
            var t = new AuraTrigger(new Random(1));
            Run(t, 3f, drifting: true);
            Run(t, t.ComboWindow - 0.5f);
            Assert.True(Run(t, 0.5f, firing: true) > 0f);
        }

        [Fact]
        public void NitroLongAfterADriftDoesNot()
        {
            var t = new AuraTrigger(new Random(1));
            Run(t, 3f, drifting: true);
            Run(t, t.ComboWindow + 0.5f);
            Assert.Equal(0f, Run(t, 0.5f, firing: true));
        }

        [Fact]
        public void ComboHoldsAfterNitroThenEnds()
        {
            var t = new AuraTrigger(new Random(1));
            Run(t, 3f, drifting: true);
            Run(t, 1f, firing: true);
            Assert.True(Run(t, t.ComboHold - 0.2f) > 0f);
            Assert.Equal(0f, Run(t, 0.4f));
        }

        /// <summary>Runs a drift boost of a strength, full for 0.95 s and then fading for 0.75 s; returns its highest level and the time it shows, s.</summary>
        static (float Level, float Time) Boost(AuraTrigger t, float strength, float seconds = 1.7f)
        {
            float most = 0f, shown = 0f;
            for (float s = 0f; s < seconds; s += Dt)
            {
                float level = t.Update(Dt, true, false, false, 20f, true, 0f, boost: strength * Math.Min(1f, (1.7f - s) / 0.75f));
                most = Math.Max(most, level);
                shown += level > 0f ? Dt : 0f;
            }
            return (most, shown);
        }

        [Fact]
        public void DriftBoostShowsWeakerAndShorterForAWeakerBoost()
        {
            var last = (Level: 0f, Time: 0f);
            foreach (float strength in new[] { 0.1f, 0.4f, 0.7f, 1f })
            {
                var now = Boost(new AuraTrigger(new Random(1)), strength);
                Assert.True(now.Level > last.Level && now.Time > last.Time, $"{now} at {strength}, after {last}");
                last = now;
            }
            Assert.Equal(new AuraTrigger(new Random(1)).BoostMost, last.Level, 3);
        }

        [Fact]
        public void DriftBoostFadesAndEndsWithTheBoost()
        {
            var t = new AuraTrigger(new Random(1));
            Boost(t, 1f, 1.4f);
            Assert.InRange(t.BoostLevel, 0.001f, 0.99f * t.BoostMost);
            Assert.Equal(0f, Run(t, Dt));
            // The next one starts over.
            Assert.Equal(t.BoostMost, Boost(t, 1f).Level, 3);
        }

        [Fact]
        public void DriftBoostCanBeTurnedOff()
        {
            Assert.Equal(0f, Boost(new AuraTrigger(new Random(1)) { Boost = false }, 1f).Level);
        }

        [Fact]
        public void ParkedShowsAfterItsWaitAndEndsWhenTheCarMoves()
        {
            var t = new AuraTrigger(new Random(1));
            Assert.Equal(0f, Run(t, t.ParkedWaitMin - 1f, speed: 0f));
            float waited = t.ParkedWaitMin - 1f;
            while (t.Update(Dt, true, false, false, 0f, true, 0f) == 0f)
            {
                waited += Dt;
                Assert.True(waited <= t.ParkedWaitMax + Dt, $"nothing after {waited} s");
            }
            Assert.Equal(0f, Run(t, Dt, speed: 5f));
        }

        [Fact]
        public void ParkedNeedsThePlayerNear()
        {
            var t = new AuraTrigger(new Random(1));
            Assert.Equal(0f, Run(t, t.ParkedWaitMax + 1f, speed: 0f, near: false));
        }

        [Fact]
        public void ParkedComesBackAfterAWhile()
        {
            var t = new AuraTrigger(new Random(1));
            bool shown = false, ended = false, again = false;
            for (float s = 0f; s < 2f * (t.ParkedWaitMax + t.ParkedShowMax) + 1f; s += Dt)
            {
                float level = t.Update(Dt, true, false, false, 0f, true, 0f);
                again |= ended && level > 0f;
                ended |= shown && level == 0f;
                shown |= level > 0f;
            }
            Assert.True(again);
        }

        [Fact]
        public void SwitchedOffTriggersShowNothing()
        {
            var t = new AuraTrigger(new Random(1)) { Combo = false, Parked = false, Tailing = false, Chase = false };
            Run(t, 3f, drifting: true);
            Assert.Equal(0f, Run(t, 0.5f, drifting: true, firing: true, tail: 1f));
            Assert.Equal(0f, t.Update(Dt, true, false, false, 50f, true, 0f, 1f));
            Assert.Equal(0f, Run(t, t.ParkedWaitMax + t.ParkedShowMin, speed: 0f));
        }

        [Fact]
        public void AlwaysShowsFullWithEveryTriggerOff()
        {
            var t = new AuraTrigger(new Random(1)) { Combo = false, Parked = false, Tailing = false, Chase = false, Always = true };
            Assert.Equal(1f, Run(t, 0.5f));
            t.Always = false;
            Assert.Equal(0f, Run(t, 0.5f));
        }

        [Fact]
        public void ReplayCarsFollowAlways()
        {
            var player = new AuraTrigger(new Random(1)) { Always = true };
            var replayCar = new AuraTrigger(new Random(2));
            replayCar.Follow(player);
            Assert.Equal(1f, Run(replayCar, 0.5f));
        }

        [Fact]
        public void ReplayCarsFollowEveryTriggerAndItsSettings()
        {
            var player = new AuraTrigger(new Random(1)) { Combo = false, Parked = false, Tailing = false, Chase = false, Pass = false, Chains = false };
            var replayCar = new AuraTrigger(new Random(2));
            replayCar.Follow(player);
            Assert.False(replayCar.Combo || replayCar.Parked || replayCar.Tailing || replayCar.Chase || replayCar.Pass || replayCar.Chains);
            player = new AuraTrigger(new Random(1)) { ParkedWaitMin = 1f, ParkedWaitMax = 2f, ParkedShowMin = 3f, ParkedShowMax = 4f, ChaseSpeed = 5f, ChaseLeadSpeed = 6f, ChaseGap = 7f, PassSpeed = 8f, PassOtherSpeed = 9f, PassWidth = 10f, PassShow = 11f,
                PassDoubleChance = 0.12f, PassBurst = 13f, PassBreak = 14f };
            replayCar.Follow(player);
            Assert.True(replayCar.Combo && replayCar.Parked && replayCar.Tailing && replayCar.Chase && replayCar.Pass && replayCar.Chains);
            Assert.Equal(new[] { 1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f, 9f, 10f, 11f, 0.12f, 13f, 14f },
                new[] { replayCar.ParkedWaitMin, replayCar.ParkedWaitMax, replayCar.ParkedShowMin, replayCar.ParkedShowMax, replayCar.ChaseSpeed, replayCar.ChaseLeadSpeed, replayCar.ChaseGap,
                    replayCar.PassSpeed, replayCar.PassOtherSpeed, replayCar.PassWidth, replayCar.PassShow, replayCar.PassDoubleChance, replayCar.PassBurst, replayCar.PassBreak });
        }

        static readonly Vector3 Fast = new Vector3(0f, 50f, 0f), Slower = new Vector3(0f, 40f, 0f);

        /// <summary>One search with the car at the origin and one other car at other; returns the level after it.</summary>
        static float Search(AuraTrigger t, Vector3 other, Vector3 otherVelocity, Vector3? ownVelocity = null)
        {
            t.SeePass(1, Vector3.Zero, ownVelocity ?? Fast, other, otherVelocity);
            t.EndPasses();
            return t.Update(Dt, true, false, false, 50f, false, 0f);
        }

        [Fact]
        public void PassingAFastCarShowsABurst()
        {
            var t = new AuraTrigger(new Random(1)) { PassDoubleChance = 0f };
            Assert.Equal(0f, Search(t, new Vector3(3f, 10f, 0f), Slower));
            Assert.Equal(0f, Search(t, new Vector3(3f, 0.5f, 0f), Slower));
            Assert.Equal(0f, Search(t, new Vector3(3f, -0.3f, 0f), Slower));
            Assert.Equal(1f, Search(t, new Vector3(3f, -AuraTrigger.PassClear, 0f), Slower));
            Assert.Equal(1f, Run(t, t.PassShow - 0.2f));
            Assert.Equal(0f, Run(t, 0.3f));
        }

        [Fact]
        public void PassingCanShowTwoBurstsWithAQuickFallBetween()
        {
            var t = new AuraTrigger(new Random(1)) { PassDoubleChance = 1f };
            Search(t, new Vector3(3f, 5f, 0f), Slower);
            Assert.Equal(1f, Search(t, new Vector3(3f, -1f, 0f), Slower));
            Assert.Equal(1f, Run(t, t.PassBurst - 0.1f));
            Assert.False(t.QuickFall);
            Assert.Equal(0f, Run(t, 0.2f));
            Assert.True(t.QuickFall);
            Assert.Equal(1f, Run(t, t.PassBreak));
            Assert.False(t.QuickFall);
            Assert.Equal(1f, Run(t, t.PassBurst - 0.3f));
            Assert.Equal(0f, Run(t, 0.3f));
        }

        [Fact]
        public void PassingBurstsAreSingleOrDoubleAtRandom()
        {
            int doubles = 0;
            var t = new AuraTrigger(new Random(1));
            for (int i = 0; i < 200; i++)
            {
                Search(t, new Vector3(3f, 5f, 0f), Slower);
                Search(t, new Vector3(3f, -1f, 0f), Slower);
                Run(t, t.PassBurst + 0.2f);
                doubles += t.QuickFall ? 1 : 0;
                Run(t, 5f);
            }
            Assert.InRange(doubles, 70, 130);
        }

        [Fact]
        public void SlowOncomingFarAsideOrSlowPassesShowNothing()
        {
            var slowCar = new Vector3(0f, 20f, 0f);
            var oncoming = new Vector3(0f, -40f, 0f);
            var cases = new[]
            {
                (Aside: 3f, Other: slowCar, Own: Fast),
                (Aside: 3f, Other: oncoming, Own: Fast),
                (Aside: 8f, Other: Slower, Own: Fast),
                (Aside: 3f, Other: Slower, Own: new Vector3(0f, 30f, 0f)),
            };
            foreach (var c in cases)
            {
                var t = new AuraTrigger(new Random(1));
                Search(t, new Vector3(c.Aside, 5f, 0f), c.Other, c.Own);
                Assert.Equal(0f, Search(t, new Vector3(c.Aside, -1f, 0f), c.Other, c.Own));
            }
        }

        [Fact]
        public void BeingPassedIsNoPass()
        {
            var t = new AuraTrigger(new Random(1));
            var faster = new Vector3(0f, 55f, 0f);
            // The other car from behind to ahead, wobbling about level on the way.
            foreach (float ahead in new[] { -5f, -2f, -0.3f, 0.2f, -0.1f, 0.4f, 2f, 5f })
            {
                Assert.Equal(0f, Search(t, new Vector3(3f, ahead, 0f), faster));
            }
        }

        [Fact]
        public void WobblesAboutLevelAreNoPass()
        {
            var t = new AuraTrigger(new Random(1));
            foreach (float ahead in new[] { 0.5f, -0.5f, 0.6f, -0.8f, 0.9f, -0.9f })
            {
                Assert.Equal(0f, Search(t, new Vector3(3f, ahead, 0f), Slower));
            }
        }

        [Fact]
        public void FallingBehindASlowerCarIsNoPass()
        {
            // Ahead, then behind, with the other car faster: as if the car's own travel swung around.
            var t = new AuraTrigger(new Random(1));
            Search(t, new Vector3(3f, 5f, 0f), new Vector3(0f, 55f, 0f));
            Assert.Equal(0f, Search(t, new Vector3(3f, -1.5f, 0f), new Vector3(0f, 55f, 0f)));
        }

        [Fact]
        public void PassesNeedTheCarSeenAheadInTheLastSearch()
        {
            var t = new AuraTrigger(new Random(1));
            Search(t, new Vector3(3f, 5f, 0f), Slower);
            t.EndPasses();
            Assert.Equal(0f, Search(t, new Vector3(3f, -1f, 0f), Slower));
        }

        [Fact]
        public void PassingSwitchedOffShowsNothing()
        {
            var t = new AuraTrigger(new Random(1)) { Pass = false };
            Search(t, new Vector3(3f, 5f, 0f), Slower);
            Assert.Equal(0f, Search(t, new Vector3(3f, -1f, 0f), Slower));
        }

        /// <summary>Runs seconds of a chase at level, with the lead pulling away at pull, m/s; returns the last level.</summary>
        static float Chase(AuraTrigger t, float seconds, float level, float pull)
        {
            float result = 0f;
            for (float s = 0f; s < seconds - Dt / 2f; s += Dt)
            {
                result = t.Update(Dt, true, false, false, 40f, false, 0f, level, pull);
            }
            return result;
        }

        [Fact]
        public void PullIsTheLeadsSpeedOverTheCarsAlongItsTravel()
        {
            Assert.Equal(5f, AuraTrigger.PullOf(new Vector3(0f, 40f, 0f), new Vector3(0f, 45f, 0f)), 4);
            Assert.Equal(-5f, AuraTrigger.PullOf(new Vector3(3f, 45f, 2f), new Vector3(0f, 40f, 0f)), 4);
            Assert.Equal(0f, AuraTrigger.PullOf(new Vector3(0f, 40f, 0f), Vector3.Zero));
        }

        [Fact]
        public void ChaseFadesOutAsTheLeadPullsAway()
        {
            var t = new AuraTrigger(new Random(1));
            Assert.Equal(0.8f, Chase(t, 0.5f, 0.8f, 0f), 4);
            Assert.Equal(0.8f, Chase(t, 0.5f, 0.8f, t.ChasePullAway - 0.1f), 4);
            Assert.Equal(0.4f, Chase(t, t.ChaseFade / 2f, 0.8f, t.ChasePullAway + 1f), 1);
            Assert.Equal(0f, Chase(t, t.ChaseFade / 2f + 0.1f, 0.8f, t.ChasePullAway + 1f));
        }

        [Fact]
        public void ChaseComesBackAsTheCarClosesIn()
        {
            var t = new AuraTrigger(new Random(1));
            Chase(t, t.ChaseFade, 1f, 5f);
            Assert.Equal(1f, Chase(t, t.ChaseFade + 0.1f, 1f, -2f));
        }

        [Fact]
        public void ChaseKeepsFadingAfterTheLeadGetsAway()
        {
            var t = new AuraTrigger(new Random(1));
            Chase(t, t.ChaseFade / 2f, 1f, 5f);
            float before = t.ChaseLevel;
            Chase(t, AuraTrigger.TailHold / 2f, 0f, 0f);
            Assert.True(t.ChaseLevel < before);
            Chase(t, AuraTrigger.TailHold, 0f, 0f);
            Assert.Equal(1f, Chase(t, 0.2f, 1f, 0f));
        }

        [Fact]
        public void TailingHoldsAfterTheGapOpens()
        {
            var t = new AuraTrigger(new Random(1));
            Assert.Equal(0.7f, Run(t, 0.5f, tail: 0.7f), 4);
            Assert.Equal(0.7f, Run(t, AuraTrigger.TailHold - 0.2f), 4);
            Assert.Equal(0f, Run(t, 0.4f));
        }

        [Fact]
        public void ChaseNeedsBothCarsFast()
        {
            var t = new AuraTrigger(new Random(1));
            Assert.Equal(0.8f, t.ChaseLevelOf(t.ChaseSpeed, t.ChaseLeadSpeed, 0.8f));
            Assert.Equal(0f, t.ChaseLevelOf(t.ChaseSpeed - 1f, t.ChaseSpeed, 0.8f));
            Assert.Equal(0f, t.ChaseLevelOf(t.ChaseSpeed + 10f, t.ChaseLeadSpeed - 1f, 0.8f));
        }

        [Fact]
        public void ChaseShowsAndHoldsAfterTheGapOpens()
        {
            var t = new AuraTrigger(new Random(1));
            float level = 0f;
            for (float s = 0f; s < 0.5f; s += Dt)
            {
                level = t.Update(Dt, true, false, false, 45f, true, 0f, 0.6f);
            }
            Assert.Equal(0.6f, level, 4);
            Assert.Equal(0.6f, t.Update(AuraTrigger.TailHold - 0.2f, true, false, false, 45f, true, 0f, 0f), 4);
            Assert.Equal(0f, t.Update(0.4f, true, false, false, 45f, true, 0f, 0f));
        }

        [Fact]
        public void LongDriftChainsShowWhenTheChanceComesUp()
        {
            var t = new AuraTrigger(new Random(1)) { Chains = true, ChainChance = 1f };
            // Two drifts with a short break are one chain, long enough.
            Run(t, 2.5f, drifting: true);
            Run(t, t.ChainBreak - 0.3f);
            Run(t, 2.5f, drifting: true);
            Assert.Equal(0f, Run(t, t.ChainBreak - 0.1f));
            Assert.Equal(1f, Run(t, 0.2f));
            Assert.Equal(0f, Run(t, t.ChainShow));
        }

        [Fact]
        public void ShortChainsAndNoChanceShowNothing()
        {
            var t = new AuraTrigger(new Random(1)) { Chains = true, ChainChance = 1f };
            Run(t, t.ChainMin - 1f, drifting: true);
            Assert.Equal(0f, Run(t, t.ChainBreak + 0.5f));
            t.ChainChance = 0f;
            Run(t, t.ChainMin + 1f, drifting: true);
            Assert.Equal(0f, Run(t, t.ChainBreak + 0.5f));
        }

        [Fact]
        public void ChainsAreOnByDefault()
        {
            var t = new AuraTrigger(new Random(1)) { ChainChance = 1f };
            Run(t, t.ChainMin + 1f, drifting: true);
            Assert.Equal(1f, Run(t, t.ChainBreak + 0.5f));
            t.Chains = false;
            Run(t, t.ChainShow + 0.5f);
            Run(t, t.ChainMin + 1f, drifting: true);
            Assert.Equal(0f, Run(t, t.ChainBreak + 0.5f));
        }

        static readonly Vector3 North = new Vector3(0f, 20f, 0f);
        const float HalfWidth = 0.9f, Reach = 4.4f, Gap = 8f;

        [Fact]
        public void TailLevelIsFullCloseAndLeastAtTheGap()
        {
            var lead = new Vector3(0f, 10f, 0f);
            Assert.Equal(1f, AuraTrigger.TailLevelOf(lead - new Vector3(0f, Reach + 1f, 0f), lead, North, HalfWidth, Reach, Gap));
            Assert.Equal(AuraTrigger.TailLeast, AuraTrigger.TailLevelOf(lead - new Vector3(0f, Reach + Gap, 0f), lead, North, HalfWidth, Reach, Gap), 4);
            Assert.Equal(0f, AuraTrigger.TailLevelOf(lead - new Vector3(0f, Reach + Gap + 1f, 0f), lead, North, HalfWidth, Reach, Gap));
        }

        [Fact]
        public void TailLevelNeedsTheCarBehindAndInLine()
        {
            var lead = new Vector3(0f, 10f, 0f);
            // Ahead of the lead.
            Assert.Equal(0f, AuraTrigger.TailLevelOf(lead + new Vector3(0f, Reach + 1f, 0f), lead, North, HalfWidth, Reach, Gap));
            // Behind, but beside its path.
            Assert.Equal(0f, AuraTrigger.TailLevelOf(lead + new Vector3(3f, -(Reach + 1f), 0f), lead, North, HalfWidth, Reach, Gap));
            // A still lead has no direction of travel.
            Assert.Equal(0f, AuraTrigger.TailLevelOf(lead - new Vector3(0f, Reach + 1f, 0f), lead, Vector3.Zero, HalfWidth, Reach, Gap));
        }

        [Fact]
        public void TailLevelFollowsTheLeadsTravelNotItsNose()
        {
            // Lead sliding sideways while traveling north: the car behind along its travel counts.
            var lead = new Vector3(0f, 10f, 0f);
            Assert.True(AuraTrigger.TailLevelOf(lead - new Vector3(0f, Reach + 3f, 0f), lead, North, HalfWidth, Reach, Gap) > AuraTrigger.TailLeast);
        }
    }
}
