"""Road vibration from comma2k19's gyro, and track.py checked against it.

usage: comma.py vibration <chunk_dir> [out.json]
       comma.py check <segment_dir> [...]

comma2k19 is at https://github.com/commaai/comma2k19. A segment is one minute of a route, in a folder of its own;
7-Zip writes `_` for the `|` in route folder names.

vibration prints camera rotation rate in each of BANDS, rms, deg/s, by speed band, from windows of steady speed:
median over windows, for pitch, roll, and yaw. With out.json, writes the same for check.py calibrate.

check runs track.py's far-scene tracking on each segment's video and compares it with the gyro: correlation, and rms
in each band up to the video's limit, for pitch, roll, and yaw.
"""
import json
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import track  # noqa: E402

# Road-facing camera: 1164x874, focal length 910 px.
FOCAL = 910.0
VIDEO_WIDTH = 1164
FPS = 20.0
# Top of the hood in frame, as a fraction of its height.
HOOD_TOP = 0.72
BANDS = [(0.5, 1), (1, 1.5), (1.5, 2), (2, 3), (3, 4), (4, 6), (6, 8), (8, 12), (12, 16), (16, 30)]
SPEEDS = [(5, 40), (40, 70), (70, 90), (90, 110), (110, 130)]
WINDOW = 10.0
# Speed range within a window for it to count as steady, km/h.
STEADY = 12.0
# Gyro axes: x forward, y right, z down. Camera pitch up is +y, roll right side down +x, and yaw right +z.
AXES = {"pitch": 1, "roll": 0, "yaw": 2}


def load(seg, name):
    return np.load(os.path.join(seg, name), allow_pickle=False)


def segments(chunk):
    for route in sorted(os.listdir(chunk)):
        path = os.path.join(chunk, route)
        if os.path.isdir(path):
            for seg in sorted(os.listdir(path), key=lambda s: int(s) if s.isdigit() else -1):
                yield os.path.join(path, seg)


def band_rms(x, fs, bands=BANDS):
    """Rms of x in each band, by Welch's method with 4 s windows; 0 for a band past fs / 2."""
    n = min(len(x), int(fs * 4))
    win = np.hanning(n)
    psd = np.zeros(n // 2 + 1)
    count = 0
    for s in range(0, len(x) - n + 1, n // 2):
        seg = x[s:s + n] - x[s:s + n].mean()
        psd += np.abs(np.fft.rfft(seg * win)) ** 2
        count += 1
    psd /= count * fs * (win ** 2).sum() / 2
    freq = np.fft.rfftfreq(n, 1 / fs)
    return [float(math.sqrt(psd[(freq >= lo) & (freq < hi)].sum() * freq[1])) if hi <= fs / 2 else 0.0
            for lo, hi in bands]


def vibration(chunk, out=None):
    table = {}
    for seg in segments(chunk):
        gt, gv = load(seg, "processed_log/IMU/gyro/t"), load(seg, "processed_log/IMU/gyro/value")
        st, sv = load(seg, "processed_log/CAN/speed/t"), load(seg, "processed_log/CAN/speed/value").ravel() * 3.6
        fs = (len(gt) - 1) / (gt[-1] - gt[0])
        t0 = gt[0]
        while t0 + WINDOW <= gt[-1]:
            g = (gt >= t0) & (gt < t0 + WINDOW)
            v = sv[(st >= t0) & (st < t0 + WINDOW)]
            t0 += WINDOW
            if len(v) == 0 or v.max() - v.min() > STEADY or g.sum() < fs * WINDOW * 0.9:
                continue
            band = next((b for b in SPEEDS if b[0] <= v.mean() < b[1]), None)
            if band is None:
                continue
            entry = table.setdefault(f"{band[0]}-{band[1]}", {"speeds": [], "fs": [], **{a: [] for a in AXES}})
            entry["speeds"].append(float(v.mean()))
            entry["fs"].append(fs)
            for name, axis in AXES.items():
                entry[name].append(band_rms(gv[g, axis], fs))
    result = {"bands": BANDS, "speeds": {}}
    for key, entry in table.items():
        fs = np.array(entry["fs"])
        row = {"windows": len(fs), "speed": float(np.mean(entry["speeds"]))}
        for name in AXES:
            values = np.degrees(np.array(entry[name]))
            # Bands past 10 Hz only from windows with the 100 Hz gyro.
            row[name] = [float(np.median(values[(fs >= 2 * hi) if hi > 10 else slice(None), i]))
                         if np.any(fs >= 2 * hi) else 0.0 for i, (lo, hi) in enumerate(BANDS)]
        result["speeds"][key] = row
    print("bands, Hz: " + ", ".join(f"{lo:g}-{hi:g}" for lo, hi in BANDS))
    for key in sorted(result["speeds"], key=lambda k: int(k.split("-")[0])):
        row = result["speeds"][key]
        print(f"{key} km/h, {row['windows']} windows of {WINDOW:g} s, mean {row['speed']:.0f} km/h")
        for name in AXES:
            print(f"  {name:5s} deg/s: " + ", ".join(f"{v:.3f}" for v in row[name]))
    if out:
        with open(out, "w") as fh:
            json.dump(result, fh, indent=1)


def gyro_per_frame(seg, frame_times):
    """Gyro's rotation between frames, rad, for pitch, roll, and yaw, integrated from its samples."""
    gt, gv = load(seg, "processed_log/IMU/gyro/t"), load(seg, "processed_log/IMU/gyro/value")
    angle = np.zeros((len(gt), 3))
    angle[1:] = np.cumsum((gv[1:] + gv[:-1]) / 2 * np.diff(gt)[:, None], axis=0)
    at_frames = np.column_stack([np.interp(frame_times, gt, angle[:, k]) for k in range(3)])
    step = np.diff(at_frames, axis=0)
    return {name: step[:, axis] for name, axis in AXES.items()}


def check(seg):
    video = os.path.join(seg, "video.hevc")
    frame_times = load(seg, "global_pose/frame_times")
    w, h = track.WIDTH, int(round(874 * track.WIDTH / VIDEO_WIDTH / 2)) * 2
    f = FOCAL * w / VIDEO_WIDTH
    gyro = gyro_per_frame(seg, frame_times)
    far = [*track.FAR_X, track.FAR_TOP, HOOD_TOP - track.HOOD_GAP]
    rows, foe = track.track_far(video, None, 0, len(frame_times) / FPS + 1, w, h, f, far, rate=FPS)
    n = min(len(rows), len(frame_times) - 1)
    tracked = {"yaw": rows[1:n + 1, 0], "pitch": rows[1:n + 1, 1], "roll": rows[1:n + 1, 2]}
    st, sv = load(seg, "processed_log/CAN/speed/t"), load(seg, "processed_log/CAN/speed/value").ravel() * 3.6
    print(f"{os.path.basename(os.path.dirname(seg))} {os.path.basename(seg)}: {n} frames, "
          f"speed {sv.mean():.0f} km/h, inliers median {np.median(rows[1:n + 1, 3]):.0f}, "
          f"focus of expansion {foe[0]:.0f}, {foe[1]:.0f} px")
    print("  bands, Hz: " + ", ".join(f"{lo:g}-{hi:g}" for lo, hi in BANDS if hi <= FPS / 2))
    for name in AXES:
        tr, ok = track.fill(tracked[name])
        gy = gyro[name][:n]
        corr = np.corrcoef(tr, gy)[0, 1]
        bands = [b for b in BANDS if b[1] <= FPS / 2]
        rt = band_rms(tr * FPS, FPS, bands)
        rg = band_rms(gy * FPS, FPS, bands)
        print(f"  {name:5s}: correlation {corr:.2f}, tracked {ok:.0%}")
        print("    gyro    deg/s: " + ", ".join(f"{math.degrees(v):.3f}" for v in rg))
        print("    tracked deg/s: " + ", ".join(f"{math.degrees(v):.3f}" for v in rt))


if __name__ == "__main__":
    if len(sys.argv) < 3:
        sys.exit(__doc__)
    if sys.argv[1] == "vibration":
        vibration(sys.argv[2], sys.argv[3] if len(sys.argv) > 3 else None)
    elif sys.argv[1] == "check":
        for path in sys.argv[2:]:
            check(path)
    else:
        sys.exit(__doc__)
