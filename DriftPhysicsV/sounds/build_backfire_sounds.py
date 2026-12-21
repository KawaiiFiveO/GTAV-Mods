"""Writes the exhaust backfire's sound files from the recordings in references/misfire2/.

usage: build_backfire_sounds.py [source_dir]

source_dir defaults to references/misfire2/ at the workspace root. Writes 48 kHz, 16-bit mono WAV files next to this
script; <tone> is bright, from the player recordings, or soft, from the rival ones, with less treble:
  backfire_pop_<n>.wav                  Normal: one pop, for both tones
  backfire_burst_<tone>_<hits><v>.wav   Antilag: a burst of 1 to 3 bangs, in variants a and b
  backfire_step_<tone>_<n>.wav          2-step: the single bang, cut short

Variants differ in speed. Each file starts at its first hit; the times of a burst's hits are printed. Needs NumPy and
SciPy.
"""

import sys
import wave
from pathlib import Path

import numpy as np
from scipy.signal import butter, resample, sosfilt

RATE = 48000
HERE = Path(__file__).resolve().parent
DEFAULT_SOURCES = HERE.parent.parent / "references" / "misfire2"
LEAD = 0.001  # s kept before the first hit
TONES = {"bright": "player", "soft": "rival"}
POP_SPEEDS, BURST_SPEEDS = (1.0, 1.09), {"a": 1.0, "b": 1.1}
STEP_SPEEDS, STEP_LENGTH = (0.94, 0.98, 1.0, 1.03, 1.07, 1.11), 0.24
# Hits in a burst are at least this far apart, s; a bang's own second knock comes 0.03 s after it.
HIT_GAP = 0.08


def load(path):
    with wave.open(str(path)) as w:
        if w.getsampwidth() != 2 or w.getnchannels() != 1:
            sys.exit(f"{path}: 16-bit mono only")
        return np.frombuffer(w.readframes(w.getnframes()), dtype="<i2") / 32768.0, w.getframerate()


def save(path, x):
    data = np.clip(np.round(x * 32767), -32768, 32767).astype("<i2")
    with wave.open(str(path), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(RATE)
        w.writeframes(data.tobytes())


def hits(x, count):
    """Times of the count sharpest clicks above 5 kHz, s, in order: the 2 ms after each against the 8 ms before."""
    high = sosfilt(butter(4, 5000, "highpass", fs=RATE, output="sos"), np.pad(x, (RATE // 100, 0))) ** 2
    total = np.concatenate([[0], np.cumsum(high + 1e-6)])
    short, long = RATE // 500, RATE // 125
    at = np.arange(long, len(total) - short)
    rise = (total[at + short] - total[at]) / short / ((total[at] - total[at - long]) / long)
    found = []
    for i in at[np.argsort(-rise)] - RATE // 100:
        if all(abs(i - j) > HIT_GAP * RATE for j in found):
            found.append(int(i))
            if len(found) == count:
                break
    return [max(0, i) / RATE for i in sorted(found)]


def clip(path, speed=1.0, length=None):
    """A recording from its first hit, at a speed, up to where it is silent or to length, s, with a fade out."""
    x, rate = load(path)
    x = resample(x, int(round(len(x) * RATE / rate / speed)))
    x = x[max(0, int(np.argmax(np.abs(x) > 0.1)) - int(LEAD * RATE)):]
    loud = np.flatnonzero(np.abs(x) > 0.002)
    x = x[:min(loud[-1] + 1, int(length * RATE) if length else len(x))].copy()
    fade = int((0.5 * length if length else 0.02) * RATE)
    x[-fade:] *= np.cos(np.linspace(0, np.pi / 2, fade)) ** 2
    return x / np.abs(x).max() * 0.97


def build(src=DEFAULT_SOURCES):
    """Every sound by name, and the hits of each burst, s."""
    made, times = {}, {}
    for s, speed in enumerate(POP_SPEEDS):
        for i in range(3):
            made[f"pop_{3 * s + i + 1}"] = clip(src / f"afterfire_0{i + 1}.wav", speed)
    for tone, name in TONES.items():
        for count in (1, 2, 3):
            for variant, speed in BURST_SPEEDS.items():
                key = f"burst_{tone}_{count}{variant}"
                made[key] = clip(src / f"missfiresys_{name}_0{count}.wav", speed)
                times[key] = hits(made[key], count)
        for i, speed in enumerate(STEP_SPEEDS):
            made[f"step_{tone}_{i + 1}"] = clip(src / f"missfiresys_{name}_01.wav", speed, STEP_LENGTH)
    return made, times


def main():
    made, times = build(Path(sys.argv[1]) if len(sys.argv) > 1 else DEFAULT_SOURCES)
    for name, x in made.items():
        save(HERE / f"backfire_{name}.wav", x)
        print(f"backfire_{name}.wav: {len(x) / RATE:.3f} s" + (", hits at " + ", ".join(f"{t:.3f}" for t in times[name]) if name in times else ""))


if __name__ == "__main__":
    main()
