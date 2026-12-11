"""Checks the dash cam's Mount motion outside the game: DriftPhysicsV's own code, run by mount_check on set paths.

usage: check.py [preset] [fps ...]
       check.py calibrate <comma.json> [preset] [Name=value ...]
       check.py compare <segment.json ...> [preset] [Name=value ...]

The first form takes preset Road or Track, default Road; fps defaults to 30, 60, and 144. Prints, for each frame rate:
- cruise: camera rotation rate against the car in each band at 50 km/h, deg/s
- dirt and air: vibration against cruise
- brake and turn: mount's lean during the maneuver against the steady lean of Lever times the acceleration over the
  mount's frequency squared
- bump: largest pitch against the car after it
- teleport: largest angle against the car after it
Brake, turn, bump, and teleport run without the road's motion.
- rear: vibration against cruise

calibrate compares cruise with comma2k19's gyro, from comma.py vibration's out.json, at each speed band's mean speed:
rms in each band, deg/s, pitch, roll, and yaw. It fits Roughness, CrossShare, and YawShare to FIT_BAND on the bands
in FIT_SPEEDS; yaw's band leaves out the driver's own steering, starting from the code's numbers or Name=value, and prints the fit. Name=value as in mount_check.

compare prints, for each segment summary from track.py measure, the clip's vibration and cruise's at the segment's
speed, in each band, deg/s, pitch, roll, and yaw.

Needs NumPy and the .NET SDK.
"""
import json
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
AXES = ("pitch", "roll", "yaw")
CRUISE = 50
# Calibration: frame rate, s left out at the start, speed bands fit, and the band fit, Hz.
CAL_FPS, SETTLE = 120, 2.0
FIT_SPEEDS = ("5-40", "40-70", "70-90")
FIT_BAND = {"pitch": (0.5, 4.0), "roll": (0.5, 4.0), "yaw": (1.5, 4.0)}
# Code's numbers, the fit's starting point.
START = {"Roughness": 21.0, "CrossShare": 3.2, "YawShare": 0.23}


def run(scenario, preset, fps, out, speed=CRUISE, extra=()):
    path = os.path.join(out, f"{scenario}-{fps}-{speed:g}.csv")
    subprocess.run([EXE, scenario, preset, str(fps), f"{speed:g}", path, *extra], check=True)
    return np.genfromtxt(path, delimiter=",", names=True)


def band_rms(x, fps, bands=BANDS):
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
    return [math.sqrt(psd[(freq >= lo) & (freq < hi)].sum() * freq[1]) for lo, hi in bands]


def rates(d, fps, start=0.0, end=None):
    sel = (d["t"] >= start) & (d["t"] < (end if end is not None else d["t"][-1] + 1))
    return {axis: np.gradient(d["rel_" + axis][sel]) * fps for axis in AXES}


def total(rate):
    return float(np.sqrt(np.mean((rate - rate.mean()) ** 2)))


def build():
    subprocess.run(["dotnet", "build", "-c", "Release", "-v", "q", "-nologo", PROJECT], check=True,
                   stdout=subprocess.DEVNULL)


def scenarios(preset, rates_list):
    subprocess.run([EXE, "euler"], check=True)
    still = ["Scale=0"]
    with tempfile.TemporaryDirectory() as out:
        for fps in rates_list:
            print(f"\n{preset} at {fps} fps")
            cruise = rates(run("cruise", preset, fps, out), fps, SETTLE)
            for axis in AXES:
                print(f"  cruise {axis:5s} deg/s by band: " +
                      ", ".join(f"{v:.2f}" for v in band_rms(cruise[axis], fps)))
            base = total(cruise["pitch"])
            dirt = rates(run("dirt", preset, fps, out), fps, SETTLE)
            print(f"  dirt / cruise, pitch rate rms: {total(dirt['pitch']) / base:.2f}")
            air = rates(run("air", preset, fps, out), fps, 2.5, 3.5)
            print(f"  air / cruise, pitch rate rms: {total(air['pitch']) / base:.2f}")
            rear = rates(run("rear", preset, fps, out), fps, SETTLE)
            print(f"  rear / cruise, pitch rate rms: {total(rear['pitch']) / base:.2f}")

            brake = run("brake", preset, fps, out, extra=still)
            sel = (brake["t"] > 3.0) & (brake["t"] < 4.0)
            print(f"  brake: mean pitch {brake['rel_pitch'][sel].mean():+.3f} deg, expected {brake['lean_pitch'][0]:+.3f}")
            turn = run("turn", preset, fps, out, extra=still)
            sel = turn["t"] > 4.0
            print(f"  turn: mean roll {turn['rel_roll'][sel].mean():+.3f} deg, expected {turn['lean_roll'][0]:+.3f}")
            bump = run("bump", preset, fps, out, extra=still)
            sel = bump["t"] > 2.0
            print(f"  bump: largest pitch {np.abs(bump['rel_pitch'][sel]).max():.3f} deg")
            tele = run("teleport", preset, fps, out, extra=still)
            sel = tele["t"] > 1.9
            worst = max(np.abs(tele["rel_" + a][sel]).max() for a in AXES)
            print(f"  teleport: largest angle after {worst:.3f} deg")


def model_bands(preset, speed, params, out, bands):
    extra = [f"{k}={','.join(f'{x:g}' for x in v) if isinstance(v, list) else f'{v:g}'}" for k, v in params.items()]
    r = rates(run("cruise", preset, CAL_FPS, out, speed, extra), CAL_FPS, SETTLE)
    return {axis: np.degrees(band_rms(np.radians(r[axis]), CAL_FPS, bands)) for axis in AXES}


def fit_total(rms, bands, axis):
    lo_fit, hi_fit = FIT_BAND[axis]
    sel = [i for i, (lo, hi) in enumerate(bands) if lo >= lo_fit and hi <= hi_fit]
    return math.sqrt(sum(rms[i] ** 2 for i in sel))


def parse_params(overrides, params):
    for arg in overrides:
        name, value = arg.split("=")
        params[name] = [float(v) for v in value.split(",")] if "," in value else float(value)
    return params


def calibrate(path, preset, overrides):
    data = json.load(open(path))
    bands = [tuple(b) for b in data["bands"]]
    speeds = data["speeds"]
    params = parse_params(overrides, dict(START))
    target = {axis: np.mean([fit_total(speeds[s][axis], bands, axis) for s in FIT_SPEEDS]) for axis in AXES}
    with tempfile.TemporaryDirectory() as out:
        for _ in range(4):
            model = {axis: np.mean([fit_total(model_bands(preset, speeds[s]["speed"], params, out, bands)[axis], bands, axis)
                                    for s in FIT_SPEEDS]) for axis in AXES}
            pitch, roll, yaw = (target[a] / model[a] for a in AXES)
            params["Roughness"] *= pitch ** 2
            params["CrossShare"] *= roll / pitch
            params["YawShare"] *= yaw / roll
            print(f"gyro / model: pitch {pitch:.2f}, roll {roll:.2f}, yaw {yaw:.2f}")
        print("\n" + ", ".join(f"{k} = {v if isinstance(v, list) else round(v, 3)}" for k, v in params.items()))
        print("bands, Hz: " + ", ".join(f"{lo:g}-{hi:g}" for lo, hi in bands))
        for key in sorted(speeds, key=lambda k: int(k.split("-")[0])):
            row = speeds[key]
            model = model_bands(preset, row["speed"], params, out, bands)
            print(f"{key} km/h, at {row['speed']:.0f}")
            for axis in AXES:
                print(f"  {axis:5s} gyro : " + ", ".join(f"{v:.3f}" for v in row[axis]))
                print(f"  {axis:5s} model: " + ", ".join(f"{v:.3f}" for v in model[axis]))


def compare(paths, preset, overrides):
    params = parse_params(overrides, {})
    with tempfile.TemporaryDirectory() as out:
        for path in paths:
            clip = json.load(open(path))
            speed = clip["segment"]["speed"]
            model = model_bands(preset, speed, params, out, BANDS)
            print(f"{os.path.basename(path)}, {speed:g} km/h; bands, Hz: " +
                  ", ".join(f"{lo:g}-{hi:g}" for lo, hi in BANDS))
            for axis in AXES:
                print(f"  {axis:5s} clip : " + ", ".join(f"{v:.2f}" for v in clip["vibration"][axis]))
                print(f"  {axis:5s} model: " + ", ".join(f"{v:.2f}" for v in model[axis]))


def main():
    args = sys.argv[1:]
    build()
    if args and args[0] == "calibrate":
        preset = args[2] if len(args) > 2 and "=" not in args[2] else "Road"
        calibrate(args[1], preset, [a for a in args[2:] if "=" in a])
        return
    if args and args[0] == "compare":
        paths = [a for a in args[1:] if a.endswith(".json")]
        presets = [a for a in args[1:] if not a.endswith(".json") and "=" not in a]
        compare(paths, presets[0] if presets else "Road", [a for a in args[1:] if "=" in a])
        return
    preset = args.pop(0) if args and not args[0].isdigit() else "Road"
    scenarios(preset, [int(a) for a in args] or [30, 60, 144])


if __name__ == "__main__":
    main()
