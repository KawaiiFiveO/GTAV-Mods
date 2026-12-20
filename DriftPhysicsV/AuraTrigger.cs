// Car aura's triggers, with no game calls. Plan: references/car-aura-plan.md.

using System;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>
    /// When a car's aura shows, and how strongly, 0 to 1: a nitro combo after a drift, at random while parked, while
    /// tailing another car in a drift, while chasing any car at high speed, and at random after a chain of drifts. The
    /// highest level of those on wins.
    /// </summary>
    sealed class AuraTrigger
    {
        /// <summary>A drift's length that gives a combo full level, s; and a combo's least level.</summary>
        public const float FullDrift = 5f, ComboLeast = 0.5f;
        /// <summary>Speed below which a car counts as parked, m/s.</summary>
        public const float ParkedSpeed = 0.5f;
        /// <summary>Tailing's level: full this close, m, falling to TailLeast at TailGap; and how long it holds after, s.</summary>
        public const float TailClose = 2f, TailLeast = 0.3f, TailHold = 1f;

        public bool Combo = true, Parked = true, Tailing = true, Chase = true, Chains = true;
        /// <summary>Full level, whatever the triggers; not saved.</summary>
        public bool Always;
        /// <summary>The player on foot within this distance of their last car, m, keeps its aura and its parked trigger.</summary>
        public float Reach = 15f;
        /// <summary>
        /// Drift chains: drifts with breaks of ChainBreak s or less are one chain; after one of ChainMin s or more, the aura
        /// shows for ChainShow s with a chance of ChainChance, 0 to 1.
        /// </summary>
        public float ChainBreak = 1f, ChainMin = 4f, ChainChance = 0.35f, ChainShow = 3f;
        /// <summary>Chase: the car's least speed, m/s, 150 km/h; the lead's, 120 km/h; and the gap behind the lead, m.</summary>
        public float ChaseSpeed = 150f / 3.6f, ChaseLeadSpeed = 120f / 3.6f, ChaseGap = 15f;
        /// <summary>Time after a drift ends in which nitro still makes a combo, and how long the combo holds after nitro, s.</summary>
        public float ComboWindow = 2f, ComboHold = 1f;
        /// <summary>Wait before the aura shows while parked, and how long it shows, s, each random between the two.</summary>
        public float ParkedWaitMin = 10f, ParkedWaitMax = 30f, ParkedShowMin = 6f, ParkedShowMax = 10f;
        /// <summary>Gap behind another car, m, from its rear to the car's front, within which tailing counts.</summary>
        public float TailGap = 8f;

        readonly Random random;
        // Combo: the drift's length so far or at its end, the time since it ended, the combo's level, and its time left
        // after nitro.
        float driftTime, sinceDrift = float.MaxValue, comboLevel, comboLeft;
        bool wasDrifting;
        // Parked: time still, when it next shows, and its time left showing.
        float stillTime, parkedAt, parkedLeft;
        // Drift chains: the chain's drifting so far, the break since its last drift, and the level shown and its time left.
        float chainTime, chainBreakTime, chainLevel, chainLeft;
        bool inChain;
        // Tailing and chase: last level, and its time left after the gap opens.
        float tailLevel, tailLeft, chaseLevel, chaseLeft;

        public AuraTrigger(Random random)
        {
            this.random = random;
            parkedAt = Between(ParkedWaitMin, ParkedWaitMax);
        }

        /// <summary>The combo's level now, the parked trigger's, and tailing's; for the test readout.</summary>
        public float ComboLevel => comboLeft > 0f ? comboLevel : 0f;
        public float ParkedLevel => parkedLeft > 0f ? 1f : 0f;
        public float TailLevel => tailLeft > 0f ? tailLevel : 0f;
        public float ChaseLevel => chaseLeft > 0f ? chaseLevel : 0f;
        public float ChainLevel => chainLeft > 0f ? chainLevel : 0f;

        /// <summary>Settings from [Aura].</summary>
        public void Load(IniFile ini)
        {
            Combo = ini.GetValue("Aura", "Combo", true);
            Parked = ini.GetValue("Aura", "Parked", true);
            Tailing = ini.GetValue("Aura", "Tailing", true);
            Chase = ini.GetValue("Aura", "Chase", true);
            ComboWindow = Math.Max(0f, ini.GetValue("Aura", "ComboWindow", 2f));
            ComboHold = Math.Max(0f, ini.GetValue("Aura", "ComboHold", 1f));
            TailGap = Math.Max(TailClose + 0.5f, ini.GetValue("Aura", "TailGap", 8f));
            ChaseSpeed = Math.Max(0f, ini.GetValue("Aura", "ChaseSpeed", 150f)) / 3.6f;
            ChaseLeadSpeed = Math.Max(0f, ini.GetValue("Aura", "ChaseLeadSpeed", 120f)) / 3.6f;
            ChaseGap = Math.Max(TailClose + 0.5f, ini.GetValue("Aura", "ChaseGap", 15f));
            Reach = Math.Max(0f, ini.GetValue("Aura", "OnFootReach", 15f));
            ParkedWaitMin = Math.Max(0f, ini.GetValue("Aura", "ParkedWaitMin", 10f));
            ParkedWaitMax = Math.Max(ParkedWaitMin, ini.GetValue("Aura", "ParkedWaitMax", 30f));
            ParkedShowMin = Math.Max(0.5f, ini.GetValue("Aura", "ParkedShowMin", 6f));
            ParkedShowMax = Math.Max(ParkedShowMin, ini.GetValue("Aura", "ParkedShowMax", 10f));
            Chains = ini.GetValue("Aura", "DriftChains", true);
            ChainMin = Math.Max(0f, ini.GetValue("Aura", "ChainMinTime", 4f));
            ChainChance = Math.Max(0f, Math.Min(1f, ini.GetValue("Aura", "ChainChance", 0.35f)));
            ChainShow = Math.Max(0.5f, ini.GetValue("Aura", "ChainShow", 3f));
            parkedAt = stillTime + Between(ParkedWaitMin, ParkedWaitMax);
        }

        /// <summary>A replay car's triggers: the player's switches and settings.</summary>
        public void Follow(AuraTrigger player)
        {
            Combo = player.Combo;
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
            ChainBreak = player.ChainBreak;
            ChainMin = player.ChainMin;
            ChainChance = player.ChainChance;
            ChainShow = player.ChainShow;
        }

        /// <summary>
        /// One frame: present when there's a car; its drifting, nitro firing, and speed, m/s; near when the player is in it
        /// or close by; tail, this frame's tailing level from TailLevelOf, 0 when not tailing; and chase, this frame's chase
        /// level from ChaseLevelOf. Returns the level.
        /// </summary>
        public float Update(float dt, bool present, bool drifting, bool firing, float speed, bool near, float tail, float chase = 0f)
        {
            UpdateCombo(dt, present && drifting, present && firing);
            UpdateChain(dt, present && drifting);
            UpdateParked(dt, present && near && speed < ParkedSpeed);
            Hold(dt, tail, ref tailLevel, ref tailLeft);
            Hold(dt, chase, ref chaseLevel, ref chaseLeft);
            float level = Always ? 1f : 0f;
            if (Combo)
            {
                level = Math.Max(level, ComboLevel);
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
            if (Chains)
            {
                level = Math.Max(level, ChainLevel);
            }
            return level;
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
