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
            var player = new AuraTrigger(new Random(1)) { Combo = false, Parked = false, Tailing = false, Chase = false, Chains = false };
            var replayCar = new AuraTrigger(new Random(2));
            replayCar.Follow(player);
            Assert.False(replayCar.Combo || replayCar.Parked || replayCar.Tailing || replayCar.Chase || replayCar.Chains);
            player = new AuraTrigger(new Random(1)) { ParkedWaitMin = 1f, ParkedWaitMax = 2f, ParkedShowMin = 3f, ParkedShowMax = 4f, ChaseSpeed = 5f, ChaseLeadSpeed = 6f, ChaseGap = 7f };
            replayCar.Follow(player);
            Assert.True(replayCar.Combo && replayCar.Parked && replayCar.Tailing && replayCar.Chase && replayCar.Chains);
            Assert.Equal(new[] { 1f, 2f, 3f, 4f, 5f, 6f, 7f }, new[] { replayCar.ParkedWaitMin, replayCar.ParkedWaitMax, replayCar.ParkedShowMin, replayCar.ParkedShowMax, replayCar.ChaseSpeed, replayCar.ChaseLeadSpeed, replayCar.ChaseGap });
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
