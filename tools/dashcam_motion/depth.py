"""Distance to the roadside and the camera's height, from dashcam footage and the car's speed, for the Lens measurement
in DriftPhysicsV's dash cam realism plan.

usage: depth.py clips <clips.json> <clip> [...]
       depth.py comma <chunk_dir> [windows]

Points are tracked between frames STEP s apart. After track.py's rotation fit, a point's motion away from the focus of
expansion comes from the car's travel: its distance ahead at the first frame is the distance traveled times one plus
its distance from the focus in frame over that motion. Its offset to the side and its height follow from its place in
frame against the focus.

Prints, for each segment:
- side: offset to the side of points above the camera, NEAR to FAR m ahead, m: 10th, 25th, and 50th percentile, left
  and right
- height: the camera's height above the road, m: median of points in the lane ahead, below the horizon
- speed, km/h, and the points used

clips takes clips.json's clips, as in track.py. A segment's speed is from the clip's log, DriftPhysicsV's telemetry
CSV, when it has one, else the segment's speed. The log is matched to the footage by the car's yaw rate over the
segment and SYNC_PAD s each side, and the match's correlation is printed; log_offset in the segment, s, sets it
instead, as the log's time minus the footage's.

comma takes the first window of steady speed in each segment, up to windows of each kind, city streets under 90 km/h
and freeways over, default 40, and PER_ROUTE of each from a route; and prints the median of each over the windows.
"""
import collections
import csv
import json
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import comma  # noqa: E402
import track  # noqa: E402

STEP = 0.1
NEAR, FAR = 3.0, 50.0
# Least motion away from the focus, px; motion across it allowed, px plus a share of that motion.
MIN_MOTION = 0.5
ACROSS_PX, ACROSS_SHARE = 0.5, 0.1
# Ground points: within this of the car's path, m, NEAR to GROUND_FAR m ahead, and at least this far below the horizon.
LANE, GROUND_FAR, BELOW_HORIZON = 1.5, 30.0, math.radians(3)
SYNC_PAD = 10.0
# Search step for the log's offset, s.
SYNC_STEP = 0.02
FREEWAY = 90.0
PER_ROUTE = 3


def flows(video, crop, start, duration, w, h, mask, f, fisheye, step, skip=0, rate=None, decimate=None):
    """Feature flow between frames step apart, from frame skip on: rows of start frame, points, and motion."""
    center = np.array([w / 2, h / 2])
    recent = collections.deque(maxlen=step + 1)
    out = []
    for i, cur in enumerate(track.frames(video, crop, start, duration, w, h, rate=rate, decimate=decimate)):
        if i < skip:
            continue
        recent.append(cur)
        if len(recent) == step + 1 and (i - skip) % step == 0:
            p, d = track.far_flow(recent[0], cur, mask, center)
            if fisheye:
                p, d = track.undistort(p, d, f)
            out.append((i - step, p, d))
    return out


def ratios(pairs, f):
    """Each pair's yaw, rad, and its points: offset from the focus of expansion, px, and distance ahead over distance
    traveled; and the focus."""
    _, foe = track.far_rotations([(p, d) for _, p, d in pairs], f)
    rng = np.random.default_rng(1)
    out = []
    for idx, p, d in pairs:
        omega, _ = track.radial_fit(p, d, f, foe, rng)
        if omega is None:
            out.append((idx, math.nan, np.zeros((0, 2)), np.zeros(0)))
            continue
        bu, bv = track.rotation_flow(p, f)
        t = d - np.stack([bu @ omega, bv @ omega], 1)
        r = p - foe
        dist = np.linalg.norm(r, axis=1)
        away = (t * r).sum(axis=1) / np.maximum(dist, 1e-9)
        across = np.abs(r[:, 0] * t[:, 1] - r[:, 1] * t[:, 0]) / np.maximum(dist, 1e-9)
        ok = (dist > track.FOE_MARGIN) & (away > MIN_MOTION) & (across < ACROSS_PX + ACROSS_SHARE * away)
        out.append((idx, omega[1], r[ok], dist[ok] / away[ok] + 1))
    return out, foe


def stats(points, f):
    """side and height from points: rows of offset from the focus, px; and distance ahead, m."""
    r = np.concatenate([p for p, _ in points]) if points else np.zeros((0, 2))
    z = np.concatenate([z for _, z in points]) if points else np.zeros(0)
    x, y = z * r[:, 0] / f, z * r[:, 1] / f
    ahead = (z >= NEAR) & (z <= FAR)
    side = {}
    for name, sel in (("left", x < 0), ("right", x > 0)):
        off = np.abs(x[ahead & (y < 0) & sel])
        side[name] = [float(np.percentile(off, q)) for q in (10, 25, 50)] if len(off) >= 20 else None
    ground = (z >= NEAR) & (z <= GROUND_FAR) & (np.abs(x) < LANE) & (r[:, 1] / f > math.tan(BELOW_HORIZON))
    height = float(np.median(y[ground])) if ground.sum() >= 20 else None
    return {"side": side, "height": height, "points": int(ahead.sum()), "ground points": int(ground.sum())}


def print_stats(name, s):
    def pct(v):
        return "none" if v is None else ", ".join(f"{x:.1f}" for x in v)
    height = "none" if s["height"] is None else f"{s['height']:.2f}"
    print(f"{name}: {s['speed']:.0f} km/h, {s['points']} points; side, m: left {pct(s['side']['left'])}; "
          f"right {pct(s['side']['right'])}; height {height} m")


def read_log(path):
    """Log's time, s; speed, m/s; and yaw rate, rad/s, right positive."""
    t, speed, yaw = [], [], []
    with open(path, newline="") as fh:
        for row in csv.DictReader(fh):
            t.append(float(row["game_ms"]) / 1000)
            speed.append(float(row["speed"]))
            yaw.append(-math.radians(float(row["yaw_rate"])))
    t, keep = np.unique(np.array(t), return_index=True)
    return t, np.array(speed)[keep], np.array(yaw)[keep]


def sync(log, times, yaw):
    """Offset of the log's time from the footage's, s, that best matches the yaw rates, and the correlation."""
    lt, _, ly = log
    ok = np.isfinite(yaw)
    times, yaw = times[ok], yaw[ok]
    best = (math.nan, -1.0)
    for off in np.arange(lt[0] - times[0], lt[-1] - times[-1], SYNC_STEP):
        c = np.corrcoef(np.interp(times + off, lt, ly), yaw)[0, 1]
        if c > best[1]:
            best = (float(off), float(c))
    return best


def clip_segments(config, names):
    base = os.path.dirname(os.path.abspath(config))
    for clip in json.load(open(config))["clips"]:
        if clip["name"] not in names:
            continue
        video = os.path.join(base, clip["file"])
        fps, w0, h0 = track.probe(video)
        decimate = clip.get("decimate")
        if decimate:
            fps *= (decimate - 1) / decimate
        crop = clip.get("crop")
        w, h = track.frame_size(crop, w0, h0)
        fisheye = clip.get("lens") == "fisheye"
        half = math.radians(clip["hfov"]) / 2
        f = (w / 2) / (half if fisheye else math.tan(half))
        far = clip.get("far") or [*track.FAR_X, track.FAR_TOP, min(p[1] for p in clip["hood"]) - track.HOOD_GAP]
        mask = track.far_mask(w, h, far)
        step = max(1, round(STEP * fps))
        dt = step / fps
        log = read_log(os.path.join(base, clip["log"])) if "log" in clip else None
        for seg in clip["segments"]:
            pad = SYNC_PAD if log is not None and "log_offset" not in seg else 0.0
            start = max(0.0, seg["start"] - pad)
            pairs = flows(video, crop, start, seg["duration"] + seg["start"] - start + pad, w, h, mask, f, fisheye,
                          step, decimate=decimate)
            rows, foe = ratios(pairs, f)
            times = start + np.array([idx for idx, *_ in rows]) / fps + dt / 2
            if log is not None:
                offset, corr = ((seg["log_offset"], math.nan) if "log_offset" in seg else
                                sync(log, times, np.array([yaw for _, yaw, *_ in rows]) / dt))
                speeds = np.interp(times + offset, log[0], log[1])
                note = f"log offset {offset:.2f} s, yaw correlation {corr:.2f}"
            else:
                speeds = np.full(len(times), seg["speed"] / 3.6)
                note = "speed from the segment"
            inside = (times >= seg["start"]) & (times < seg["start"] + seg["duration"])
            points = [(r, ratio * v * dt) for (_, _, r, ratio), v, k in zip(rows, speeds, inside) if k]
            s = stats(points, f)
            s["speed"] = float(np.mean(speeds[inside]) * 3.6)
            print_stats(f"{clip['name']}-{seg['start']:g}", s)
            print(f"  {note}; focus of expansion {foe[0]:.0f}, {foe[1]:.0f} px")


def comma_windows(chunk, limit):
    w, h = track.WIDTH, int(round(874 * track.WIDTH / comma.VIDEO_WIDTH / 2)) * 2
    f = comma.FOCAL * w / comma.VIDEO_WIDTH
    mask = track.far_mask(w, h, [*track.FAR_X, track.FAR_TOP, comma.HOOD_TOP - track.HOOD_GAP])
    step = max(1, round(STEP * comma.FPS))
    found = {"city": [], "freeway": []}
    per_route = collections.Counter()
    for seg in comma.segments(chunk):
        route = os.path.basename(os.path.dirname(seg))
        if all(len(v) >= limit for v in found.values()):
            break
        frame_times = comma.load(seg, "global_pose/frame_times")
        st = comma.load(seg, "processed_log/CAN/speed/t")
        sv = comma.load(seg, "processed_log/CAN/speed/value").ravel()
        speed = np.interp(frame_times, st, sv)
        n = int(comma.WINDOW * comma.FPS)
        for i0 in range(0, len(frame_times) - n, n):
            v = speed[i0:i0 + n] * 3.6
            if v.max() - v.min() <= comma.STEADY and v.mean() > 15:
                break
        else:
            continue
        kind = "freeway" if v.mean() >= FREEWAY else "city"
        if len(found[kind]) >= limit or per_route[route, kind] >= PER_ROUTE:
            continue
        per_route[route, kind] += 1
        pairs = flows(os.path.join(seg, "video.hevc"), None, 0, (i0 + n) / comma.FPS + 1, w, h, mask, f, False,
                      step, skip=i0, rate=comma.FPS)
        rows, _ = ratios(pairs, f)
        points = []
        for idx, _, r, ratio in rows:
            j = min(idx + step, len(frame_times) - 1)
            points.append((r, ratio * float(np.mean(speed[idx:j + 1])) * (frame_times[j] - frame_times[idx])))
        s = stats(points, f)
        s["speed"] = float(v.mean())
        found[kind].append(s)
        print_stats(f"{kind} {route} {os.path.basename(seg)}", s)
    print()
    for kind, rows in found.items():
        if not rows:
            continue
        def med(get):
            vals = [get(s) for s in rows]
            vals = [v for v in vals if v is not None]
            return (np.median(np.array(vals), axis=0), len(vals)) if vals else (None, 0)
        left, nl = med(lambda s: s["side"]["left"])
        right, nr = med(lambda s: s["side"]["right"])
        height, nh = med(lambda s: s["height"])
        speed = np.mean([s["speed"] for s in rows])
        def pct(v):
            return "none" if v is None else ", ".join(f"{x:.1f}" for x in v)
        print(f"{kind}: {len(rows)} windows, mean {speed:.0f} km/h; side, m: left {pct(left)}, {nl} windows; "
              f"right {pct(right)}, {nr}; height {height:.2f} m, {nh}" if height is not None else
              f"{kind}: {len(rows)} windows; no height")


if __name__ == "__main__":
    if len(sys.argv) < 3:
        sys.exit(__doc__)
    if sys.argv[1] == "clips":
        clip_segments(sys.argv[2], sys.argv[3:])
    elif sys.argv[1] == "comma":
        comma_windows(sys.argv[2], int(sys.argv[3]) if len(sys.argv) > 3 else 40)
    else:
        sys.exit(__doc__)
