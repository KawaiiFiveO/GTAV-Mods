using System;
using System.Drawing;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    enum NitroSound { Custom, Boost, None }

    /// <summary>Nitro's exhaust flames, screen effect, sound, level bar, and iktSpeedo decorators.</summary>
    sealed class NitroFx
    {
        // Decorators shared with iktSpeedo (GTAVSpeedo): with them on the car, it draws its own NOS gauge.
        const string DecorSpeedoNos = "ikt_speedo_nos", DecorSpeedoNosLevel = "ikt_speedo_nos_level";
        const int DecorTypeFloat = 1, DecorTypeInt = 3;

        const float LoopFadeOut = 0.1f, EndFadeOut = 0.05f, StartFadeOut = 0.05f;
        const float FlameScale = 0.5f;

        internal static readonly string[] Exhausts = { "exhaust", "exhaust_2", "exhaust_3", "exhaust_4", "exhaust_5", "exhaust_6", "exhaust_7" };
        static readonly ParticleEffectAsset CoreFx = new ParticleEffectAsset("core");


        readonly ScriptAudio audio;
        SoundClip start, loop, end;
        SoundVoice startVoice, loopVoice, endVoice;
        bool soundsMissing;

        public NitroSound Sound = NitroSound.Custom;
        public float SoundVolume = 0.4f;
        public bool Flames = true;
        /// <summary>DriftFX's drawn flame in place of the game's; [Nitro] FlameStyle.</summary>
        public bool DrawnFlames;
        /// <summary>The drawn flame's textures are missing, so the game's flames show; set by the script.</summary>
        public bool DrawnMissing;
        /// <summary>
        /// ANIMPOSTFX screen effects: ScreenEffect when firing starts, held while firing with ScreenEffectHold, and
        /// ScreenEffectOut when firing stops, for ScreenEffectOutTime s at most; null for none. Each plays again only
        /// ScreenEffectCooldown s after it last started.
        /// </summary>
        public string ScreenEffect, ScreenEffectOut;
        /// <summary>Switch for both.</summary>
        public bool ScreenEffects { get; private set; }
        const string DefaultEffect = "MP_SmugglerCheckpoint";
        public bool ScreenEffectHold = true;
        public float ScreenEffectOutTime = 1f, ScreenEffectCooldown = 5f;
        public bool Bar = true;
        /// <summary>No bar this frame; set by the script.</summary>
        public bool Hidden;
        readonly NitroBar bar = new NitroBar();

        bool wasFiring;
        Vehicle firingVehicle;
        /// <summary>Car whose ikt_speedo_nos this script set to 1.</summary>
        Vehicle speedoVehicle;
        /// <summary>Held screen effect playing, to stop when firing stops; else null.</summary>
        string heldEffect;
        /// <summary>Out effect playing, to stop at outStopTime, game ms; else null.</summary>
        string outEffect;
        int outStopTime;
        /// <summary>Game time from which ScreenEffect and ScreenEffectOut may play again, ms.</summary>
        int effectReadyTime, outReadyTime;
        /// <summary>Stop the configured effects on the next update, to clear any left by an earlier load or script instance.</summary>
        bool clearEffects;

        public NitroFx(ScriptAudio audio)
        {
            this.audio = audio;
        }

        public void Load(IniFile ini)
        {
            Sound = Enum.TryParse(ini.GetValue("Nitro", "Sound", "Custom").Trim(), true, out NitroSound sound) ? sound : NitroSound.Custom;
            SoundVolume = Clamp01(ini.GetValue("Nitro", "SoundVolume", 0.4f));
            Flames = ini.GetValue("Nitro", "Flames", true);
            DrawnFlames = ini.GetValue("Nitro", "FlameStyle", "Game").Trim().Equals("DriftFX", StringComparison.OrdinalIgnoreCase);
            ScreenEffect = EffectName(ini.GetValue("Nitro", "ScreenEffect", DefaultEffect));
            ScreenEffectHold = ini.GetValue("Nitro", "ScreenEffectHold", true);
            ScreenEffectOut = EffectName(ini.GetValue("Nitro", "ScreenEffectOut", "None"));
            ScreenEffects = ini.GetValue("Nitro", "ScreenEffects", true) && (ScreenEffect != null || ScreenEffectOut != null);
            ScreenEffectOutTime = Math.Max(0f, ini.GetValue("Nitro", "ScreenEffectOutTime", 1f));
            ScreenEffectCooldown = Math.Max(0f, ini.GetValue("Nitro", "ScreenEffectCooldown", 5f));
            clearEffects = true;
            Bar = ini.GetValue("Nitro", "Bar", true);
            bar.X = ini.GetValue("Nitro", "BarX", 40f);
            bar.Y = ini.GetValue("Nitro", "BarY", 40f);
            bar.Scale = Math.Max(0.1f, ini.GetValue("Nitro", "BarScale", 1f));
            if (Sound == NitroSound.Custom && start == null)
            {
                start = audio.Load("nitro_start");
                loop = audio.Load("nitro_loop");
                end = audio.Load("nitro_end");
                soundsMissing = start == null || loop == null || end == null;
            }
        }

        /// <summary>Turns the screen effects on or off. With none to turn on, ScreenEffect becomes the default one, and the result is true.</summary>
        public bool SetScreenEffects(bool on)
        {
            ScreenEffects = on;
            if (!on || ScreenEffect != null || ScreenEffectOut != null)
            {
                return false;
            }
            ScreenEffect = DefaultEffect;
            return true;
        }

        NitroSound ActiveSound => Sound == NitroSound.Custom && soundsMissing ? NitroSound.Boost : Sound;

        /// <summary>Effects for this frame; gaugeShown is whether the gauge draws the level.</summary>
        public void Update(Nitro nitro, bool gaugeShown)
        {
            if (clearEffects)
            {
                clearEffects = false;
                if (heldEffect == null && outEffect == null)
                {
                    foreach (string effect in new[] { ScreenEffect, ScreenEffectOut })
                    {
                        if (effect != null)
                        {
                            Function.Call(Hash.ANIMPOSTFX_STOP, effect);
                        }
                    }
                }
            }
            Vehicle v = nitro.Vehicle;
            bool firing = nitro.Firing;
            bool changed = firing && wasFiring && v != firingVehicle;
            if (wasFiring && (!firing || changed))
            {
                StopFiring(false);
            }
            if (firing && (!wasFiring || changed))
            {
                StartFiring();
            }
            wasFiring = firing;
            firingVehicle = firing ? v : null;
            if (outEffect != null && Game.GameTime >= outStopTime)
            {
                // Some effects hold at their end until stopped.
                StopOutEffect();
            }

            if (firing)
            {
                if (ActiveSound == NitroSound.Boost)
                {
                    Function.Call(Hash.SET_VEHICLE_BOOST_ACTIVE, v, true);
                }
                if (Flames && (!DrawnFlames || DrawnMissing))
                {
                    SpawnFlames(v);
                }
            }
            ClearSpeedo(v);
            bool speedo = v != null && SetSpeedoDecorators(v, nitro.Level);
            bar.Update(Bar && !Hidden && v != null && !gaugeShown && !speedo && !IsHudHidden(), nitro);
        }

        static string EffectName(string text)
        {
            text = text.Trim();
            return text.Length == 0 || text.Equals("none", StringComparison.OrdinalIgnoreCase) ? null : text;
        }

        void StartFiring()
        {
            if (ActiveSound == NitroSound.Custom)
            {
                audio.Stop(endVoice, EndFadeOut);
                audio.Stop(startVoice, StartFadeOut);
                startVoice = audio.Play(start, false, SoundVolume);
                loopVoice = audio.Play(loop, true, SoundVolume);
            }
            StopOutEffect();
            if (ScreenEffects && ScreenEffect != null && Game.GameTime >= effectReadyTime)
            {
                Function.Call(Hash.ANIMPOSTFX_PLAY, ScreenEffect, 0, ScreenEffectHold);
                heldEffect = ScreenEffectHold ? ScreenEffect : null;
                effectReadyTime = Game.GameTime + CooldownMs;
            }
        }

        /// <summary>
        /// Firing stopped: the loop fades and the end sound plays, the Boost sound is cut, the held screen effect stops,
        /// and ScreenEffectOut plays. aborting, when the script stops, skips the end sound and stops ScreenEffectOut.
        /// </summary>
        public void StopFiring(bool aborting)
        {
            if (loopVoice != null)
            {
                audio.Stop(loopVoice, LoopFadeOut);
                loopVoice = null;
                if (!aborting)
                {
                    endVoice = audio.Play(end, false, SoundVolume);
                }
            }
            if (heldEffect != null)
            {
                Function.Call(Hash.ANIMPOSTFX_STOP, heldEffect);
                heldEffect = null;
            }
            if (aborting)
            {
                StopOutEffect();
            }
            else if (wasFiring && ScreenEffects && ScreenEffectOut != null && Game.GameTime >= outReadyTime)
            {
                StopOutEffect();
                Function.Call(Hash.ANIMPOSTFX_PLAY, ScreenEffectOut, 0, false);
                outEffect = ScreenEffectOut;
                outStopTime = Game.GameTime + (int)(ScreenEffectOutTime * 1000f);
                outReadyTime = Game.GameTime + CooldownMs;
            }
            Vehicle v = firingVehicle;
            if (ActiveSound == NitroSound.Boost && v != null && v.Exists())
            {
                // Off, on, off cuts the boost sound cleanly.
                Function.Call(Hash.SET_VEHICLE_BOOST_ACTIVE, v, false);
                Function.Call(Hash.SET_VEHICLE_BOOST_ACTIVE, v, true);
                Function.Call(Hash.SET_VEHICLE_BOOST_ACTIVE, v, false);
            }
            wasFiring = false;
            firingVehicle = null;
        }

        int CooldownMs => (int)(ScreenEffectCooldown * 1000f);

        void StopOutEffect()
        {
            if (outEffect != null)
            {
                Function.Call(Hash.ANIMPOSTFX_STOP, outEffect);
                outEffect = null;
            }
        }

        static void SpawnFlames(Vehicle v)
        {
            if (!CoreFx.IsLoaded)
            {
                CoreFx.Request();
                return;
            }
            float pitch = Function.Call<float>(Hash.GET_ENTITY_PITCH, v);
            foreach (string exhaust in Exhausts)
            {
                EntityBone bone = v.Bones[exhaust];
                if (!bone.IsValid)
                {
                    continue;
                }
                Vector3 offset = v.GetPositionOffset(bone.Position);
                World.CreateParticleEffectNonLooped(CoreFx, "veh_backfire", v, offset, new Vector3(0f, pitch, 0f), FlameScale);
            }
        }

        /// <summary>Feeds iktSpeedo the level; true when the car carries its NOS decorator.</summary>
        bool SetSpeedoDecorators(Vehicle v, float level)
        {
            if (!Function.Call<bool>(Hash.DECOR_IS_REGISTERED_AS_TYPE, DecorSpeedoNos, DecorTypeInt))
            {
                return false;
            }
            if (Function.Call<int>(Hash.DECOR_GET_INT, v, DecorSpeedoNos) != 1)
            {
                Function.Call(Hash.DECOR_SET_INT, v, DecorSpeedoNos, 1);
            }
            speedoVehicle = v;
            if (Function.Call<bool>(Hash.DECOR_IS_REGISTERED_AS_TYPE, DecorSpeedoNosLevel, DecorTypeFloat))
            {
                Function.Call(Hash.DECOR_SET_FLOAT, v, DecorSpeedoNosLevel, level);
            }
            return true;
        }

        /// <summary>Sets ikt_speedo_nos back to 0 on the last car with nitro, unless it's keep, so iktSpeedo hides its NOS gauge.</summary>
        public void ClearSpeedo(Vehicle keep = null)
        {
            if (speedoVehicle == null || (keep != null && keep.Handle == speedoVehicle.Handle))
            {
                return;
            }
            if (speedoVehicle.Exists() && Function.Call<bool>(Hash.DECOR_IS_REGISTERED_AS_TYPE, DecorSpeedoNos, DecorTypeInt))
            {
                Function.Call(Hash.DECOR_SET_INT, speedoVehicle, DecorSpeedoNos, 0);
            }
            speedoVehicle = null;
        }

        static bool IsHudHidden()
        {
            return Function.Call<bool>(Hash.IS_HUD_HIDDEN) || Function.Call<bool>(Hash.IS_PAUSE_MENU_ACTIVE)
                || Function.Call<bool>(Hash.IS_CUTSCENE_PLAYING) || Function.Call<bool>(Hash.IS_SCREEN_FADED_OUT);
        }

        static float Clamp01(float x) => x < 0f ? 0f : x > 1f ? 1f : x;
    }
}
