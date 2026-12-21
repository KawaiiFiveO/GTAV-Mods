"""Draw the exhaust flames' textures for driftfx.ytd: backfire and nitro.

usage: build_backfire_textures.py <out_dir>

Writes to out_dir:
  backfire.dds          2 x 8 cells of 512 x 128: jets of flame from the left edge to the right, 4 variants of 4 frames:
                        shooting out, full, leaving the pipe, and breaking up; white, for tinting
  backfire_core.dds     same cells: the hot body inside the jet, drawn over it in a lighter color
  nitro_flame.dds       2 x 8 cells of 512 x 128: a steady jet, a loop of 16 frames; in color, violet at the pipe, white,
                        and yellow at the tip
  backfire_spark.dds    256 x 256: a spark, pointing right; white, for tinting
  preview_backfire.png, preview_nitro_flame.png  every cell, on grey

The textures go into driftfx.ytd with build_driftfx_textures.py's. Needs NumPy, SciPy, and Pillow 11.2 or later.
"""
import os
import sys

import numpy as np
from PIL import Image
from scipy import ndimage

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from build_driftfx_textures import on_grey, smooth, to_rgba, write_dds  # noqa: E402

CELL_W, CELL_H, SS = 512, 128, 2
VARIANTS, FRAMES, COLUMNS = 4, 4, 2
NITRO_FRAMES = 16
SPARK = 256
FLAME, HOT = (0xFF, 0x3C, 0x18), (0xFF, 0xF4, 0xDC)
# Nitro's rim and body colors along the jet, from the pipe to the tip.
RIM = [(0x58, 0x58, 0xFF), (0xB0, 0x60, 0xFF), (0xFF, 0x80, 0xC8), (0xFF, 0xA8, 0x48), (0xFF, 0xC0, 0x50)]
BODY = [(0xB0, 0xC4, 0xFF), (0xFF, 0xF8, 0xFF), (0xFF, 0xFA, 0xFF), (0xFF, 0xF8, 0xE0), (0xFF, 0xF0, 0xB0)]
EDGE = 0.045  # softness of the edges, in cell half heights

# Per frame of a jet: where it starts and ends, in cell widths; its half width; how ragged; and how far its white body is
# inside the rim.
STAGES = [(0.0, 0.66, 0.36, 0.42, 0.03), (0.0, 0.98, 0.40, 0.46, 0.04), (0.10, 0.99, 0.34, 0.58, 0.07), (0.28, 0.99, 0.28, 0.72, 0.14)]


def axes():
    """Along the jet, 0 to 1, and across it, -1 to 1."""
    w, h = CELL_W * SS, CELL_H * SS
    return np.meshgrid((np.arange(w) + 0.5) / w, (np.arange(h) + 0.5) / h * 2 - 1)


def streaks(seed, across, along, x, y, out):
    """Noise, 0 to 1, in long streaks; it wraps along the jet, and moves `out` turns of its pattern toward the tip."""
    grid = np.random.default_rng(seed).random((across + 4, along))
    rows, cols = (y + 1) / 2 * across + 1.5, ((x - out) % 1.0) * along
    # Rows are kept inside the grid's margins, columns wrap.
    return np.clip(ndimage.map_coordinates(np.pad(grid, ((0, 0), (3, 3)), mode="wrap"), [rows, cols + 3], order=3, mode="nearest"), 0, 1)


def contrast(a):
    """Noise spread over all of 0 to 1."""
    return smooth(0.22, 0.78, a)


def depth(seed, u, x, y, shape, ragged, out):
    """
    How far inside the jet's outline each point is, in cell half heights. shape is the half width at the pipe, at the
    widest, and where that is along the jet. Streaks cut into the outline, deeper toward the tip, where they split it
    into separate licks.
    """
    root, wide, at = shape
    cut = 0.6 * contrast(streaks(seed, 13, 3, x, y, out)) + 0.4 * contrast(streaks(seed + 1, 30, 4, x, y, 2 * out))
    bend = (streaks(seed + 2, 1, 3, x, np.zeros_like(y), out) - 0.5) * 0.4 * u
    half = np.where(u < at, root + (wide - root) * np.sin(np.pi / 2 * u / at), wide * (1 - 0.72 * ((u - at) / (1 - at)).clip(0, 1) ** 1.6))
    return half - np.abs(y - bend) - ragged * cut * (0.10 + 1.15 * u ** 1.4) * wide / 0.4 - 0.25 * smooth(0.86, 1.0, u)


def jet(variant, frame):
    """A jet's alpha and core alpha."""
    x, y = axes()
    start, end, width, ragged, margin = STAGES[frame]
    end -= 0.10 * ((variant * 0.37) % 1.0)
    u = (x - start) / (end - start)
    d = depth(10 * variant + 500, u.clip(0, 1), x, y, (0.62 * width, width, 0.3), ragged, 0.14 * frame)
    if start > 0:
        # Off the pipe, the back end is pointed too.
        d -= 0.5 * (1 - smooth(0, 0.35, u))
    d = np.where((u > 0) & (u < 1), d, -1.0)
    edge = 1 - smooth(0.92, 1.0, np.abs(y))
    alpha = smooth(0, EDGE, d) * edge
    lines = contrast(streaks(10 * variant + 503, 24, 3, x, y, 0.14 * frame))
    hot = smooth(0, 1.6 * EDGE, d - margin - (0.10 + 0.30 * lines) * smooth(0.15, 0.85, u)) * edge
    return alpha, hot


def along(colors, u):
    """Colors spread evenly over u of 0 to 1."""
    at = np.linspace(0, 1, 256)
    ramp = np.array([np.interp(at, np.linspace(0, 1, len(colors)), [c[i] for c in colors]) for i in range(3)])
    ramp = ndimage.gaussian_filter1d(ramp, 16, axis=1, mode="nearest")
    return np.dstack([np.interp(u, at, channel) for channel in ramp])


def nitro(frame):
    """The nitro jet's color and alpha."""
    x, y = axes()
    out = frame / NITRO_FRAMES
    u = x / 0.97
    d = depth(900, u.clip(0, 1), x, y, (0.26, 0.62, 0.5), 0.42, out)
    d = np.where(u < 1, d, -1.0)
    alpha = smooth(0, EDGE, d) * (1 - smooth(0.92, 1.0, np.abs(y)))
    lines = contrast(streaks(903, 26, 3, x, y, out))
    body = smooth(0.0, 0.10, d - 0.03 - 0.22 * lines * smooth(0.25, 0.9, u))[..., None]
    return along(RIM, u) * (1 - body) + along(BODY, u) * body, alpha


def down(a):
    h, w = a.shape[:2]
    return a.reshape(h // SS, SS, w // SS, SS, -1).mean(axis=(1, 3)).squeeze()


def place(atlas, i, cell):
    r, c = i // COLUMNS * CELL_H, i % COLUMNS * CELL_W
    atlas[r:r + CELL_H, c:c + CELL_W] = cell


def build_jets():
    fill = np.zeros((VARIANTS * FRAMES // COLUMNS * CELL_H, COLUMNS * CELL_W, 4), np.uint8)
    core = np.zeros_like(fill)
    for i in range(VARIANTS * FRAMES):
        for atlas, a in zip((fill, core), jet(i // FRAMES, i % FRAMES)):
            a = down(a)
            place(atlas, i, to_rgba(np.ones_like(a), a))
    return fill, core


def build_nitro():
    atlas = np.zeros((NITRO_FRAMES // COLUMNS * CELL_H, COLUMNS * CELL_W, 4), np.uint8)
    for i in range(NITRO_FRAMES):
        color, alpha = nitro(i)
        place(atlas, i, np.dstack([down(color), down(alpha) * 255]).round().astype(np.uint8))
    return atlas


def spark():
    axis = (np.arange(SPARK) + 0.5) / SPARK * 2 - 1
    x, y = np.meshgrid(axis, axis)
    return smooth(0, 0.03, 0.09 * np.clip(1 - x ** 2, 0, 1) * (0.55 + 0.45 * x) - np.abs(y))


def build_spark():
    a = spark()
    return to_rgba(np.ones_like(a), a)


def main():
    out_dir = sys.argv[1]
    os.makedirs(out_dir, exist_ok=True)
    (fill, core), flames, streak = build_jets(), build_nitro(), build_spark()
    for name, a in (("backfire", fill), ("backfire_core", core), ("nitro_flame", flames), ("backfire_spark", streak)):
        write_dds(a, os.path.join(out_dir, name + ".dds"))
    sheet = Image.new("RGB", (1024, 1280))
    sheet.paste(on_grey([(fill, FLAME), (core, HOT)], (1024, 1024)), (0, 0))
    sheet.paste(on_grey([(streak, FLAME)], (SPARK, SPARK)), (0, 1024))
    sheet.save(os.path.join(out_dir, "preview_backfire.png"))
    on_grey([(flames, (255, 255, 255))], (1024, 1024)).save(os.path.join(out_dir, "preview_nitro_flame.png"))


if __name__ == "__main__":
    main()
