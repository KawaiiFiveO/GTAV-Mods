// Car aura's triggers, with no game calls.

using System;
using System.Collections.Generic;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>
    /// When a car's aura shows, and how strongly, 0 to 1: a nitro combo after a drift, during drift boost, at random while
    /// parked, while tailing another car in a drift, while chasing any car at high speed, briefly after passing a fast car,
    /// and at random after a chain of drifts. The highest level of those on wins.
    /// </summary>
    sealed class AuraTrigger
    {
        /// <summary>A drift's length that gives a combo full level, s; and a combo's least level.</summary>
        public const float FullDrift = 5f, ComboLeast = 0.5f;
        /// <summary>Drift boost's least shares of BoostMost and BoostShow; both rise to 1 at full strength.</summary>
        public const float BoostLeast = 0.5f, BoostLeastTime = 0.35f;
        /// <summary>Speed below which a car counts as parked, m/s.</summary>
        public const float ParkedSpeed = 0.5f;
        /// <summary>Tailing's level: full this close, m, falling to TailLeast at TailGap; and how long it holds after, s.</summary>
        public const float TailClose = 2f, TailLeast = 0.15f, TailHold = 1f;
        /// <summary>How far ahead, then behind, a passed car's middle is from the car's, m, along its travel.</summary>
        public const float PassClear = 1f;

        public bool Combo = true, Boost = true, Parked = true, Tailing = true, Chase = true, Pass = true, Chains = true;
        /// <summary>Full level, whatever the triggers; not saved.</summary>
        public bool Always;
        /// <summary>The player on foot within this distance of their last car, m, keeps its aura and its parked trigger.</summary>
        public float Reach = 15f;
        /// <summary>
        /// Drift chains: drifts with breaks of ChainBreak s or less are one chain; after one of ChainMin s or more, the aura
        /// shows for ChainShow s with a chance of ChainChance, 0 to 1.
        /// </summary>
        public float ChainBreak = 1f, ChainMin = 4f, ChainChance = 0.35f, ChainShow = 3f;
        /// <summary>Chase: the car's least speed, m/s, 125 km/h; the lead's, 120 km/h; and the gap behind the lead, m.</summary>
        public float ChaseSpeed = 125f / 3.6f, ChaseLeadSpeed = 120f / 3.6f, ChaseGap = 15f;
        /// <summary>Chase fades out over ChaseFade s while the lead pulls away faster than ChasePullAway, m/s, 3 km/h; and back.</summary>
        public float ChasePullAway = 3f / 3.6f, ChaseFade = 1.5f;
        /// <summary>Time after a drift ends in which nitro still makes a combo, and how long the combo holds after nitro, s.</summary>
        public float ComboWindow = 2f, ComboHold = 1f;
        /// <summary>Drift boost at full strength: the aura's level, and the time it shows, s; it goes out with the boost in any case.</summary>
        public float BoostMost = 0.25f, BoostShow = 1.7f;
        /// <summary>Wait before the aura shows while parked, and how long it shows, s, each random between the two.</summary>
        public float ParkedWaitMin = 10f, ParkedWaitMax = 30f, ParkedShowMin = 6f, ParkedShowMax = 10f;
        /// <summary>Gap behind another car, m, from its rear to the car's front, within which tailing counts.</summary>
        public float TailGap = 8f;
        /// <summary>
        /// Passing: the car's least speed, m/s, 125 km/h; the passed car's along the car's travel, 120 km/h; and the
        /// farthest to the side the passed car can be, m, middle to middle. The aura shows once for PassShow s; or, with a
        /// chance of PassDoubleChance, 0 to 1, twice for PassBurst s each, PassBreak s apart.
        /// </summary>
        public float PassSpeed = 125f / 3.6f, PassOtherSpeed = 120f / 3.6f, PassWidth = 5f, PassShow = 1.5f;
        public float PassDoubleChance = 0.5f, PassBurst = 1f, PassBreak = 0.5f;

        readonly Random random;
        // Combo: the drift's length so far or at its end, the time since it ended, the combo's level, and its time left
        // after nitro.
        float driftTime, sinceDrift = float.MaxValue, comboLevel, comboLeft;
        bool wasDrifting;
        // Drift boost: its strength at the start, 0 with none, and the time since; and its level now.
        float boostStrength, boostTime, boostLevel;
        // Parked: time still, when it next shows, and its time left showing.
        float stillTime, parkedAt, parkedLeft;
        // Drift chains: the chain's drifting so far, the break since its last drift, and the level shown and its time left.
        float chainTime, chainBreakTime, chainLevel, chainLeft;
        bool inChain;
        // Tailing and chase: last level, and its time left after the gap opens.
        float tailLevel, tailLeft, chaseLevel, chaseLeft;
        // Chase's share left as the lead pulls away, and whether it pulled away when last seen.
        float chaseShare = 1f;
        bool chasePulling;
        // Passing: time since the pass, below 0 for none, and a double burst; and each nearby car clearly ahead since the
        // last pass, last search and this one.
        float passTime = -1f;
        bool passDouble;
        Dictionary<int, bool> passAhead = new Dictionary<int, bool>(), passAheadNow = new Dictionary<int, bool>();

        public AuraTrigger(Random random)
        {
            this.random = random;
            parkedAt = Between(ParkedWaitMin, ParkedWaitMax);
        }

        /// <summary>Each trigger's level now, for the test readout.</summary>
        public float ComboLevel => comboLeft > 0f ? comboLevel : 0f;
        public float BoostLevel => boostLevel;
        public float ParkedLevel => parkedLeft > 0f ? 1f : 0f;
        public float TailLevel => tailLeft > 0f ? tailLevel : 0f;
        public float ChaseLevel => chaseLeft > 0f ? chaseLevel * chaseShare : 0f;
        public float ChainLevel => chainLeft > 0f ? chainLevel : 0f;
        public float PassLevel => passTime < 0f ? 0f : passDouble ? (passTime < PassBurst || passTime >= PassBurst + PassBreak ? 1f : 0f) : 1f;

        /// <summary>In a double burst's break; the aura fades out quickly, so the bursts show apart.</summary>
        public bool QuickFall => Pass && passTime >= 0f && passDouble && passTime >= PassBurst && passTime < PassBurst + PassBreak;

        /// <summary>Settings from [Aura].</summary>
        public void Load(IniFile ini)
        {
            Combo = ini.GetValue("Aura", "Combo", true);
            Boost = ini.GetValue("Aura", "DriftBoost", true);
            BoostMost = Math.Max(0f, Math.Min(1f, ini.GetValue("Aura", "BoostLevel", 0.25f)));
            BoostShow = Math.Max(0.5f, ini.GetValue("Aura", "BoostShow", 1.7f));
            Parked = ini.GetValue("Aura", "Parked", true);
            Tailing = ini.GetValue("Aura", "Tandem", true);
            Chase = ini.GetValue("Aura", "Chase", true);
            ComboWindow = Math.Max(0f, ini.GetValue("Aura", "ComboWindow", 2f));
            ComboHold = Math.Max(0f, ini.GetValue("Aura", "ComboHold", 1f));
            TailGap = Math.Max(TailClose + 0.5f, ini.GetValue("Aura", "TandemGap", 8f));
            ChaseSpeed = Math.Max(0f, ini.GetValue("Aura", "ChaseSpeed", 125f)) / 3.6f;
            ChaseLeadSpeed = Math.Max(0f, ini.GetValue("Aura", "ChaseLeadSpeed", 120f)) / 3.6f;
            ChaseGap = Math.Max(TailClose + 0.5f, ini.GetValue("Aura", "ChaseGap", 15f));
            ChasePullAway = Math.Max(0f, ini.GetValue("Aura", "ChasePullAway", 3f)) / 3.6f;
            ChaseFade = Math.Max(0.1f, ini.GetValue("Aura", "ChaseFade", 1.5f));
            Reach = Math.Max(0f, ini.GetValue("Aura", "OnFootReach", 15f));
            ParkedWaitMin = Math.Max(0f, ini.GetValue("Aura", "ParkedWaitMin", 10f));
            ParkedWaitMax = Math.Max(ParkedWaitMin, ini.GetValue("Aura", "ParkedWaitMax", 30f));
            ParkedShowMin = Math.Max(0.5f, ini.GetValue("Aura", "ParkedShowMin", 6f));
            ParkedShowMax = Math.Max(ParkedShowMin, ini.GetValue("Aura", "ParkedShowMax", 10f));
            Chains = ini.GetValue("Aura", "DriftChains", true);
            ChainMin = Math.Max(0f, ini.GetValue("Aura", "ChainMinTime", 4f));
            ChainChance = Math.Max(0f, Math.Min(1f, ini.GetValue("Aura", "ChainChance", 0.35f)));
            ChainShow = Math.Max(0.5f, ini.GetValue("Aura", "ChainShow", 3f));
            Pass = ini.GetValue("Aura", "Pass", true);
            PassSpeed = Math.Max(0f, ini.GetValue("Aura", "PassSpeed", 125f)) / 3.6f;
            PassOtherSpeed = Math.Max(0f, ini.GetValue("Aura", "PassOtherSpeed", 120f)) / 3.6f;
            PassWidth = Math.Max(0.5f, ini.GetValue("Aura", "PassWidth", 5f));
            PassShow = Math.Max(0.5f, ini.GetValue("Aura", "PassShow", 1.5f));
            PassDoubleChance = Math.Max(0f, Math.Min(1f, ini.GetValue("Aura", "PassDoubleChance", 0.5f)));
            PassBurst = Math.Max(0.2f, ini.GetValue("Aura", "PassBurst", 1f));
            PassBreak = Math.Max(0.1f, ini.GetValue("Aura", "PassBreak", 0.5f));
            parkedAt = stillTime + Between(ParkedWaitMin, ParkedWaitMax);
        }

        /// <summary>A replay car's triggers: the player's switches and settings.</summary>
        public void Follow(AuraTrigger player)
        {
            Combo = player.Combo;
            Boost = player.Boost;
            BoostMost = player.BoostMost;
            BoostShow = player.BoostShow;
            Parked = player.Parked;
            Tailing = player.Tailing;
            Chase = player.Chase;
            Chains = player.Chains;
            Always = player.Always;
            ComboWindow = player.ComboWindow;
            ComboHold = player.ComboHold;
            ParkedWaitMin = player.ParkedWaitMin;
            ParkedWaitMax = player.ParkedWaitMax;
            ParkedShowMin = player.ParkedShowMin;
            ParkedShowMax = player.ParkedShowMax;
            ChaseSpeed = player.ChaseSpeed;
            ChaseLeadSpeed = player.ChaseLeadSpeed;
            ChaseGap = player.ChaseGap;
            ChasePullAway = player.ChasePullAway;
            ChaseFade = player.ChaseFade;
            Pass = player.Pass;
            PassSpeed = player.PassSpeed;
            PassOtherSpeed = player.PassOtherSpeed;
            PassWidth = player.PassWidth;
            PassShow = player.PassShow;
            PassDoubleChance = player.PassDoubleChance;
            PassBurst = player.PassBurst;
            PassBreak = player.PassBreak;
            ChainBreak = player.ChainBreak;
            ChainMin = player.ChainMin;
            ChainChance = player.ChainChance;
            ChainShow = player.ChainShow;
        }

        /// <summary>
        /// One frame: present when there's a car; its drifting, nitro firing, and speed, m/s; near when the player is in it
        /// or close by; tail, this frame's tailing level from TailLevelOf, 0 when not tailing; chase, this frame's chase
        /// level from ChaseLevelOf; chasePull, how fast that lead pulls away, m/s, from PullOf; and boost, the drift boost left,
        /// 0 to 1. Returns the level.
        /// </summary>
        public float Update(float dt, bool present, bool drifting, bool firing, float speed, bool near, float tail, float chase = 0f, float chasePull = 0f, float boost = 0f)
        {
            UpdateBoost(dt, present ? boost : 0f);
            UpdateCombo(dt, present && drifting, present && firing);
            UpdateChain(dt, present && drifting);
            UpdateParked(dt, present && near && speed < ParkedSpeed);
            Hold(dt, tail, ref tailLevel, ref tailLeft);
            Hold(dt, chase, ref chaseLevel, ref chaseLeft);
            if (chase > 0f)
            {
                chasePulling = chasePull > ChasePullAway;
            }
            if (chaseLeft <= 0f)
            {
                chaseShare = 1f;
                chasePulling = false;
            }
            else
            {
                chaseShare = Math.Max(0f, Math.Min(1f, chaseShare + (chasePulling ? -dt : dt) / ChaseFade));
            }
            if (passTime >= 0f)
            {
                passTime += dt;
                if (passTime >= (passDouble ? 2f * PassBurst + PassBreak : PassShow))
                {
                    passTime = -1f;
                }
            }
            float level = Always ? 1f : 0f;
            if (Combo)
            {
                level = Math.Max(level, ComboLevel);
            }
            if (Boost)
            {
                level = Math.Max(level, BoostLevel);
            }
            if (Parked)
            {
                level = Math.Max(level, ParkedLevel);
            }
            if (Tailing)
            {
                level = Math.Max(level, TailLevel);
            }
            if (Chase)
            {
                level = Math.Max(level, ChaseLevel);
            }
            if (Pass)
            {
                level = Math.Max(level, PassLevel);
            }
            if (Chains)
            {
                level = Math.Max(level, ChainLevel);
            }
            return level;
        }

        /// <summary>Drift boost's level: weaker and shorter for a weaker boost, and falling with it as it fades.</summary>
        void UpdateBoost(float dt, float left)
        {
            if (left <= 0f)
            {
                boostStrength = boostTime = boostLevel = 0f;
                return;
            }
            if (boostStrength <= 0f)
            {
                boostStrength = Math.Min(1f, left);
            }
            boostTime += dt;
            bool shows = boostTime <= BoostShow * (BoostLeastTime + (1f - BoostLeastTime) * boostStrength);
            boostLevel = shows ? BoostMost * (BoostLeast + (1f - BoostLeast) * boostStrength) * Math.Min(1f, left / boostStrength) : 0f;
        }

        void UpdateChain(float dt, bool drifting)
        {
            chainLeft = Math.Max(0f, chainLeft - dt);
            if (drifting)
            {
                chainTime += dt;
                chainBreakTime = 0f;
                inChain = true;
                return;
            }
            if (!inChain)
            {
                return;
            }
            chainBreakTime += dt;
            if (chainBreakTime > ChainBreak)
            {
                // The chain is over: shown now and then, at a level from its length.
                if (chainTime >= ChainMin && random.NextDouble() < ChainChance)
                {
                    chainLevel = Math.Max(ComboLeast, Math.Min(1f, chainTime / FullDrift));
                    chainLeft = ChainShow;
                }
                chainTime = 0f;
                inChain = false;
            }
        }

        /// <summary>Keeps a level while now is above 0, and for TailHold s after.</summary>
        static void Hold(float dt, float now, ref float level, ref float left)
        {
            if (now > 0f)
            {
                level = now;
                left = TailHold;
            }
            else
            {
                left = Math.Max(0f, left - dt);
            }
        }

        /// <summary>
        /// Chase's level for the car behind a lead, at their speeds, m/s, from its tailing level by TailLevelOf with
        /// ChaseGap: that level with the car at ChaseSpeed or more and the lead at ChaseLeadSpeed or more; else 0.
        /// </summary>
        public float ChaseLevelOf(float ownSpeed, float leadSpeed, float tail) => ownSpeed >= ChaseSpeed && leadSpeed >= ChaseLeadSpeed ? tail : 0f;

        /// <summary>How fast a lead pulls away from the car behind it, m/s, along the lead's travel across the ground; below 0 closing.</summary>
        public static float PullOf(Vector3 ownVelocity, Vector3 leadVelocity)
        {
            var travel = new Vector3(leadVelocity.X, leadVelocity.Y, 0f);
            float speed = travel.Length();
            if (speed < 0.01f)
            {
                return 0f;
            }
            return speed - Vector3.Dot(new Vector3(ownVelocity.X, ownVelocity.Y, 0f), travel / speed);
        }

        /// <summary>
        /// A car near the car, in a search for passes, by their places and velocities: a pass shows the aura once or twice.
        /// To search, call SeePass for each nearby car, then EndPasses; with no search, EndPasses alone. Before Update.
        /// </summary>
        public void SeePass(int handle, Vector3 own, Vector3 ownVelocity, Vector3 other, Vector3 otherVelocity)
        {
            var travel = new Vector3(ownVelocity.X, ownVelocity.Y, 0f);
            float speed = travel.Length();
            if (speed < PassSpeed || speed < 0.01f)
            {
                return;
            }
            travel /= speed;
            Vector3 toOther = other - own;
            toOther.Z = 0f;
            float ahead = Vector3.Dot(toOther, travel), aside = (toOther - travel * ahead).Length();
            if (aside > PassWidth || Vector3.Dot(otherVelocity, travel) < PassOtherSpeed)
            {
                return;
            }
            // Clearly ahead since the last pass, clearly behind now, and the car faster along its travel; so a car passing it,
            // level for a moment, isn't passed.
            bool wasAhead = passAhead.TryGetValue(handle, out bool seen) && seen;
            if (wasAhead && ahead <= -PassClear && speed > Vector3.Dot(otherVelocity, travel))
            {
                passTime = 0f;
                passDouble = random.NextDouble() < PassDoubleChance;
                wasAhead = false;
            }
            passAheadNow[handle] = wasAhead || ahead >= PassClear;
        }

        /// <summary>Ends a search for passes; cars not seen in it are forgotten.</summary>
        public void EndPasses()
        {
            (passAhead, passAheadNow) = (passAheadNow, passAhead);
            passAheadNow.Clear();
        }

        void UpdateCombo(float dt, bool drifting, bool firing)
        {
            if (drifting)
            {
                // A new drift starts its own time.
                driftTime = wasDrifting ? driftTime + dt : dt;
                sinceDrift = 0f;
            }
            else
            {
                sinceDrift = sinceDrift >= float.MaxValue - dt ? float.MaxValue : sinceDrift + dt;
            }
            wasDrifting = drifting;
            if (firing && comboLeft <= 0f && driftTime > 0f && sinceDrift <= ComboWindow)
            {
                comboLevel = Math.Max(ComboLeast, Math.Min(1f, driftTime / FullDrift));
            }
            if (firing && comboLevel > 0f && (comboLeft > 0f || sinceDrift <= ComboWindow))
            {
                comboLeft = ComboHold;
            }
            else
            {
                comboLeft = Math.Max(0f, comboLeft - dt);
            }
            if (comboLeft <= 0f)
            {
                comboLevel = 0f;
            }
        }

        void UpdateParked(float dt, bool still)
        {
            if (!still)
            {
                stillTime = parkedLeft = 0f;
                parkedAt = Between(ParkedWaitMin, ParkedWaitMax);
                return;
            }
            stillTime += dt;
            if (parkedLeft > 0f)
            {
                parkedLeft -= dt;
                if (parkedLeft <= 0f)
                {
                    parkedLeft = 0f;
                    parkedAt = stillTime + Between(ParkedWaitMin, ParkedWaitMax);
                }
            }
            else if (stillTime >= parkedAt)
            {
                parkedLeft = Between(ParkedShowMin, ParkedShowMax);
            }
        }

        float Between(float low, float high) => low + (high - low) * (float)random.NextDouble();

        /// <summary>
        /// Tailing's level for a car behind a lead car: own and lead are their middles; travel the lead's velocity;
        /// halfWidth the lead's half width, m; and reach how far the two middles are apart with the cars touching, m.
        /// 0 unless the car is behind the lead along its travel, within its path's width and gap m of its rear; then 1 within
        /// TailClose m, falling to TailLeast at gap.
        /// </summary>
        public static float TailLevelOf(Vector3 own, Vector3 lead, Vector3 travel, float halfWidth, float reach, float gap)
        {
            var flat = new Vector3(travel.X, travel.Y, 0f);
            if (flat.LengthSquared() < 1f)
            {
                return 0f;
            }
            flat.Normalize();
            Vector3 toLead = lead - own;
            toLead.Z = 0f;
            float along = Vector3.Dot(toLead, flat);
            float aside = (toLead - flat * along).Length();
            float behind = along - reach;
            if (along <= 0f || behind > gap || aside > halfWidth + 1f)
            {
                return 0f;
            }
            if (behind <= TailClose)
            {
                return 1f;
            }
            return 1f - (1f - TailLeast) * (behind - TailClose) / Math.Max(0.01f, gap - TailClose);
        }
    }
}
