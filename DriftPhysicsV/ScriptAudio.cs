using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using GTA;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>A sound loaded into memory: interleaved stereo float samples at ScriptAudio.Rate.</summary>
    sealed class SoundClip
    {
        public readonly string Name;
        public readonly float[] Samples;
        public int Frames => Samples.Length / 2;

        public SoundClip(string name, float[] samples)
        {
            Name = name;
            Samples = samples;
        }
    }

    /// <summary>One playing sound. Volume changes ramp over ScriptAudio.RampTime.</summary>
    sealed class SoundVoice
    {
        internal readonly SoundClip Clip;
        internal readonly bool Loop;
        internal int Position;
        internal float Gain, Target, Step;
        internal bool Stopping, Done;

        internal SoundVoice(SoundClip clip, bool loop, float volume)
        {
            Clip = clip;
            Loop = loop;
            Target = volume;
            Step = 1f / (ScriptAudio.RampTime * ScriptAudio.Rate);
        }

        /// <summary>Still sounding, fading out included.</summary>
        public bool Playing => !Done;
    }

    /// <summary>
    /// Plays WAV files through winmm waveOut: one 48 kHz 16-bit stereo output, mixed by a background thread. Sounds
    /// play at the same level wherever the camera is, and fade out while the game is paused or in the background.
    /// </summary>
    sealed class ScriptAudio : IDisposable
    {
        public const int Rate = 48000;
        public const float RampTime = 0.01f;
        /// <summary>Buffers of 25 ms, 100 ms queued: room for the mixing thread to be late while the game loads the CPU.</summary>
        const int BufferFrames = Rate / 40, BufferCount = 4;
        /// <summary>Mixed samples above this level are compressed toward 1 instead of clipping.</summary>
        const float LimitKnee = 0.8f;
        /// <summary>Mutes when the script hasn't ticked for this long, ms: loading screens and frozen frames.</summary>
        const int TickTimeoutMs = 250;
        const float MuteTime = 0.1f;

        readonly object sync = new object();
        readonly List<SoundVoice> voices = new List<SoundVoice>();
        readonly Dictionary<string, SoundClip> clips = new Dictionary<string, SoundClip>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly string folder;
        readonly int processId = Process.GetCurrentProcess().Id;

        IntPtr device;
        IntPtr[] headers, buffers;
        AutoResetEvent ready;
        Thread thread;
        volatile bool running;
        bool openFailed;
        float[] mix;
        float master;
        volatile bool gameMuted;
        int lastTick = Environment.TickCount;
        /// <summary>First waveOutWrite error on the mixing thread, or 0; added to Messages once by Update.</summary>
        volatile int writeError;
        bool writeErrorReported;

        /// <summary>Files that failed to load, and why; each once.</summary>
        public readonly List<string> Messages = new List<string>();

        public ScriptAudio(string folder)
        {
            this.folder = folder;
        }

        /// <summary>The sound in folder/name.wav, or null when it's missing or unreadable.</summary>
        public SoundClip Load(string name)
        {
            if (clips.TryGetValue(name, out SoundClip clip))
            {
                return clip;
            }
            if (failed.Contains(name))
            {
                return null;
            }
            string path = Path.Combine(folder, name + ".wav");
            try
            {
                clip = new SoundClip(name, ReadWav(path));
                clips[name] = clip;
                return clip;
            }
            catch (Exception e)
            {
                failed.Add(name);
                Messages.Add(name + ".wav: " + (e is FileNotFoundException || e is DirectoryNotFoundException ? "not found" : e.Message));
                return null;
            }
        }

        /// <summary>Starts clip, faded in over RampTime; null when there's no clip or no audio device.</summary>
        public SoundVoice Play(SoundClip clip, bool loop, float volume)
        {
            if (clip == null || !Open())
            {
                return null;
            }
            var voice = new SoundVoice(clip, loop, Clamp01(volume));
            lock (sync)
            {
                voices.Add(voice);
            }
            return voice;
        }

        /// <summary>Fades voice out over seconds, then drops it.</summary>
        public void Stop(SoundVoice voice, float seconds)
        {
            if (voice == null)
            {
                return;
            }
            lock (sync)
            {
                voice.Stopping = true;
                voice.Target = 0f;
                voice.Step = 1f / (Math.Max(RampTime, seconds) * Rate);
            }
        }

        /// <summary>Moves voice's volume to volume over RampTime.</summary>
        public void SetVolume(SoundVoice voice, float volume)
        {
            if (voice == null)
            {
                return;
            }
            lock (sync)
            {
                if (!voice.Stopping)
                {
                    voice.Target = Clamp01(volume);
                    voice.Step = 1f / (RampTime * Rate);
                }
            }
        }

        /// <summary>Checks for the pause menu, a paused game, a faded-out screen, and cutscenes. Call every tick.</summary>
        public void Update()
        {
            lastTick = Environment.TickCount;
            gameMuted = Function.Call<bool>(Hash.IS_PAUSE_MENU_ACTIVE) || Game.IsPaused
                || Function.Call<bool>(Hash.IS_SCREEN_FADED_OUT) || Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE);
            if (writeError != 0 && !writeErrorReported)
            {
                writeErrorReported = true;
                Messages.Add("audio device: waveOutWrite error " + writeError);
            }
        }

        bool Open()
        {
            if (device != IntPtr.Zero)
            {
                return true;
            }
            if (openFailed)
            {
                return false;
            }
            var format = new WaveFormatEx
            {
                wFormatTag = 1,
                nChannels = 2,
                nSamplesPerSec = Rate,
                wBitsPerSample = 16,
                nBlockAlign = 4,
                nAvgBytesPerSec = Rate * 4,
            };
            ready = new AutoResetEvent(false);
            int result = waveOutOpen(out device, WaveMapper, ref format, ready.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CallbackEvent);
            if (result != 0)
            {
                device = IntPtr.Zero;
                openFailed = true;
                Messages.Add("audio device: waveOutOpen error " + result);
                ready.Dispose();
                return false;
            }
            mix = new float[BufferFrames * 2];
            headers = new IntPtr[BufferCount];
            buffers = new IntPtr[BufferCount];
            int headerSize = Marshal.SizeOf(typeof(WaveHeader));
            for (int i = 0; i < BufferCount; i++)
            {
                buffers[i] = Marshal.AllocHGlobal(BufferFrames * 4);
                headers[i] = Marshal.AllocHGlobal(headerSize);
                var header = new WaveHeader { lpData = buffers[i], dwBufferLength = (uint)(BufferFrames * 4) };
                Marshal.StructureToPtr(header, headers[i], false);
                int prepared = waveOutPrepareHeader(device, headers[i], (uint)headerSize);
                if (prepared != 0)
                {
                    Messages.Add("audio device: waveOutPrepareHeader error " + prepared);
                    Release(i);
                    openFailed = true;
                    return false;
                }
            }
            running = true;
            thread = new Thread(MixLoop) { IsBackground = true, Name = "DriftPhysicsV audio", Priority = ThreadPriority.Highest };
            thread.Start();
            return true;
        }

        void MixLoop()
        {
            int headerSize = Marshal.SizeOf(typeof(WaveHeader));
            int flagsOffset = (int)Marshal.OffsetOf(typeof(WaveHeader), "dwFlags");
            var pcm = new short[BufferFrames * 2];
            // Every buffer starts out free; afterwards the device hands each back when it's done.
            var free = new bool[BufferCount];
            for (int i = 0; i < BufferCount; i++)
            {
                free[i] = true;
            }
            while (running)
            {
                for (int i = 0; i < BufferCount && running; i++)
                {
                    if (!free[i] && (Marshal.ReadInt32(headers[i], flagsOffset) & WhdrDone) == 0)
                    {
                        continue;
                    }
                    Fill(pcm);
                    Marshal.Copy(pcm, 0, buffers[i], pcm.Length);
                    int result = waveOutWrite(device, headers[i], (uint)headerSize);
                    // A refused buffer is written again on the next pass.
                    free[i] = result != 0;
                    if (result != 0 && writeError == 0)
                    {
                        writeError = result;
                    }
                }
                ready.WaitOne(50);
            }
        }

        /// <summary>Mixes the next buffer of every voice.</summary>
        void Fill(short[] pcm)
        {
            Array.Clear(mix, 0, mix.Length);
            bool muted = gameMuted || Environment.TickCount - lastTick > TickTimeoutMs || !GameInForeground();
            float masterStep = 1f / (MuteTime * Rate);
            float masterTarget = muted ? 0f : 1f;
            lock (sync)
            {
                foreach (SoundVoice v in voices)
                {
                    float[] src = v.Clip.Samples;
                    int frames = v.Clip.Frames;
                    float m = master;
                    for (int f = 0; f < BufferFrames; f++)
                    {
                        if (v.Position >= frames)
                        {
                            if (!v.Loop)
                            {
                                v.Done = true;
                                break;
                            }
                            v.Position = 0;
                        }
                        v.Gain = v.Gain < v.Target ? Math.Min(v.Target, v.Gain + v.Step) : Math.Max(v.Target, v.Gain - v.Step);
                        m = m < masterTarget ? Math.Min(masterTarget, m + masterStep) : Math.Max(masterTarget, m - masterStep);
                        float g = v.Gain * m;
                        mix[2 * f] += src[2 * v.Position] * g;
                        mix[2 * f + 1] += src[2 * v.Position + 1] * g;
                        v.Position++;
                    }
                    if (v.Stopping && v.Gain <= 0f)
                    {
                        v.Done = true;
                    }
                }
                voices.RemoveAll(v => v.Done);
                master = Approach(master, masterTarget, masterStep * BufferFrames);
            }
            for (int i = 0; i < pcm.Length; i++)
            {
                pcm[i] = (short)(Limit(mix[i]) * 32767f);
            }
        }

        bool GameInForeground()
        {
            IntPtr window = GetForegroundWindow();
            return window != IntPtr.Zero && GetWindowThreadProcessId(window, out int pid) != 0 && pid == processId;
        }

        public void Dispose()
        {
            if (device == IntPtr.Zero)
            {
                return;
            }
            running = false;
            ready.Set();
            thread.Join(500);
            _ = waveOutReset(device);
            Release(BufferCount);
            lock (sync)
            {
                voices.Clear();
            }
        }

        /// <summary>Unprepares the first prepared headers, frees the buffers, and closes the device; errors are ignored.</summary>
        void Release(int prepared)
        {
            int headerSize = Marshal.SizeOf(typeof(WaveHeader));
            for (int i = 0; i < BufferCount; i++)
            {
                if (i < prepared)
                {
                    _ = waveOutUnprepareHeader(device, headers[i], (uint)headerSize);
                }
                Marshal.FreeHGlobal(headers[i]);
                Marshal.FreeHGlobal(buffers[i]);
            }
            _ = waveOutClose(device);
            device = IntPtr.Zero;
            ready.Dispose();
        }

        /// <summary>A 16-bit PCM WAV file, mono or stereo, as stereo samples at Rate.</summary>
        static float[] ReadWav(string path)
        {
            using (var reader = new BinaryReader(File.OpenRead(path)))
            {
                if (new string(reader.ReadChars(4)) != "RIFF")
                {
                    throw new InvalidDataException("not a WAV file");
                }
                reader.ReadInt32();
                if (new string(reader.ReadChars(4)) != "WAVE")
                {
                    throw new InvalidDataException("not a WAV file");
                }
                int channels = 0, rate = 0, bits = 0;
                byte[] data = null;
                while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
                {
                    string id = new string(reader.ReadChars(4));
                    int size = reader.ReadInt32();
                    long next = reader.BaseStream.Position + size + (size & 1);
                    if (id == "fmt ")
                    {
                        int tag = reader.ReadInt16();
                        channels = reader.ReadInt16();
                        rate = reader.ReadInt32();
                        reader.ReadInt32();
                        reader.ReadInt16();
                        bits = reader.ReadInt16();
                        if (tag != 1 && tag != -2)
                        {
                            throw new InvalidDataException("not PCM");
                        }
                    }
                    else if (id == "data")
                    {
                        data = reader.ReadBytes(size);
                    }
                    reader.BaseStream.Position = Math.Min(next, reader.BaseStream.Length);
                }
                if (data == null || bits != 16 || (channels != 1 && channels != 2) || rate <= 0)
                {
                    throw new InvalidDataException("needs 16-bit PCM, mono or stereo");
                }
                int frames = data.Length / (2 * channels);
                var stereo = new float[frames * 2];
                for (int f = 0; f < frames; f++)
                {
                    float left = BitConverter.ToInt16(data, 2 * f * channels) / 32768f;
                    float right = channels == 2 ? BitConverter.ToInt16(data, 2 * f * channels + 2) / 32768f : left;
                    stereo[2 * f] = left;
                    stereo[2 * f + 1] = right;
                }
                return rate == Rate ? stereo : Resample(stereo, rate);
            }
        }

        /// <summary>Linear resampling of stereo samples from rate to Rate.</summary>
        static float[] Resample(float[] stereo, int rate)
        {
            int frames = stereo.Length / 2;
            int outFrames = (int)((long)frames * Rate / rate);
            var output = new float[outFrames * 2];
            double ratio = (double)rate / Rate;
            for (int f = 0; f < outFrames; f++)
            {
                double x = f * ratio;
                int i = (int)x;
                float t = (float)(x - i);
                int j = Math.Min(i + 1, frames - 1);
                output[2 * f] = stereo[2 * i] + (stereo[2 * j] - stereo[2 * i]) * t;
                output[2 * f + 1] = stereo[2 * i + 1] + (stereo[2 * j + 1] - stereo[2 * i + 1]) * t;
            }
            return output;
        }

        /// <summary>Unchanged up to LimitKnee, then compressed smoothly toward 1.</summary>
        static float Limit(float s)
        {
            float a = Math.Abs(s);
            if (a <= LimitKnee)
            {
                return s;
            }
            float range = 1f - LimitKnee;
            float limited = LimitKnee + range * (float)Math.Tanh((a - LimitKnee) / range);
            return s < 0f ? -limited : limited;
        }

        static float Approach(float value, float target, float step)
        {
            return value < target ? Math.Min(target, value + step) : Math.Max(target, value - step);
        }

        static float Clamp01(float x) => x < 0f ? 0f : x > 1f ? 1f : x;

        // winmm

        const uint WaveMapper = 0xFFFFFFFF;
        const uint CallbackEvent = 0x00050000;
        const int WhdrDone = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        struct WaveFormatEx
        {
            public short wFormatTag;
            public short nChannels;
            public int nSamplesPerSec;
            public int nAvgBytesPerSec;
            public short nBlockAlign;
            public short wBitsPerSample;
            public short cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WaveHeader
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [DllImport("winmm.dll")]
        static extern int waveOutOpen(out IntPtr hwo, uint uDeviceID, ref WaveFormatEx pwfx, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);

        [DllImport("winmm.dll")]
        static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);

        [DllImport("winmm.dll")]
        static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);

        [DllImport("winmm.dll")]
        static extern int waveOutWrite(IntPtr hwo, IntPtr pwh, uint cbwh);

        [DllImport("winmm.dll")]
        static extern int waveOutReset(IntPtr hwo);

        [DllImport("winmm.dll")]
        static extern int waveOutClose(IntPtr hwo);

        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int processId);
    }
}
