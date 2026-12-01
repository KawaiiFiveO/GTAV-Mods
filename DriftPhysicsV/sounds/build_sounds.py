"""Writes DriftPhysicsV's sound files from the sources in references/sfx/.

Usage: python DriftPhysicsV/sounds/build_sounds.py [source_dir]

source_dir defaults to references/sfx/ at the workspace root. Writes 48 kHz, 16-bit stereo WAV files next to this
script: nitro_start.wav, nitro_loop.wav, nitro_end.wav, and rev_beep.wav. Needs numpy and scipy.
"""

import sys
import wave
from pathlib import Path

import numpy as np
from scipy.signal import resample

RATE = 48000
HERE = Path(__file__).resolve().parent
DEFAULT_SOURCES = HERE.parent.parent / "references" / "sfx"


def load(path):
    """Samples as float frames × channels, and the sample rate."""
    with wave.open(str(path)) as w:
        if w.getsampwidth() != 2:
            sys.exit(f"{path}: 16-bit PCM only")
        data = np.frombuffer(w.readframes(w.getnframes()), dtype="<i2")
        return data.reshape(-1, w.getnchannels()).astype(np.float64) / 32768.0, w.getframerate()


def save(name, frames):
    if frames.shape[1] == 1:
        frames = np.repeat(frames, 2, axis=1)
    data = np.clip(np.round(frames * 32767.0), -32768, 32767).astype("<i2")
    with wave.open(str(HERE / name), "wb") as w:
        w.setnchannels(2)
        w.setsampwidth(2)
        w.setframerate(RATE)
        w.writeframes(data.tobytes())
    print(f"{name}: {len(frames) / RATE:.3f} s")


def fade_out(frames, seconds):
    n = min(len(frames), int(seconds * RATE))
    out = frames.copy()
    out[len(out) - n:] *= np.linspace(1.0, 0.0, n)[:, None]
    return out


def trim_silence(frames, threshold=10 ** (-60 / 20)):
    """Frames up to the last one above threshold."""
    loud = np.nonzero(np.abs(frames).max(axis=1) > threshold)[0]
    return frames[: loud[-1] + 1] if len(loud) else frames


def crossfade_loop(frames, loop_length, fade, equal_power):
    """
    A loop of loop_length frames whose end fades into its start: the frames after loop_length are mixed into the
    loop's last fade frames, over the source's first fade frames. Needs loop_length + fade frames.
    """
    t = np.linspace(0.0, 1.0, fade, endpoint=False)[:, None]
    fade_in, fade_away = (np.sqrt(t), np.sqrt(1.0 - t)) if equal_power else (t, 1.0 - t)
    out = frames[fade:loop_length + fade].copy()
    out[loop_length - fade:] = frames[loop_length:loop_length + fade] * fade_away + frames[:fade] * fade_in
    return out


def nitro_start(src):
    frames, rate = load(src / "nitro_start_source.wav")
    assert rate == RATE
    save("nitro_start.wav", fade_out(trim_silence(frames), 0.01))


def nitro_loop(src):
    frames, rate = load(src / "nitro_loop_source.wav")
    assert rate == RATE
    fade = RATE // 2
    save("nitro_loop.wav", crossfade_loop(frames, len(frames) - fade, fade, equal_power=True))


def nitro_end(src):
    frames, rate = load(src / "nitro_end_source.wav")
    assert rate == RATE
    save("nitro_end.wav", fade_out(frames[: int(1.5 * RATE)], 0.2))


def rev_beep(src):
    frames, rate = load(src / "rev_beep_source.wav")
    # Loop length: the cut, near the end, where the tone lines up best with its start.
    probe = 256
    first = frames[:probe, 0]
    candidates = range(len(frames) // 2, len(frames) - probe)
    cut = min(candidates, key=lambda n: np.sum((frames[n:n + probe, 0] - first) ** 2))
    fade = 64
    loop = crossfade_loop(frames, cut, fade, equal_power=False)
    # FFT resampling treats the loop as periodic, so the seam stays seamless.
    save("rev_beep.wav", resample(loop, int(round(len(loop) * RATE / rate)), axis=0))


def main():
    src = Path(sys.argv[1]) if len(sys.argv) > 1 else DEFAULT_SOURCES
    nitro_start(src)
    nitro_loop(src)
    nitro_end(src)
    rev_beep(src)


if __name__ == "__main__":
    main()
