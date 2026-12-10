"""Checks the dash cam's Mount motion outside the game: DriftPhysicsV's own code, run by mount_check on set paths.

usage: check.py [preset] [fps ...]

preset is Road or Track, default Road; fps defaults to 30, 60, and 144. Prints, for each frame rate:
- cruise: camera rotation rate against the car in each band, deg/s, beside the preset's vibration
- dirt and air: vibration against cruise
- brake and turn: mount's lean during the maneuver against the steady lean of Lever times the acceleration over the
  mount's frequency squared
- bump: largest pitch against the car after it
- teleport: largest angle against the car after it
- rear: vibration against cruise

Needs NumPy and the .NET SDK.
"""
import math
import os
import subprocess
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.path.join(HERE, "mount_check")
EXE = os.path.join(PROJECT, "bin", "Release", "mount_check.exe")
BANDS = [(0.5, 1), (1, 2), (2, 4), (4, 8), (8, 16), (16, 30)]


def run(scenario, preset, fps, out):
    path = os.path.join(out, f"{scenario}-{fps}.csv")
    subprocess.run([EXE, scenario, preset, str(fps), path], check=True)
    return np.genfromtxt(path, delimiter=",", names=True)


def band_rms(x, fps):
    n = min(len(x), int(fps * 4))
    win = np.hanning(n)
    psd = np.zeros(n // 2 + 1)
    count = 0
    for s in range(0, len(x) - n + 1, n // 2):
        seg = x[s:s + n] - x[s:s + n].mean()
        psd += np.abs(np.fft.rfft(seg * win)) ** 2
        count += 1
    psd /= count * fps * (win ** 2).sum() / 2
    freq = np.fft.rfftfreq(n, 1 / fps)
    return [math.sqrt(psd[(freq >= lo) & (freq < hi)].sum() * freq[1]) for lo, hi in BANDS]


def rates(d, fps, start=0.0, end=None):
    sel = (d["t"] >= start) & (d["t"] < (end if end is not None else d["t"][-1] + 1))
    return {axis: np.gradient(d["rel_" + axis][sel]) * fps for axis in ("pitch", "roll", "yaw")}


def total(rate):
    return float(np.sqrt(np.mean((rate - rate.mean()) ** 2)))


def main():
    args = sys.argv[1:]
    preset = args.pop(0) if args and not args[0].isdigit() else "Road"
    rates_list = [int(a) for a in args] or [30, 60, 144]
    subprocess.run(["dotnet", "build", "-c", "Release", "-v", "q", "-nologo", PROJECT], check=True,
                   stdout=subprocess.DEVNULL)
    subprocess.run([EXE, "euler"], check=True)
    with tempfile.TemporaryDirectory() as out:
        for fps in rates_list:
            print(f"\n{preset} at {fps} fps")
            cruise = rates(run("cruise", preset, fps, out), fps, 2.0)
            for axis in ("pitch", "roll", "yaw"):
                print(f"  cruise {axis:5s} deg/s by band: " +
                      ", ".join(f"{v:.2f}" for v in band_rms(cruise[axis], fps)))
            base = total(cruise["pitch"])
            dirt = rates(run("dirt", preset, fps, out), fps, 2.0)
            print(f"  dirt / cruise, pitch rate rms: {total(dirt['pitch']) / base:.2f}")
            air = rates(run("air", preset, fps, out), fps, 2.5, 3.5)
            print(f"  air / cruise, pitch rate rms: {total(air['pitch']) / base:.2f}")
            rear = rates(run("rear", preset, fps, out), fps, 2.0)
            print(f"  rear / cruise, pitch rate rms: {total(rear['pitch']) / base:.2f}")

            brake = run("brake", preset, fps, out)
            sel = (brake["t"] > 3.0) & (brake["t"] < 4.0)
            print(f"  brake: mean pitch {brake['rel_pitch'][sel].mean():+.3f} deg, expected {brake['lean_pitch'][0]:+.3f}")
            turn = run("turn", preset, fps, out)
            sel = turn["t"] > 4.0
            print(f"  turn: mean roll {turn['rel_roll'][sel].mean():+.3f} deg, expected {turn['lean_roll'][0]:+.3f}")
            bump = run("bump", preset, fps, out)
            sel = bump["t"] > 2.0
            print(f"  bump: largest pitch {np.abs(bump['rel_pitch'][sel]).max():.3f} deg")
            tele = run("teleport", preset, fps, out)
            sel = tele["t"] > 1.9
            worst = max(np.abs(tele["rel_" + a][sel]).max() for a in ("pitch", "roll", "yaw"))
            print(f"  teleport: largest angle after {worst:.3f} deg")


if __name__ == "__main__":
    main()
