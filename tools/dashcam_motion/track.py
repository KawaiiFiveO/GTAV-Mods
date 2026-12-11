"""Camera motion in dashcam clips, for the dash cam's Mount motion in DriftPhysicsV.

usage: track.py frame <video> <time_s> <out.png> [crop]
       track.py measure <clips.json> [clip ...]

frame writes one frame with a grid in tenths, for drawing a clip's hood polygon.

measure tracks each segment of the clips, all by default. Camera rotation against the world is from feature flow
above the hood: only motion across the lines from the focus of expansion, fit to the segment, comes from rotation,
at any depth; checked against comma2k19's gyro by comma.py. Its pitch and roll against the car are from the hood's
height in frame at its left and right halves, each from the vertical shift of its row profile against the segment's
median frame; the hood's edges are mostly horizontal, and a sideways shift isn't measured.
Writes, in motion/ next to clips.json, a CSV of each frame and a JSON summary for each segment:
- mount: natural frequency, damping ratio, and gain to body angular acceleration, pitch and roll, from an ARX fit
  of the camera's angle against the car; fit is the share of that angle the fit explains when run from the body alone
- vibration: camera rotation rate against the world, rms in each band, deg/s, pitch, roll, and yaw
- coherence: of the hood's motion with the camera's against the world, 2 to 15 Hz; near 0, the hood's motion is
  measurement noise, and the mount is stiffer than the footage shows
- hood: rms and 99th percentile of the hood's motion in frame, deg, pitch and roll
- foe: focus of expansion, px from the frame's center

clips.json, with paths from its folder:

    {"clips": [{
        "name": "City",
        "file": "city.mp4",
        "crop": "640:360:0:60",
        "hfov": 110,
        "lens": "fisheye",
        "preset": "Road",
        "hood": [[0.05, 0.73], [0.95, 0.73], [0.95, 0.97], [0.05, 0.97]],
        "segments": [{"start": 560, "duration": 90, "speed": 50, "surface": "asphalt"}]
    }]}

crop is an ffmpeg crop, optional. hfov is the horizontal field of view, deg, and lens is "fisheye" for an equidistant
fisheye, or rectilinear when left out. decimate, optional, drops one frame in each run of that many, for a clip with
repeated frames, such as 24 fps padded to 30 with decimate 5. far is the box tracked against the world as x0, x1, y0,
y1, and hood a polygon, both in fractions of the frame after the crop; far defaults to the frame's width from near its
top to just above the hood. With no hood, far is needed, and mount, hood, and coherence are left out. speed is the
segment's speed, km/h, estimated by eye.
"""
import json
import math
import os
import subprocess
import sys

import cv2
import numpy as np

WIDTH = 960
BANDS = [(0.5, 1), (1, 2), (2, 4), (4, 8), (8, 16), (16, 30)]
# Far scene's sides and top, in fractions of the frame; its bottom is HOOD_GAP above the hood.
FAR_X, FAR_TOP, HOOD_GAP = (0.02, 0.98), 0.05, 0.03
MIN_POINTS = 12
# Points nearer the focus of expansion than this are left out, px; RANSAC's tries and inlier limit, px; and the
# rounds of fitting the focus.
FOE_MARGIN, RANSAC_TRIES, INLIER_PX, FOE_ROUNDS = 40, 100, 0.3, 4
# Frames in the median the hood is aligned to.
MEDIAN_FRAMES = 41
# Camera angle against the car is taken about its mean over this long, s.
REL_WINDOW = 5.0
# Largest hood shift searched, px.
HOOD_SEARCH = 15
AXES = ["pitch", "roll", "yaw"]


def probe(video):
    out = subprocess.check_output(["ffprobe", "-v", "error", "-select_streams", "v:0", "-show_entries",
                                   "stream=r_frame_rate,width,height", "-of", "json", video])
    s = json.loads(out)["streams"][0]
    a, b = s["r_frame_rate"].split("/")
    return float(a) / float(b), s["width"], s["height"]


def frame_size(crop, w, h):
    if crop:
        w, h = (int(v) for v in crop.split(":")[:2])
    if w > WIDTH:
        h = int(round(h * WIDTH / w / 2)) * 2
        w = WIDTH
    return w, h


def frames(video, crop, start, duration, w, h, fps=None, rate=None, decimate=None):
    """Frames as grey images; rate is the frame rate of a raw stream with no timestamps, and decimate drops the most
    alike frame in each run of that many."""
    vf = (([f"decimate=cycle={decimate}"] if decimate else []) + ([f"crop={crop}"] if crop else []) +
          ([f"fps={fps}"] if fps else []) + [f"scale={w}:{h}:flags=area"])
    cmd = (["ffmpeg", "-v", "error"] + (["-r", str(rate)] if rate else []) +
           (["-ss", str(start)] if start else []) + ["-i", video, "-t", str(duration), "-vf", ",".join(vf),
            "-f", "rawvideo", "-pix_fmt", "gray", "-"])
    p = subprocess.Popen(cmd, stdout=subprocess.PIPE)
    n = w * h
    try:
        while True:
            b = p.stdout.read(n)
            if len(b) < n:
                break
            yield np.frombuffer(b, np.uint8).reshape(h, w)
    finally:
        p.stdout.close()
        p.kill()
        p.wait()


def write_frame(video, time_s, out, crop=None):
    _, w, h = probe(video)
    w, h = frame_size(crop, w, h)
    img = cv2.cvtColor(next(frames(video, crop, time_s, 1, w, h)), cv2.COLOR_GRAY2BGR)
    for i in range(1, 10):
        x, y = w * i // 10, h * i // 10
        cv2.line(img, (x, 0), (x, h), (0, 200, 255), 1)
        cv2.line(img, (0, y), (w, y), (0, 200, 255), 1)
        cv2.putText(img, f"{i / 10:.1f}", (x + 2, 12), cv2.FONT_HERSHEY_SIMPLEX, 0.4, (0, 200, 255), 1)
        cv2.putText(img, f"{i / 10:.1f}", (2, y - 2), cv2.FONT_HERSHEY_SIMPLEX, 0.4, (0, 200, 255), 1)
    cv2.imwrite(out, img)


def far_flow(prev, cur, mask, center):
    """Feature points in prev, px from center, and their motion to cur, px; checked forward and back."""
    pts = cv2.goodFeaturesToTrack(prev, 600, 0.01, 7, mask=mask, blockSize=7)
    if pts is None or len(pts) < MIN_POINTS:
        return np.zeros((0, 2)), np.zeros((0, 2))
    lk = dict(winSize=(21, 21), maxLevel=3)
    nxt, st, _ = cv2.calcOpticalFlowPyrLK(prev, cur, pts, None, **lk)
    back, st2, _ = cv2.calcOpticalFlowPyrLK(cur, prev, nxt, None, **lk)
    good = (st.ravel() == 1) & (st2.ravel() == 1) & (np.linalg.norm((back - pts).reshape(-1, 2), axis=1) < 0.5)
    a = pts.reshape(-1, 2)[good].astype(float)
    return a - center, nxt.reshape(-1, 2)[good] - a


def undistort(p, d, f):
    """Points and their motion from an equidistant fisheye with focal length f, px, as a rectilinear lens of the same f
    would show them."""
    def lens(q):
        r = np.linalg.norm(q, axis=1, keepdims=True)
        theta = np.minimum(r / f, math.radians(85))
        return q * np.where(r > 0, f * np.tan(theta) / np.maximum(r, 1e-9), 1.0)
    a = lens(p)
    return a, lens(p + d) - a


def rotation_flow(p, f):
    """Image motion of points p, px from center, for a unit camera rotation about its x, y, and z axes: right, down,
    and forward. Rows of the u and v matrices are points."""
    x, y = p[:, 0], p[:, 1]
    bu = np.stack([x * y / f, -(f + x * x / f), y], 1)
    bv = np.stack([f + y * y / f, -x * y / f, -x], 1)
    return bu, bv


def radial_fit(p, d, f, foe, rng):
    """Camera rotation between frames, rad, about its x, y, and z axes, and its inlier count; None for too few points.

    Driving forward, motion from translation points away from the focus of expansion foe, px from center, at any depth;
    only motion across that direction comes from rotation, and it's fit by RANSAC."""
    r = p - foe
    dist = np.linalg.norm(r, axis=1)
    keep = dist > FOE_MARGIN
    if keep.sum() < MIN_POINTS:
        return None, 0
    across = np.stack([-r[keep, 1], r[keep, 0]], 1) / dist[keep, None]
    bu, bv = rotation_flow(p[keep], f)
    a = across[:, :1] * bu + across[:, 1:] * bv
    b = (across * d[keep]).sum(axis=1)
    best = None
    for _ in range(RANSAC_TRIES):
        pick = rng.choice(len(b), 3, replace=False)
        try:
            omega = np.linalg.solve(a[pick], b[pick])
        except np.linalg.LinAlgError:
            continue
        inliers = np.abs(a @ omega - b) < INLIER_PX
        if best is None or inliers.sum() > best.sum():
            best = inliers
    if best is None or best.sum() < MIN_POINTS:
        return None, 0
    omega, *_ = np.linalg.lstsq(a[best], b[best], rcond=None)
    return omega, int(best.sum())


def fit_foe(flows, omegas, f):
    """Focus of expansion, px from center: the point the motion left after rotation points away from, over every frame."""
    rows, rhs = [], []
    for (p, d), omega in zip(flows, omegas):
        if omega is None:
            continue
        bu, bv = rotation_flow(p, f)
        t = d - np.stack([bu @ omega, bv @ omega], 1)
        size = np.linalg.norm(t, axis=1)
        k = size > 1.0
        # (p - foe) parallel to t: (px - fx) ty - (py - fy) tx = 0.
        rows.append(np.stack([-t[k, 1], t[k, 0]], 1) / size[k, None])
        rhs.append(-(p[k, 0] * t[k, 1] - p[k, 1] * t[k, 0]) / size[k])
    if not rows:
        return np.zeros(2)
    foe, *_ = np.linalg.lstsq(np.concatenate(rows), np.concatenate(rhs), rcond=None)
    return foe


def far_rotations(flows, f):
    """Camera yaw, pitch, and roll between frames, rad, with the inliers of each, from far_flow's output; NaN where too
    few points fit. Yaw right, pitch up, and roll right side down are positive. Focus of expansion is fit to the
    segment."""
    rng = np.random.default_rng(1)
    foe = np.zeros(2)
    for _ in range(FOE_ROUNDS):
        omegas = [radial_fit(p, d, f, foe, rng)[0] for p, d in flows]
        foe = fit_foe(flows, omegas, f)
    rows = []
    for p, d in flows:
        omega, count = radial_fit(p, d, f, foe, rng)
        rows.append((math.nan,) * 3 + (count,) if omega is None else (omega[1], omega[0], omega[2], count))
    return np.array(rows, float).reshape(-1, 4), foe


class Hood:
    """Hood's left and right halves: rows and columns of each, and its reference row profile."""

    def __init__(self, mask, ref):
        rows = np.where(mask.any(axis=1))[0]
        cols = np.where(mask.any(axis=0))[0]
        self.rows = slice(max(rows[0] - HOOD_SEARCH, 0), rows[-1] + HOOD_SEARCH + 1)
        mid = (cols[0] + cols[-1]) // 2
        self.halves = [slice(cols[0], mid), slice(mid, cols[-1] + 1)]
        self.x = [(cols[0] + mid) / 2, (mid + cols[-1]) / 2]
        self.mask = mask
        self.ref = [self.profile(ref, h) for h in self.halves]

    def profile(self, img, cols):
        """Mean vertical gradient of each row over the mask in cols."""
        gy = cv2.Sobel(np.asarray(img, np.float32), cv2.CV_32F, 0, 1, ksize=3)[self.rows, cols]
        m = self.mask[self.rows, cols] > 0
        g = np.where(m, gy, 0).sum(axis=1) / np.maximum(m.sum(axis=1), 1)
        return g - g.mean()

    def shifts(self, img):
        """Vertical shift of each half against the reference, px, down positive; and the weaker match, 0 to 1."""
        out, quality = [], 1.0
        for ref, cols in zip(self.ref, self.halves):
            cur = self.profile(img, cols)
            lags = range(-HOOD_SEARCH, HOOD_SEARCH + 1)
            c = np.array([np.dot(ref[max(0, -k):len(ref) - max(0, k)], cur[max(0, k):len(cur) - max(0, -k)]) for k in lags])
            i = int(np.argmax(c))
            sub = 0.0
            if 0 < i < len(c) - 1:
                d = c[i - 1] - 2 * c[i] + c[i + 1]
                sub = 0.0 if d == 0 else 0.5 * (c[i - 1] - c[i + 1]) / d
            out.append(lags[i] + sub)
            quality = min(quality, c[i] / (np.linalg.norm(ref) * np.linalg.norm(cur) + 1e-9))
        return out, quality


def hood_rotation(hood, cur, f, yc):
    """Camera pitch and roll against the car, rad, from the hood's shift in frame, with yaw 0; and the match quality."""
    (left, right), quality = hood.shifts(cur)
    pitch = (left + right) / 2 / (f * (1 + (yc / f) ** 2))
    roll = -math.atan((right - left) / (hood.x[1] - hood.x[0]))
    return (0.0, pitch, roll), quality


def fill(x):
    """Gaps, as NaN, filled by linear interpolation; and the share that was measured."""
    x = np.asarray(x, float)
    ok = np.isfinite(x)
    if ok.sum() < 2:
        return np.zeros_like(x), 0.0
    idx = np.arange(len(x))
    return np.interp(idx, idx[ok], x[ok]), ok.mean()


def moving_mean(x, n):
    n = max(1, min(n, len(x)))
    pad = np.pad(x, (n // 2, n - 1 - n // 2), mode="edge")
    return np.convolve(pad, np.ones(n) / n, mode="valid")


def band_rms(x, fps):
    """Rms of x in each of BANDS, by Welch's method with 4 s windows."""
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
    df = freq[1]
    out = []
    for lo, hi in BANDS:
        sel = (freq >= lo) & (freq < hi)
        out.append(float(math.sqrt(psd[sel].sum() * df)) if lo < fps / 2 else 0.0)
    return out


def coherence(x, y, fps, lo=2.0, hi=15.0):
    """Mean magnitude-squared coherence of x and y from lo to hi Hz, by Welch's method with 4 s windows."""
    n = min(len(x), int(fps * 4))
    win = np.hanning(n)
    sxy, sxx, syy = 0, 0, 0
    for s in range(0, len(x) - n + 1, n // 2):
        a = np.fft.rfft((x[s:s + n] - x[s:s + n].mean()) * win)
        b = np.fft.rfft((y[s:s + n] - y[s:s + n].mean()) * win)
        sxy, sxx, syy = sxy + a * np.conj(b), sxx + np.abs(a) ** 2, syy + np.abs(b) ** 2
    freq = np.fft.rfftfreq(n, 1 / fps)
    sel = (freq >= lo) & (freq < hi)
    return float(np.mean(np.abs(sxy[sel]) ** 2 / (sxx[sel] * syy[sel] + 1e-30)))


def fit_mount(theta, alpha, dt):
    """ARX fit of theta[n] from theta[n-1], theta[n-2], and alpha[n-1]: natural frequency, Hz; damping ratio; gain G,
    in theta'' + 2 zeta w theta' + w^2 theta = -G alpha; and the share of theta explained when run from alpha alone."""
    y = theta[2:]
    a = np.column_stack([theta[1:-1], theta[:-2], alpha[1:-1]])
    (a1, a2, b), *_ = np.linalg.lstsq(a, y, rcond=None)
    poles = np.roots([1, -a1, -a2]).astype(complex)
    if np.any(np.abs(poles) >= 1) or np.any(np.abs(poles) == 0):
        return None
    s = np.log(poles) / dt
    w = math.sqrt(abs((s[0] * s[1]).real))
    zeta = -(s[0] + s[1]).real / (2 * w)
    gain = -b / (1 - a1 - a2) * w * w
    sim = np.zeros_like(theta)
    sim[:2] = theta[:2]
    for n in range(2, len(theta)):
        sim[n] = a1 * sim[n - 1] + a2 * sim[n - 2] + b * alpha[n - 1]
    explained = 1 - np.var(theta - sim) / np.var(theta)
    return {"frequency": w / (2 * math.pi), "damping": zeta, "gain": float(gain), "fit": float(explained)}


def far_mask(w, h, far):
    x0, x1, y0, y1 = far
    mask = np.zeros((h, w), np.uint8)
    mask[int(y0 * h):int(y1 * h), int(x0 * w):int(x1 * w)] = 255
    return mask


def track_far(video, crop, start, duration, w, h, f, far, rate=None):
    """far_rotations for each frame against the one before; the first frame's row is NaN."""
    mask = far_mask(w, h, far)
    center = np.array([w / 2, h / 2])
    flows, prev = [], None
    for cur in frames(video, crop, start, duration, w, h, rate=rate):
        if prev is not None:
            flows.append(far_flow(prev, cur, mask, center))
        prev = cur
    rows, foe = far_rotations(flows, f)
    return np.vstack([[math.nan] * 3 + [0], rows]), foe


def track_segment(base, clip, seg):
    video = os.path.join(base, clip["file"])
    fps, w0, h0 = probe(video)
    crop = clip.get("crop")
    decimate = clip.get("decimate")
    if decimate:
        fps *= (decimate - 1) / decimate
    w, h = frame_size(crop, w0, h0)
    fisheye = clip.get("lens") == "fisheye"
    half = math.radians(clip["hfov"]) / 2
    f = (w / 2) / (half if fisheye else math.tan(half))
    center = np.array([w / 2, h / 2])
    start, duration = seg["start"], seg["duration"]
    hood, far = None, clip.get("far")
    if "hood" in clip:
        poly = np.array([[px * w, py * h] for px, py in clip["hood"]], np.int32)
        far = far or [FAR_X[0], FAR_X[1], FAR_TOP, min(p[1] for p in clip["hood"]) - HOOD_GAP]
        hood_mask = np.zeros((h, w), np.uint8)
        cv2.fillPoly(hood_mask, [poly], 255)
        hood_yc = poly[:, 1].mean() - h / 2
        sample = list(frames(video, crop, start, duration, w, h, fps=MEDIAN_FRAMES / duration))
        hood = Hood(hood_mask, np.median(np.stack(sample), axis=0).astype(np.float32))
    mask = far_mask(w, h, far)

    flows, rel_rows, prev = [], [], None
    for i, cur in enumerate(frames(video, crop, start, duration, w, h, decimate=decimate)):
        if prev is not None:
            p, d = far_flow(prev, cur, mask, center)
            flows.append(undistort(p, d, f) if fisheye else (p, d))
        if hood:
            rel, cc = hood_rotation(hood, cur, f, hood_yc)
            rel_rows.append((*rel, cc))
        else:
            rel_rows.append((math.nan,) * 4)
        prev = cur
        if i % 300 == 0:
            print(f"  {clip['name']} {start + i / fps:.0f} s", file=sys.stderr)
    world, foe = far_rotations(flows, f)
    world = np.vstack([[math.nan] * 3 + [0], world])
    t = np.arange(len(rel_rows))[:, None] / fps
    return fps, np.hstack([t, world, np.array(rel_rows, float)]), foe


def analyze(fps, rows):
    dt = 1 / fps
    yaw_s, pitch_s, roll_s = rows[1:, 1], rows[1:, 2], rows[1:, 3]
    coverage = {}
    world = {}
    for name, step in (("yaw", yaw_s), ("pitch", pitch_s), ("roll", roll_s)):
        filled, coverage["far " + name] = fill(step)
        world[name] = filled * fps
    rel = {}
    for name, col in (("yaw", 5), ("pitch", 6), ("roll", 7)):
        filled, coverage["hood " + name] = fill(rows[1:, col])
        rel[name] = filled - moving_mean(filled, int(REL_WINDOW * fps))
    has_hood = coverage["hood pitch"] > 0
    summary = {"fps": fps, "frames": len(rows), "coverage": coverage,
               "far points, median": float(np.median(rows[1:, 4])),
               "hood match, median": float(np.nanmedian(rows[:, 8])) if has_hood else None,
               "mount": {}, "vibration": {}, "hood": {}}
    for name in AXES:
        summary["vibration"][name] = [math.degrees(v) for v in band_rms(world[name], fps)]
        if not has_hood:
            continue
        rel_rate = np.gradient(rel[name]) * fps
        body_rate = world[name] - rel_rate
        alpha = np.gradient(body_rate) * fps
        summary["hood"][name] = {"rms": math.degrees(rel[name].std()),
                                 "p99": math.degrees(np.percentile(np.abs(rel[name]), 99))}
        if name != "yaw":
            summary["mount"][name] = fit_mount(rel[name], alpha, dt)
            summary["hood"][name]["coherence"] = coherence(rel_rate, world[name], fps)
    return summary


def measure(config, names):
    base = os.path.dirname(os.path.abspath(config))
    out = os.path.join(base, "motion")
    os.makedirs(out, exist_ok=True)
    clips = json.load(open(config))["clips"]
    for clip in clips:
        if names and clip["name"] not in names:
            continue
        for seg in clip["segments"]:
            stem = f"{clip['name']}-{seg['start']:g}"
            fps, rows, foe = track_segment(base, clip, seg)
            np.savetxt(os.path.join(out, stem + ".csv"), rows, delimiter=",", fmt="%.6g",
                       header="t,far_yaw,far_pitch,far_roll,far_points,hood_yaw,hood_pitch,hood_roll,hood_match",
                       comments="")
            summary = analyze(fps, rows)
            summary.update(clip=clip["name"], preset=clip.get("preset"), segment=seg, foe=[float(v) for v in foe])
            with open(os.path.join(out, stem + ".json"), "w") as fh:
                json.dump(summary, fh, indent=1)
            print_summary(stem, summary)


def print_summary(stem, s):
    match = s["hood match, median"]
    print(f"{stem}: {s['frames']} frames at {s['fps']:.0f} fps; far points {s['far points, median']:.0f}"
          + (f", hood match {match:.2f}" if match is not None else "") + "; coverage " +
          ", ".join(f"{k} {v:.0%}" for k, v in s["coverage"].items() if k.endswith("pitch")))
    for axis, m in s["mount"].items():
        if m:
            print(f"  mount {axis}: {m['frequency']:.2f} Hz, damping {m['damping']:.2f}, gain {m['gain']:.2f}, "
                  f"fit {m['fit']:.2f}")
        else:
            print(f"  mount {axis}: no stable fit")
    for axis in AXES:
        hood = (f"; hood rms {s['hood'][axis]['rms']:.3f} deg, p99 {s['hood'][axis]['p99']:.3f}, "
                f"coherence {s['hood'][axis]['coherence']:.2f}") if axis != "yaw" and s["hood"] else ""
        print(f"  vibration {axis}, deg/s: " + ", ".join(f"{v:.2f}" for v in s["vibration"][axis]) + hood)


if __name__ == "__main__":
    if len(sys.argv) < 3:
        sys.exit(__doc__)
    command = sys.argv[1]
    if command == "frame":
        write_frame(sys.argv[2], float(sys.argv[3]), sys.argv[4], sys.argv[5] if len(sys.argv) > 5 else None)
    elif command == "measure":
        measure(sys.argv[2], sys.argv[3:])
    else:
        sys.exit(__doc__)
