"""Car's motion in frame from a camera on a pole fixed to it, for the Pole cam's pole flex in DriftPhysicsV.

usage: pole_sway.py follow <video> <out.csv> <start> <duration> <x0,y0,x1,y1>
       pole_sway.py spectra <in.csv> <t0-t1> [t0-t1 ...]

follow aligns the car's rear in each frame to the box around it at start, in fractions of the frame, by ECC with an
affine warp on edge images at half size. Writes each frame's box center, px in the full frame; roll, deg; scale; the
box's width, px in the full frame at that scale; and the ECC correlation. Follows zoom and reframing; a cut to
another view needs a new run.

spectra gives, over the time ranges in s, side to side and up and down in percent of the box's width, and roll:
- rms and 99th percentile about a REL_WINDOW moving mean
- rms in each band, from the spectrum of each run, trend removed
- peak: the spectrum's highest point from 0.7 to 8 Hz, with its damping ratio from its half-power width
- decay: frequency and damping ratio of a damped cosine fitted to the autocorrelation about the moving mean
Frames with correlation under CC_MIN split the ranges into runs; runs shorter than MIN_RUN s are left out.
"""
import csv
import math
import subprocess
import sys

import cv2
import numpy as np

REL_WINDOW, CC_MIN, MIN_RUN = 2.0, 0.5, 8.0
BANDS = [(0.25, 0.5), (0.5, 1), (1, 2), (2, 4), (4, 8), (8, 16)]


def probe(video):
    out = subprocess.check_output(["ffprobe", "-v", "error", "-select_streams", "v:0", "-show_entries",
                                   "stream=r_frame_rate,width,height", "-of", "csv=p=0", video], text=True)
    w, h, rate = out.strip().split(",")
    a, b = rate.split("/")
    return float(a) / float(b), int(w), int(h)


def edges(img):
    g = cv2.GaussianBlur(img.astype(np.float32), (0, 0), 1.2)
    return cv2.magnitude(cv2.Sobel(g, cv2.CV_32F, 1, 0), cv2.Sobel(g, cv2.CV_32F, 0, 1))


def follow(video, out, start, duration, box):
    fps, w, h = probe(video)
    hw, hh = w // 2, h // 2
    x0, y0, x1, y1 = (int(round(v * s)) for v, s in zip(box, (hw, hh, hw, hh)))
    cmd = ["ffmpeg", "-v", "error", "-ss", str(start), "-i", video, "-t", str(duration),
           "-vf", f"scale={hw}:{hh}:flags=area", "-f", "rawvideo", "-pix_fmt", "gray", "-"]
    p = subprocess.Popen(cmd, stdout=subprocess.PIPE)
    template, warp = None, None
    crit = (cv2.TERM_CRITERIA_EPS | cv2.TERM_CRITERIA_COUNT, 50, 1e-4)
    with open(out, "w", newline="\n") as fh:
        wr = csv.writer(fh, lineterminator="\n")
        wr.writerow(["t", "x", "y", "roll", "scale", "width", "cc"])
        k = 0
        while True:
            b = p.stdout.read(hw * hh)
            if len(b) < hw * hh:
                break
            img = edges(np.frombuffer(b, np.uint8).reshape(hh, hw))
            t = start + k / fps
            k += 1
            if template is None:
                template = img[y0:y1, x0:x1].copy()
                warp = np.array([[1, 0, x0], [0, 1, y0]], np.float32)
            try:
                cc, new = cv2.findTransformECC(template, img, warp.copy(), cv2.MOTION_AFFINE, crit, None, 1)
            except cv2.error:
                wr.writerow([f"{t:.4f}"] + ["nan"] * 5 + [0])
                continue
            warp = new
            c = warp @ np.array([(x1 - x0) / 2, (y1 - y0) / 2, 1])
            roll = math.degrees(math.atan2(warp[1, 0], warp[0, 0]))
            scale = math.sqrt(abs(np.linalg.det(warp[:, :2])))
            wr.writerow([f"{t:.4f}", f"{2 * c[0]:.3f}", f"{2 * c[1]:.3f}", f"{roll:.4f}", f"{scale:.5f}",
                         f"{2 * (x1 - x0) * scale:.1f}", f"{cc:.3f}"])
    p.stdout.close()
    p.kill()
    p.wait()


def moving_mean(x, n):
    pad = n // 2
    return np.convolve(np.pad(x, pad, mode="edge"), np.ones(n) / n, "valid")[:len(x)]


def damping_from_peak(fr, p, k):
    half = p[k] / 2
    lo, hi = k, k
    while lo > 0 and p[lo] > half:
        lo -= 1
    while hi < len(p) - 1 and p[hi] > half:
        hi += 1
    if lo == 0 or hi == len(p) - 1:
        return None
    f_lo = fr[lo] + (half - p[lo]) / (p[lo + 1] - p[lo]) * (fr[lo + 1] - fr[lo])
    f_hi = fr[hi - 1] + (half - p[hi - 1]) / (p[hi] - p[hi - 1]) * (fr[hi] - fr[hi - 1])
    return (f_hi - f_lo) / (2 * fr[k])


def decay_fit(x, fps):
    """Damped cosine fitted to the autocorrelation's first 2 s, by grid search."""
    x = x - x.mean()
    n = len(x)
    ac = np.correlate(x, x, "full")[n - 1:n - 1 + int(2 * fps)]
    ac = ac / ac[0]
    t = np.arange(len(ac)) / fps
    best = None
    for fn in np.arange(0.3, 8.0, 0.02):
        for z in np.arange(0.02, 1.0, 0.02):
            model = np.exp(-z * 2 * math.pi * fn * t) * np.cos(2 * math.pi * fn * math.sqrt(1 - z * z) * t)
            err = float(np.sum((ac - model) ** 2))
            if best is None or err < best[0]:
                best = (err, fn, z)
    return {"frequency": round(float(best[1]), 2), "damping": round(float(best[2]), 2),
            "fit": round(1 - best[0] / float(np.sum((ac - ac.mean()) ** 2)), 2)}


def spectra(path, ranges):
    from scipy.signal import welch
    d = np.genfromtxt(path, delimiter=",", names=True)
    t = d["t"]
    fps = 1 / np.median(np.diff(t))
    keep = np.zeros(len(t), bool)
    for a, b in ranges:
        keep |= (t >= a) & (t < b)
    keep &= np.isfinite(d["x"]) & (d["cc"] >= CC_MIN)
    series = {"side": 100 * d["x"] / d["width"], "up": 100 * d["y"] / d["width"], "roll": d["roll"]}
    edge = np.flatnonzero(np.diff(np.r_[0, keep.astype(int), 0]))
    runs = [(a, b) for a, b in zip(edge[::2], edge[1::2]) if b - a >= MIN_RUN * fps]
    n_rel = int(REL_WINDOW * fps) | 1
    print(f"{path}: {sum(b - a for a, b in runs) / fps:.0f} s in {len(runs)} runs")
    out = {}
    for axis, x_all in series.items():
        rel, ps = [], []
        for a, b in runs:
            x = x_all[a:b]
            rel.append((x - moving_mean(x, n_rel))[n_rel:-n_rel])
            i = np.arange(len(x))
            fr, p = welch(x - np.polyval(np.polyfit(i, x, 1), i), fps, nperseg=int(8 * fps))
            ps.append((p, b - a))
        p = sum(pp * n for pp, n in ps) / sum(n for _, n in ps)
        r = np.concatenate(rel)
        bands = [float(np.sqrt(np.sum(p[(fr >= lo) & (fr < hi)]) * (fr[1] - fr[0]))) for lo, hi in BANDS]
        sel = np.flatnonzero((fr >= 0.7) & (fr <= 8))
        k = int(sel[np.argmax(p[sel])])
        z = damping_from_peak(fr, p, k)
        dec = decay_fit(r, fps)
        out[axis] = {"rms": float(np.sqrt(np.mean(r ** 2))), "p99": float(np.percentile(np.abs(r), 99)),
                     "bands": bands, "peak": float(fr[k]), "peak damping": z, "decay": dec}
        unit = "deg" if axis == "roll" else "% width"
        print(f"  {axis}: rms {out[axis]['rms']:.3f} {unit}, p99 {out[axis]['p99']:.3f}; peak {fr[k]:.2f} Hz"
              + (f", damping {z:.2f}" if z else "") + f"; decay {dec['frequency']} Hz, damping {dec['damping']}, "
              f"fit {dec['fit']}")
        print("    bands: " + ", ".join(f"{lo:g}-{hi:g} Hz {v:.3f}" for (lo, hi), v in zip(BANDS, bands)))
    return out


if __name__ == "__main__":
    if len(sys.argv) < 4:
        sys.exit(__doc__)
    if sys.argv[1] == "follow" and len(sys.argv) == 7:
        follow(sys.argv[2], sys.argv[3], float(sys.argv[4]), float(sys.argv[5]),
               [float(v) for v in sys.argv[6].split(",")])
    elif sys.argv[1] == "spectra":
        spectra(sys.argv[2], [tuple(float(v) for v in s.split("-")) for s in sys.argv[3:]])
    else:
        sys.exit(__doc__)
