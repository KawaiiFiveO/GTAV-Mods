"""Renders videos of the exhaust backfire's modes and the nitro flame, with their sounds.

usage: backfire_preview.py <out_dir> [mode]...

Writes normal, limiter, antilag, two_step, antilag_bright, two_step_bright, and nitro.mp4: a pipe from the side, and end
on as from the chase camera, with the flames of DriftPhysicsV/driftfx/build_backfire_textures.py, sparks, the sounds of
DriftPhysicsV/sounds/build_backfire_sounds.py, and nitro's own. With modes, only those are written. Pop times stand in
for the game's. Needs NumPy, SciPy, Pillow, and ffmpeg.
"""
import subprocess
import sys
import tempfile
import wave
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
sys.path[:0] = [str(ROOT / "DriftPhysicsV" / "driftfx"), str(ROOT / "DriftPhysicsV" / "sounds")]
import build_backfire_sounds as sounds  # noqa: E402
import build_backfire_textures as textures  # noqa: E402

FPS, SIZE = 60, (1280, 540)
PIPE, END_ON = (150, 270), (1060, 270)
GROUND = (58, 60, 64)
# Per kind: seconds each of a jet's 4 frames shows, and its length in pixels at full level.
BURST_GAP = (0.07, 0.13)  # s from the last hit of a burst to the first of the next, which has another number of hits
LIMITER_GAP = (0.115, 0.145)  # s between pops at the rev limiter
STARTS = (0, 0, 0.25, 0.41)  # where the jet starts in each frame's cell, in cell widths; moved back to the pipe
METER = 600  # pixels
# Sparks thrown out by each hit, least and most, by kind of jet. Backward and sideways speeds, m/s; drag, 1/s; life, s.
SPARKS = {"pop": (4, 7), "bang": (6, 10), "step": (2, 4)}
SPARK_BACK, SPARK_SIDE, SPARK_DRAG, SPARK_LIFE, GRAVITY = (3.0, 10.0), 3.2, 5.0, (0.16, 0.40), 4.0
FIRE = [(0xFF, 0xF4, 0xB0), (0xFF, 0xB0, 0x30), (0xFF, 0x50, 0x18)]
VIOLET = [(0xF4, 0xC8, 0xFF), (0xD0, 0x60, 0xFF), (0x90, 0x38, 0xF0)]
JETS = {"pop": (0.028, 430), "bang": (0.034, 640), "step": (0.018, 330)}


def modes(rng, times, tone):
    """Per mode: kind of jet; each sound's name, start, s, and level; and length, s. times are the hits of each burst."""
    pops = [f"pop_{i}" for i in rng.permutation(6) + 1]
    bursts, at, last = [], 0.3, None
    while at < 3.4:
        key = str(rng.choice([k for k in times if k.startswith(f"burst_{tone}") and k[-2] != last]))
        bursts.append((key, at, rng.uniform(0.7, 0.9)))
        at += times[key][-1] + rng.uniform(*BURST_GAP)
        last = key[-2]
    steps, last = [], 0
    for i in range(32):
        last = int(rng.choice([j for j in range(1, 7) if j != last]))
        steps.append((f"step_{tone}_{last}", 0.3 + i / 13.5 + rng.uniform(-0.004, 0.004), rng.uniform(0.6, 0.8)))
    limiter, at, last = [], 0.3, 0
    while at < 2.3:
        last = int(rng.choice([j for j in range(1, 7) if j != last]))
        limiter.append((f"pop_{last}", at, rng.uniform(0.5, 0.65)))
        at += rng.uniform(*LIMITER_GAP)
    return {
        "normal": ("pop", list(zip(pops, [0.3, 0.62, 0.80, 1.12], [0.9, 0.45, 0.55, 0.35])), 2.0),
        "limiter": ("pop", limiter, 2.8),
        "antilag": ("bang", bursts, 4.6),
        "two_step": ("step", steps, 3.4),
    }


def mix(made, events, length):
    out = np.zeros(int(length * sounds.RATE))
    for name, at, level in events:
        start = int(at * sounds.RATE)
        part = made[name][:len(out) - start]
        out[start:start + len(part)] += part * level * 0.7
    return np.tanh(out)


def stamp(image, sprite, tint, size, center, alpha=1.0, left=False, turn=0.0):
    """Draws a sprite tinted and turned, degrees; center is its middle, or with left, the middle of its left edge."""
    a = sprite.astype(float)
    a[..., :3] *= np.array(tint) / 255
    a[..., 3] *= alpha
    tile = Image.fromarray(a.astype(np.uint8)).resize((max(1, int(size[0])), max(1, int(size[1]))), Image.BILINEAR)
    if turn:
        tile = tile.rotate(turn, Image.BICUBIC, expand=True)
    x, y = int(center[0] - (0 if left else tile.width / 2)), int(center[1] - tile.height / 2)
    if x <= -tile.width or y <= -tile.height or x >= image.width or y >= image.height:
        return
    image.alpha_composite(tile, (max(0, x), max(0, y)), (max(0, -x), max(0, -y)))


def throw(rng, at, count, level):
    """Sparks thrown at a time: each its start, life, velocity back, right, and up, m/s, and size."""
    out = []
    for _ in range(count):
        turn, side = rng.uniform(0, 2 * np.pi), SPARK_SIDE * rng.uniform(0.35, 1.0)
        out.append((at + rng.uniform(0, 0.02), rng.uniform(*SPARK_LIFE), rng.uniform(*SPARK_BACK) * (0.6 + 0.4 * level),
                    side * np.cos(turn), side * np.sin(turn) + 0.4, rng.uniform(0.7, 1.2)))
    return out


def draw_sparks(image, sprite, sparks, colors, now):
    """Streaks along their travel, from the side and end on, cooling through colors and thinning as they die."""
    for at, life, back, right, up, size in sparks:
        age = now - at
        if not 0 <= age < life:
            continue
        slowed, gone = np.exp(-SPARK_DRAG * age), (1 - np.exp(-SPARK_DRAG * age)) / SPARK_DRAG
        x, y = back * gone, right * gone
        z, vz = up * gone - GRAVITY * age * age / 2, up * slowed - GRAVITY * age
        k = age / life
        tint = [np.interp(k, np.linspace(0, 1, len(colors)), [c[i] for c in colors]) for i in range(3)]
        thick = 82 * size * (1 - 0.6 * k)
        near = 1 + 0.6 * x  # end on, they fly toward the camera
        for center, across, rise, scale in (((PIPE[0] + 20 + x * METER, PIPE[1] - z * METER), back * slowed, vz, 1.0),
                                            ((END_ON[0] + y * near * METER, END_ON[1] - z * near * METER), right * slowed, vz, near)):
            length = np.clip(np.hypot(across, rise) * 0.016 * METER, 16, 80) * size * scale
            stamp(image, sprite, tint, (length, thick * scale), center, min(1, 3 * (1 - k)), turn=np.degrees(np.arctan2(rise, across)))


def write_video(name, frames, track, out_dir):
    """frames is a function of the frame's time; its length is the track's."""
    with tempfile.TemporaryDirectory() as temp:
        sounds.save(Path(temp) / "track.wav", track)
        command = ["ffmpeg", "-y", "-loglevel", "error", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{SIZE[0]}x{SIZE[1]}", "-r", str(FPS), "-i", "-",
                   "-i", str(Path(temp) / "track.wav"), "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", "14", "-c:a", "aac", "-b:a", "256k",
                   str(out_dir / f"{name}.mp4")]
        with subprocess.Popen(command, stdin=subprocess.PIPE) as video:
            for n in range(int(len(track) / sounds.RATE * FPS)):
                video.stdin.write(frames(n / FPS).convert("RGB").tobytes())
        if video.returncode:
            raise RuntimeError(f"ffmpeg failed on {name}")


def pipes(image):
    draw = ImageDraw.Draw(image)
    draw.rectangle((0, PIPE[1] - 24, PIPE[0], PIPE[1] + 24), fill=(28, 28, 30))
    draw.ellipse((END_ON[0] - 26, END_ON[1] - 26, END_ON[0] + 26, END_ON[1] + 26), outline=(28, 28, 30), width=6)


def cell(atlas, i):
    r, c = i // textures.COLUMNS * textures.CELL_H, i % textures.COLUMNS * textures.CELL_W
    return atlas[r:r + textures.CELL_H, c:c + textures.CELL_W]


def render(name, mode, made, hits, out_dir):
    kind, events, length = mode
    flames = [(at + hit, level) for key, at, level in events for hit in hits.get(key, [0])]
    times, levels = zip(*flames)
    fill, core = textures.build_jets()
    streak = textures.build_spark()
    frame_time, reach = JETS[kind]
    rng = np.random.default_rng(3)
    variants = rng.integers(0, textures.VARIANTS, len(times))
    sparks = [spark for at, level in flames for spark in throw(rng, at, int(rng.integers(SPARKS[kind][0], SPARKS[kind][1] + 1)), level)]

    def frame(now):
        image = Image.new("RGBA", SIZE, GROUND + (255,))
        for at, level, v in zip(times, levels, variants):
            f = int((now - at) / frame_time) if now >= at else -1
            if not 0 <= f < textures.FRAMES:
                continue
            size = (reach * (0.45 + 0.6 * level), 150 * (0.6 + 0.45 * level))
            for atlas, tint in ((fill, textures.FLAME), (core, textures.HOT)):
                stamp(image, cell(atlas, v * textures.FRAMES + f), tint, size, (PIPE[0] - STARTS[f] * size[0], PIPE[1]), left=True)
        draw_sparks(image, streak, sparks, FIRE, now)
        pipes(image)
        return image

    write_video(name, frame, mix(made, events, length), out_dir)


def read(name):
    with wave.open(str(ROOT / "DriftPhysicsV" / "sounds" / f"{name}.wav")) as w:
        data = np.frombuffer(w.readframes(w.getnframes()), dtype="<i2").reshape(-1, w.getnchannels())
    return data.mean(axis=1) / 32768


def render_nitro(out_dir):
    """Nitro fired from 0.3 to 2.5 s."""
    start, stop, length = 0.3, 2.5, 3.4
    flames, streak = textures.build_nitro(), textures.build_spark()
    rng = np.random.default_rng(5)
    sparks = [spark for at in np.arange(start, stop, 0.014) for spark in throw(rng, at, 1, 1.0)]
    track = np.zeros(int(length * sounds.RATE))
    for name, at, until in (("nitro_start", start, length), ("nitro_loop", start + 0.1, stop), ("nitro_end", stop, length)):
        x, i = read(name), int(at * sounds.RATE)
        part = x[:min(len(x), int((until - at) * sounds.RATE), len(track) - i)]
        track[i:i + len(part)] += part * 0.5

    def frame(now):
        image = Image.new("RGBA", SIZE, GROUND + (255,))
        grow = min(1, max(0, now - start) / 0.08) * min(1, max(0, stop + 0.1 - now) / 0.1)
        if grow > 0:
            i = int(now * 30) % textures.NITRO_FRAMES
            stamp(image, cell(flames, i), (255, 255, 255), (600 * grow, 190 * (0.5 + 0.5 * grow)), PIPE, left=True)
        draw_sparks(image, streak, sparks, VIOLET, now)
        pipes(image)
        return image

    write_video("nitro", frame, np.tanh(track), out_dir)


def main():
    out_dir = Path(sys.argv[1])
    out_dir.mkdir(parents=True, exist_ok=True)
    made, hits = sounds.build()
    soft, bright = (modes(np.random.default_rng(7), hits, tone) for tone in ("soft", "bright"))
    jobs = {**soft, "antilag_bright": bright["antilag"], "two_step_bright": bright["two_step"]}
    wanted = sys.argv[2:] or [*jobs, "nitro"]
    with ProcessPoolExecutor(4) as pool:
        running = [pool.submit(render, name, mode, made, hits, out_dir) for name, mode in jobs.items() if name in wanted]
        if "nitro" in wanted:
            running.append(pool.submit(render_nitro, out_dir))
        for job in running:
            job.result()


if __name__ == "__main__":
    main()
