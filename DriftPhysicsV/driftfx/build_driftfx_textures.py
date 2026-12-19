"""Draw the drift effects' textures for driftfx.ytd.

usage: build_driftfx_textures.py <out_dir>

Writes to out_dir:
  puffs.dds       8 x 16 cells: 8 puff variants of 16 frames, 2 rows each: 4 billows, 2 with crests, 2 streamers; white,
                  for tinting, with grey shadows and black creases
  puffs_ink.dds   same cells: each puff's outline shape, drawn behind it in the ink color
  accents.dds     8 x 8 cells: 16 kinds of 4 frames, two kinds in a row; white
  nitro_side.dds  2 x 2 cells: a bundle of spikes to the right, 4 frames; white, with grey
  rings.dds       4 x 2 cells: two circles for the wheels, 4 frames each; white
  wings.dds       2 x 4 cells: the right wing's 5 frames, two opening and three spread; white, with black scratches
  aura_test.dds   2 x 1 cells, each twice as high as wide, for the aura's render test: a flame tongue and a curtain of
                  streaks; white, with soft alpha
  aura_test_core.dds  same cells: their brightest parts, drawn untinted over them
  cells/          each frame of puffs, accents, and wings as a PNG file, to draw over
  preview_*.png   all frames of each, on grey

tools/driftfx_preview renders videos of them with the game's motion.

A PNG file in drawn/ next to this script replaces the generated cell of the same name:
  puff_<variant>_<frame>.png    variants 1 to 8, frames 01 to 16: square, white where tinted, black creases
  accent_<kind>_<frame>.png     kinds 01 to 16, in the order of ACCENTS, frames 1 to 4: square, white
  wing_<frame>.png              frames 1 to 5: the right wing from behind the car, twice as wide as high, with the car at
                                the left edge and its roof 45% of the way down; white where tinted, and black
All have a transparent background.

Uses half the processor's cores. DDS files are BC3 with mipmaps. Needs NumPy, SciPy, and Pillow 11.2 or later.
"""
import io
import math
import os
import struct
import sys
from concurrent.futures import ProcessPoolExecutor

import numpy as np
from PIL import Image, ImageDraw
from scipy import interpolate, ndimage

HERE = os.path.dirname(os.path.abspath(__file__))
DRAWN = os.path.join(HERE, "drawn")

CELL, CELLS = 256, 8  # columns
VARIANTS, FRAMES = 8, 16
SS = 2  # supersampling
N = CELL * SS
MIPS = 5  # down to 16-texel cells
COVER = 0.78  # puff's radius over its cell's half width, so a puff d m wide is drawn d / COVER m wide

# Puff size over its life, meters, as in DriftSmoke.cs, to keep the outline's width about the same in the world.
SIZE_NEW, SIZE_OLD, INK_WIDTH = 0.25, 2.0, 0.035
INK_MAX = 0.12  # cell half widths

ACCENT_CELL, ACCENT_CELLS = 128, 8
NITRO_CELL, RING_CELL = 512, 256
WING_CELL, WING_FRAMES = (1024, 512), 5
WORKERS = max(1, (os.cpu_count() or 2) // 2)
WING_ROOT = 0.45  # how far down the cell the top of the wing is
AURA_CELL = (256, 512)  # width, height

axis = (np.arange(N) + 0.5) / N * 2 - 1
X, Y = np.meshgrid(axis, axis)  # cell coordinates, -1 to 1, Y down


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def puff_size(age):
    """Puff's width in meters at age 0 to 1: fast at first, so it is a cloud before it passes the camera."""
    return SIZE_NEW + (SIZE_OLD - SIZE_NEW) * (1 - (1 - age) ** 1.7)


def noise(seed, cells, stretch=1.0, shift=(0.0, 0.0)):
    """Smooth noise over the cell, 0 to 1, with features about 2 / cells wide; shift moves it right and down, in half widths."""
    rng = np.random.default_rng(seed)
    g = rng.random((int(cells * stretch) + 4, cells + 4))
    n = ndimage.map_coordinates(g, [(Y - shift[1] + 1) / 2 * cells * stretch + 1.5, (X - shift[0] + 1) / 2 * cells + 1.5], order=3, mode="grid-wrap")
    return np.clip((n - 0.5) * 1.15 + 0.5, 0, 1)


def halftone(pitch, angle=math.radians(12)):
    """Dot screen: 0 at the dots' centers to 1 between them. Each dot has six neighbors at the same distance, pitch."""
    u = (X * math.cos(angle) + Y * math.sin(angle)) / pitch
    v = (-X * math.sin(angle) + Y * math.cos(angle)) / pitch
    row = math.sqrt(3)
    # Two grids of rectangles, one at the middles of the other.
    d = np.minimum(np.hypot(u - np.round(u), v - np.round(v / row) * row),
                   np.hypot(u - np.floor(u) - 0.5, v - (np.floor(v / row) + 0.5) * row))
    return np.clip(d * row, 0, 1)


EDGE_SCREEN = halftone(0.07)  # breaks up the edges of old puffs
DOT_SCREEN = halftone(0.054)  # ink dots, and those between light and shadow
DOT_REACH, DOT_SIZE, DOT_LIGHT = 0.13, 0.57, 0.62  # how far dots reach from the ink, their largest size, and lightness
SHADE, SHADE_REACH = 0.72, 0.05  # lightness in the shadow, and how far its dots reach into the light


class Facets:
    """A lobe's corners around its center: an uneven polygon, for straight edges and sharp corners."""

    def __init__(self, rng, corners):
        step = 2 * math.pi / corners
        self.angles = np.sort((np.arange(corners) * step + rng.uniform(-0.24, 0.24, corners) * step + rng.uniform(0, step)) % (2 * math.pi))
        self.reach = rng.uniform(0.95, 1.10, corners)

    def radius(self, a):
        """Distance from the center to the edge at angles a, for a lobe of radius 1."""
        a = np.asarray(a) % (2 * math.pi)
        j = np.searchsorted(self.angles, a) % len(self.angles)
        i = j - 1
        a0, a1 = self.angles[i], self.angles[j]
        r0, r1 = self.reach[i], self.reach[j]
        span, t = (a1 - a0) % (2 * math.pi), (a - a0) % (2 * math.pi)
        return r0 * r1 * np.sin(span) / (r0 * np.sin(t) + r1 * np.sin(span - t))


class Lobe:
    """One faceted lump at a moment: center, radius, and turn; and how long its crease is, rad, 0 for none."""

    def __init__(self, x, y, r, turn, facets, crease=0.0):
        self.x, self.y, self.r, self.turn, self.facets, self.crease = x, y, r, turn, facets, crease

    def points(self, dx=0.0, dy=0.0, scale=1.0):
        return [(self.x + dx + self.r * scale * q * math.cos(a + self.turn), self.y + dy + self.r * scale * q * math.sin(a + self.turn))
                for a, q in zip(self.facets.angles, self.facets.reach)]

    def edge(self, a):
        """Points of the edge at angles a."""
        d = self.r * self.facets.radius(np.asarray(a) - self.turn)
        return self.x + d * np.cos(a), self.y + d * np.sin(a)

    def holds(self, x, y):
        return np.hypot(x - self.x, y - self.y) < self.r * self.facets.radius(np.arctan2(y - self.y, x - self.x) - self.turn)


def along(q, table):
    """Smooth path through table's rows at q, 0 to 1: each row is a place on the path and its values."""
    table = np.array(table)
    return interpolate.PchipInterpolator(table[:, 0], table[:, 1:])(np.clip(q, 0, 1))


class Billow:
    """
    Smoke that boils: lobes swell from the middle, rise, roll over the top to both sides, and fold under, while others
    follow them.
    """

    # Place on the way; then x to the side, y down, and radius.
    WAY = [(0.0, 0.04, 0.22, 0.10), (0.22, 0.12, -0.18, 0.24), (0.42, 0.26, -0.40, 0.31), (0.62, 0.50, -0.26, 0.31), (0.82, 0.54, 0.10, 0.25), (1.0, 0.26, 0.32, 0.10)]

    def __init__(self, seed):
        rng = np.random.default_rng(seed)
        self.speed = rng.uniform(0.62, 0.8)
        self.lobes = []
        for side in (-1, 1):
            start, size, count = rng.uniform(0, 1), rng.uniform(0.9, 1.12), int(rng.integers(4, 6))
            for i in range(count):
                self.lobes.append((side, start + i / count + rng.uniform(-0.05, 0.05), size * rng.uniform(0.85, 1.15), rng.uniform(-0.05, 0.05, 2),
                                   Facets(rng, int(rng.integers(7, 10))), rng.uniform(1.1, 1.8) if rng.random() < 0.3 else 0.0))
        self.body = [(x + rng.uniform(-0.04, 0.04), y, r, Facets(rng, 10)) for x, y, r in ((0.0, 0.04, 0.46), (-0.27, 0.27, 0.27), (0.27, 0.29, 0.26))]
        self.lean = rng.uniform(-0.08, 0.08)

    def at(self, f):
        out = [Lobe(x, y, r, 0.15 * f, facets) for x, y, r, facets in self.body]
        for side, start, size, off, facets, crease in self.lobes:
            q = (start + self.speed * f) % 1.0
            x, y, r = along(q, self.WAY)
            out.append(Lobe(side * x * size + off[0] + self.lean * (0.3 - y), y * size + off[1], r * size, side * 2.6 * q, facets, crease))
        return out


class Tongue:
    """A heap of smoke with pointed crests on top, which rise, curl over like waves, all to one side, and break off."""

    def __init__(self, seed, tongues):
        rng = np.random.default_rng(seed)
        self.body = [(x + rng.uniform(-0.04, 0.04), y, r, Facets(rng, 9), c) for x, y, r, c in
                     ((0.0, 0.30, 0.40, 0.0), (-0.36, 0.40, 0.28, 1.3), (0.38, 0.42, 0.27, 0.0), (0.22, 0.10, 0.30, 1.5), (-0.2, 0.08, 0.29, 0.0))]
        # Place of the base, first direction from straight up, side it curls to, length, thickness, and when it grows.
        self.tongues = [(*t, [Facets(rng, 8) for _ in range(10)], rng.uniform(0, 6)) for t in tongues]

    def at(self, f):
        out = [Lobe(x * (1 + 0.1 * f), y + 0.05 * f, r * (1 - 0.15 * smooth(0.4, 1.0, f)), 0.3 * f, facets, c) for x, y, r, facets, c in self.body]
        for base, lean, side, length, thick, start, facets, turn in self.tongues:
            grow = smooth(start - 0.3, start + 0.45, f)
            curl = side * (1.5 + 1.7 * smooth(start - 0.1, start + 0.7, f))
            x, y, n = base, 0.12, len(facets)
            step = length * (0.2 + 0.8 * grow) / n
            for i, shape in enumerate(facets):
                u = i / (n - 1)
                a = lean + curl * u ** 1.3
                x, y = x + step * math.sin(a), y - step * math.cos(a)
                r = thick * (1 - 0.9 * u ** 0.85) * (0.75 + 0.25 * grow)
                # Thins out below its curl, and lets go.
                r *= 1 - 0.9 * smooth(start + 0.5, start + 0.8, f) * math.exp(-((u - 0.45) / 0.15) ** 2)
                out.append(Lobe(x, y, r, turn + side * 1.2 * f, shape, 1.4 if i == 3 else 0.0))
        return out


class Streamer:
    """Smoke torn along by the wind: long strands to the left of a head, with waves that run along them."""

    def __init__(self, seed, strands):
        rng = np.random.default_rng(seed)
        self.strands = [(*s, [Facets(rng, 8) for _ in range(13)], rng.uniform(0, 6)) for s in strands]

    def at(self, f):
        out = []
        for y0, spread, length, thick, wave, facets, phase in self.strands:
            n = len(facets)
            for i, shape in enumerate(facets):
                u = i / (n - 1)
                x = 0.62 - u * length * (0.75 + 0.25 * smooth(0, 0.5, f))
                y = y0 + spread * u * (0.6 + 0.6 * f) + wave * (0.25 + u) * math.sin(6.0 * u - 6.5 * f + phase)
                # Thickest near the front, and pointed at both ends.
                r = thick * min(1.0, 0.45 + 2.2 * u) * (1 - 0.92 * u ** 1.4) * (1 + 0.15 * math.sin(phase * 3 + u * 11 - 6 * f))
                out.append(Lobe(x, y, r * (1 - 0.25 * smooth(0.5, 1.0, f)), phase + 2 * f, shape, 1.4 if i == 4 else 0.0))
        return out


# Variants, in the order of the atlas; DriftSmoke.cs knows which are which.
SHAPES = [
    Billow(141), Billow(152), Billow(163), Billow(174),
    Tongue(201, [(-0.40, -0.55, 1, 1.12, 0.31, 0.02), (-0.02, -0.40, 1, 1.38, 0.35, 0.12), (0.34, -0.15, 1, 0.96, 0.29, 0.22)]),
    Tongue(212, [(0.42, 0.60, -1, 1.25, 0.32, 0.14), (0.04, 0.35, -1, 1.02, 0.34, 0.0), (-0.32, 0.20, -1, 1.12, 0.29, 0.24)]),
    Streamer(301, [(-0.02, -0.04, 1.50, 0.30, 0.07), (0.16, 0.14, 1.30, 0.24, 0.06), (-0.17, -0.16, 1.15, 0.22, 0.06)]),
    Streamer(312, [(0.04, 0.06, 1.50, 0.31, 0.09), (-0.14, -0.10, 1.35, 0.25, 0.07), (0.20, 0.22, 0.95, 0.20, 0.05)]),
]


def reach_of(shape):
    """Scale that gives a shape the width of COVER over most of its life, within the cell with its outline."""
    far = []
    for f in np.linspace(0, 0.75, 13):
        far.append(max(math.hypot(x, y) for lobe in shape.at(f) for x, y in lobe.points()))
    return min(1.12 * COVER / float(np.mean(far)), 0.87 / max(far))


def lobes_at(variant, f):
    scale = REACH[variant]
    out = SHAPES[variant].at(f)
    for lobe in out:
        lobe.x, lobe.y, lobe.r = lobe.x * scale, lobe.y * scale, lobe.r * scale
    return [lobe for lobe in out if lobe.r > 0.025]


BILLOWS = 4  # the first variants
REACH = [reach_of(shape) for shape in SHAPES]


def to_pixels(points):
    return [((x + 1) / 2 * N, (y + 1) / 2 * N) for x, y in points]


def outline_distance(lobes):
    """Signed distance to the edge of all the lobes together, negative inside, in cell half widths."""
    img = Image.new("L", (N, N), 0)
    draw = ImageDraw.Draw(img)
    for lobe in lobes:
        draw.polygon(to_pixels(lobe.points()), fill=255)
    inside = np.asarray(img) > 0
    return (ndimage.distance_transform_edt(~inside) - ndimage.distance_transform_edt(inside)) / N * 2


def blade(draw, points, width, both=False):
    """
    Ink stroke along a path of straight pieces, as a brush cuts it: widest near its start, or its middle with both, and
    ending in a point.
    """
    points = np.array(points)
    seg = np.hypot(*np.diff(points, axis=0).T)
    at = np.concatenate([[0], np.cumsum(seg)])
    if at[-1] <= 0:
        return
    left, right = [], []
    # At the corners too, so they stay sharp.
    for t in np.unique(np.concatenate([np.linspace(0, 1, 24), at / at[-1]])):
        x, y = np.interp(t * at[-1], at, points[:, 0]), np.interp(t * at[-1], at, points[:, 1])
        i = min(len(seg) - 1, int(np.searchsorted(at, t * at[-1], side="right")) - 1)
        dx, dy = (points[i + 1] - points[i]) / max(seg[i], 1e-6)
        peak = 0.42 if both else 0.12
        w = width / 2 * (t / peak if t < peak else (1 - t) / (1 - peak))
        if not both:
            w = max(w, width / 2 * (1 - t) * 0.8)
        left.append((x - dy * w, y + dx * w))
        right.append((x + dy * w, y - dx * w))
    draw.polygon(to_pixels(left + right[::-1]), fill=255)


def edge_path(lobe, a0, span):
    """Points along a lobe's edge from angle a0 over span: its ends, and the corners between them."""
    way = 1 if span > 0 else -1
    stops = [0.0] + sorted(q for q in (((a + lobe.turn - a0) * way) % (2 * math.pi) for a in lobe.facets.angles) if 0.04 < q < abs(span) - 0.04) + [abs(span)]
    return [tuple(float(c) for c in lobe.edge(a0 + way * q)) for q in stops]


def creases(lobes, f):
    """
    Ink strokes inside: where a lobe's edge goes in among the others, it goes on for a while and ends in a point; a lobe
    that is all inside has one over its top.
    """
    img = Image.new("L", (N, N), 0)
    draw = ImageDraw.Draw(img)
    width = 0.06 + 0.015 * smooth(0.0, 0.3, f)
    angles = np.linspace(0, 2 * math.pi, 120, endpoint=False)
    for lobe in lobes:
        if lobe.crease == 0 or lobe.r < 0.09:
            continue
        x, y = lobe.edge(angles)
        inside = np.zeros(len(angles), bool)
        for other in lobes:
            if other is not lobe:
                inside |= other.holds(x, y)
        wide = width * min(1.0, 0.45 + lobe.r * 2)
        if inside.all():
            blade(draw, edge_path(lobe, -math.pi / 2 - lobe.crease * 0.6, lobe.crease * 1.2), wide * 0.9, True)
            continue
        # Places where the edge goes in, either way around; the higher one, since light comes from above.
        ends = [(y[i], angles[i], way) for way in (1, -1) for i in range(len(angles)) if inside[i] and not inside[(i - way) % len(angles)]]
        if ends:
            _, a, way = min(ends)
            blade(draw, edge_path(lobe, a - way * 0.08, way * lobe.crease), wide)
    return np.asarray(img, dtype=float) / 255


def lit(lobes):
    """
    1 in the light, from above, and 0 in the shadow: each lobe is lit on top, less the lower it is, with its own straight
    edges between. Lower lobes are in front.
    """
    tone = np.zeros((N, N), dtype=bool)
    for lobe in sorted(lobes, key=lambda q: q.y - (1 if q.r > 0.42 else 0)):
        low = float(np.clip(lobe.y / COVER + 0.35, 0, 1))
        masks = []
        for points in (lobe.points(), lobe.points(-0.12 * lobe.r, -(0.42 + 0.75 * low) * lobe.r, 1.02)):
            img = Image.new("L", (N, N), 0)
            ImageDraw.Draw(img).polygon(to_pixels(points), fill=255)
            masks.append(np.asarray(img) > 0)
        tone = np.where(masks[0], masks[1], tone)
    return tone.astype(float)


def warp(field, seed, amount):
    dx = (noise(seed, 5) - 0.5) * amount * N
    dy = (noise(seed + 1, 5) - 0.5) * amount * N
    i, j = np.mgrid[0:N, 0:N]
    return ndimage.map_coordinates(field, [i + dy, j + dx], order=1, mode="nearest")


def puff(variant, frame):
    """Tinted part's lightness, its alpha, and the solid shape without halftone, at N x N."""
    f = frame / (FRAMES - 1)
    lobes = lobes_at(variant, f)
    sdf = outline_distance(lobes)
    ink = creases(lobes, f)
    # A little different each frame, so the edges move as if drawn by hand.
    seed = 1000 * variant + 10 * frame
    still = 5000 + 10 * variant
    sdf = warp(warp(sdf, still, 0.03), seed, 0.014)
    ink = warp(warp(ink, still, 0.03), seed, 0.014)

    depth = -sdf
    # Breaks up into scraps from the outside in.
    # Thin shapes later, or they would be gone at once.
    thin = variant >= BILLOWS
    breakup = (0.68 if thin else 0.82) * smooth(0.5 if thin else 0.45, 1.0, f)
    # The holes rise with the smoke.
    flow = (0.0, -0.45 * f)
    n = 0.65 * noise(7000 + variant, 6, 1.3, flow) + 0.35 * noise(7100 + variant, 13, 1.3, flow)
    alive = n + 0.45 * np.clip(depth / 0.5, 0, 1) - (breakup * 1.08 + 0.05)
    margin = np.minimum(depth * 1.2, alive * 0.8) if breakup > 0 else depth * 1.2
    solid = margin > 0
    dots = (0.08 if thin else 0.13) * smooth(0.3, 0.85, f)
    alpha = margin > dots * EDGE_SCREEN ** 1.5 if dots > 0 else solid

    # Small ink dots that trail off from the creases and edges, in patches all over the puff.
    from_ink = np.minimum(np.clip(depth, 0, None), ndimage.distance_transform_edt(ink < 0.5) / N * 2)
    patches = smooth(0.52, 0.68, noise(still + 5, 7))
    light = np.where(DOT_SCREEN < DOT_SIZE * patches * np.clip(1 - from_ink / DOT_REACH, 0, 1), DOT_LIGHT, 1.0)
    # Shadow, with dots of it that shrink into the light.
    tone = warp(warp(lit(lobes), still, 0.03), seed, 0.014) > 0.5
    from_shade = ndimage.distance_transform_edt(tone | (depth <= 0)) / N * 2
    shade = ~tone | (DOT_SCREEN < 0.8 * np.clip(1 - from_shade / SHADE_REACH, 0, 1))
    light = light * np.where(shade, SHADE, 1.0)
    light = light * (1 - np.clip(ink * 1.5, 0, 1))
    return light, alpha.astype(float), solid


def ink_shape(solid, frame, seed):
    """Solid grown by the outline's width, uneven as if drawn with a brush and heavier below."""
    f = frame / (FRAMES - 1)
    width = min(INK_MAX, INK_WIDTH / (puff_size(f) / 2) * COVER)
    if not solid.any():
        return np.zeros((N, N))
    dist = ndimage.distance_transform_edt(~solid) / N * 2
    uneven = 0.55 + 0.9 * noise(seed, 5)
    below = int(round(width * 0.35 / 2 * N))
    lower = np.roll(dist, below, axis=0)
    lower[:below] = 2
    return np.clip((width * uneven - np.minimum(dist, lower)) * N / 2 + 0.5, 0, 1)


def down(a):
    return a.reshape(CELL, SS, CELL, SS).mean(axis=(1, 3))


def to_rgba(light, alpha):
    """Grey and alpha to RGBA, with the grey spread under transparent texels so filtering doesn't darken the edges."""
    a = np.clip(alpha, 0, 1)
    if (a > 0.5).any():
        idx = ndimage.distance_transform_edt(a <= 0.5, return_distances=False, return_indices=True)
        light = np.where(a > 0.5, light, light[tuple(idx)])
    v = np.clip(light * 255 + 0.5, 0, 255).astype(np.uint8)
    return np.dstack([v, v, v, (a * 255 + 0.5).astype(np.uint8)])


def read_drawn(name, size):
    """The cell drawn by hand in drawn/, as RGBA, or None."""
    path = os.path.join(DRAWN, name)
    return Image.open(path).convert("RGBa").resize(size, Image.LANCZOS).convert("RGBA") if os.path.exists(path) else None


def puff_cell(job):
    """A puff's cell, its outline's alpha, and whether it was drawn by hand."""
    v, k = job
    img = read_drawn(f"puff_{v + 1}_{k + 1:02d}.png", (N, N))
    if img:
        a = np.asarray(img, dtype=float) / 255
        light, alpha, solid = a[..., :3].mean(axis=2), a[..., 3], a[..., 3] > 0.5
    else:
        light, alpha, solid = puff(v, k)
    weight = down(alpha)
    grey = np.where(weight > 0, down(light * alpha) / np.maximum(weight, 1e-6), 1.0)
    return to_rgba(grey, weight), (down(ink_shape(solid, k, 9000 + 100 * v + k)) * 255 + 0.5).astype(np.uint8), img is not None


def build_puffs(cells_dir):
    fill = np.zeros((CELL * VARIANTS * FRAMES // CELLS, CELL * CELLS, 4), np.uint8)
    ink = np.zeros_like(fill)
    fill[..., :3] = ink[..., :3] = 255
    replaced = []
    jobs = [(v, k) for v in range(VARIANTS) for k in range(FRAMES)]
    with ProcessPoolExecutor(WORKERS) as pool:
        for i, (cell, outline, drawn) in enumerate(pool.map(puff_cell, jobs)):
            name = f"puff_{jobs[i][0] + 1}_{jobs[i][1] + 1:02d}.png"
            if drawn:
                replaced.append(name)
            Image.fromarray(cell).save(os.path.join(cells_dir, name))
            row, col = i // CELLS * CELL, i % CELLS * CELL
            fill[row:row + CELL, col:col + CELL] = cell
            ink[row:row + CELL, col:col + CELL, 3] = outline
    return fill, ink, replaced


# Accents

def brush(draw, points, width, s):
    """Polyline as a brush stroke, thin at both ends; points in cell coordinates."""
    points = np.array(points)
    seg = np.hypot(*np.diff(points, axis=0).T)
    at = np.concatenate([[0], np.cumsum(seg)])
    for t in np.linspace(0, 1, int(at[-1] * s)):
        x = np.interp(t * at[-1], at, points[:, 0])
        y = np.interp(t * at[-1], at, points[:, 1])
        w = width * min(1.0, 0.25 + 5 * t, 0.15 + 4 * (1 - t)) / 2
        px, py, pw = (x + 1) / 2 * s, (y + 1) / 2 * s, w / 2 * s
        draw.ellipse((px - pw, py - pw, px + pw, py + pw), fill=255)


def loop(rng, rx, ry, start, turns, wobble, n=26):
    """Points of a hand-drawn ellipse that goes around more than once and misses itself."""
    phase, out = rng.uniform(0, 6, 2), []
    for t in np.linspace(0, turns, max(6, int(n * turns))):
        a = start + 2 * math.pi * t
        r = 1 + wobble * math.sin(1.0 * a * 0.63 + phase[0]) + wobble * 0.6 * math.sin(a * 1.71 + phase[1])
        out.append((rx * r * math.cos(a), ry * r * math.sin(a)))
    return out


def turned(points, degrees):
    c, sn = math.cos(math.radians(degrees)), math.sin(math.radians(degrees))
    return [(x * c - y * sn, x * sn + y * c) for x, y in points]


# One drawing each: line(points, width) draws a stroke, j(a) is random within a, and k is the frame, 0 to 3: it appears, is
# whole, thins, and breaks up.

def cross(line, rng, j, k):
    size, width = [0.5, 0.8, 0.75, 0.55][k], [0.22, 0.2, 0.15, 0.08][k]
    line([(-size + j(), j()), (j(0.02), j(0.02)), (size + j(), j())], width)
    line([(j(), -size + j()), (j(0.02), j(0.02)), (j(), size + j())], width)


def scribble(line, rng, j, k):
    turns, pts = [5, 8, 10, 8][k], []
    for i in range(turns + 1):
        t, side = i / turns * 2 - 1, 1 if i % 2 else -1
        reach = 0.62 - 0.3 * abs(t)
        pts.append((t * 0.42 + side * reach + j(0.08), t * 0.22 - side * reach * 0.62 + j(0.05)))
    line(pts, [0.07, 0.07, 0.055, 0.035][k])


def sparks(line, rng, j, k):
    r0, r1 = [(0.10, 0.45), (0.25, 0.80), (0.48, 0.90), (0.70, 0.92)][k]
    for i in range(9):
        a = i / 9 * 2 * math.pi + j(0.25)
        p, q = r0 + j(0.06), r1 * rng.uniform(0.65, 1.0)
        if q > p + 0.05:
            line([(p * math.cos(a), p * math.sin(a)), (q * math.cos(a), q * math.sin(a))], [0.11, 0.10, 0.08, 0.05][k])


def streak(line, rng, j, k):
    # Sparks that fly right: a few fine needles apart from each other, which leave and break into dashes.
    same = np.random.default_rng(44)
    for i in range(5):
        a, length, width = math.radians((i - 2) * 10 + same.uniform(-4, 4)), same.uniform(0.8, 1.8), same.uniform(0.022, 0.04)
        start, end = [(0.05, 0.45), (0.3, 0.85), (0.6, 0.97), (0.85, 1.0)][k]
        at = lambda d: (-0.92 + d * math.cos(a), d * math.sin(a))
        p, q = length * (start + abs(j(0.1))), length * end
        if k < 2:
            line([at(p), at(q)], width * 1.15)
            continue
        # Dashes, shorter toward the end.
        while p < q - 0.03:
            d = min(q - p, rng.uniform(0.1, 0.25) if k == 2 else rng.uniform(0.04, 0.09))
            line([at(p), at(p + d)], width * [0, 0, 1.0, 0.85][k])
            p += d + rng.uniform(0.07, 0.14)


def star(line, rng, j, k):
    # Drawn in one go, as on paper: five lines that overshoot the corners.
    size = [0.55, 0.78, 0.8, 0.76][k]
    tips = [(size * math.sin(i * 0.8 * math.pi) + j(0.06), -size * math.cos(i * 0.8 * math.pi) + j(0.06)) for i in range(6)]
    for i in range([3, 5, 5, 5][k]):
        a, b = np.array(tips[i]), np.array(tips[i + 1])
        if k == 3:
            a, b = a + (b - a) * rng.uniform(0, 0.35), b - (b - a) * rng.uniform(0.1, 0.4)
        line([a - (b - a) * 0.05, (a + b) / 2 + j(0.02), b + (b - a) * 0.05], [0.10, 0.095, 0.07, 0.045][k])


def tall_cross(line, rng, j, k):
    size = [0.55, 0.9, 0.9, 0.8][k]
    for _ in range([2, 3, 3, 2][k]):
        line([(j(0.05), -size + j(0.08)), (j(0.04), size * [1, 1, 1, 0.5][k] + j(0.08))], [0.10, 0.10, 0.06, 0.04][k])
        line([(-size * 0.45 + j(), -0.28 * size + j(0.04)), (size * 0.45 + j(), -0.28 * size + j(0.04))], [0.10, 0.10, 0.06, 0.04][k])


def small_ring(line, rng, j, k):
    size = [0.45, 0.66, 0.74, 0.8][k]
    for _ in range([1, 2, 2, 3][k]):
        pts = loop(rng, size * rng.uniform(0.92, 1.08), size * 0.78 * rng.uniform(0.92, 1.08), rng.uniform(0, 6), [0.7, 1.1, 1.05, 0.22][k], 0.05)
        line(pts, [0.15, 0.13, 0.08, 0.06][k])


def hatching(line, rng, j, k):
    count = [4, 7, 7, 5][k]
    for i in range(count):
        x, reach = (i / (count - 1) * 2 - 1) * 0.6, [0.35, 0.62, 0.6, 0.4][k] * rng.uniform(0.6, 1.1)
        y = j(0.12)
        line([(x - 0.45 * reach + j(0.03), y + reach), (x + 0.45 * reach + j(0.03), y - reach)], [0.09, 0.085, 0.06, 0.04][k])


def dashes(line, rng, j, k):
    for i in range([3, 5, 5, 3][k]):
        x, y = [-0.3, 0.25, -0.05, 0.4, -0.5][i] + 0.12 * k + j(0.05), [-0.4, -0.12, 0.14, 0.42, 0.5][i] + j(0.05)
        half = [0.25, 0.42, 0.34, 0.18][k] * rng.uniform(0.6, 1.2)
        line([(x - half, y + 0.12 * half), (x + half, y - 0.12 * half)], [0.14, 0.13, 0.09, 0.06][k])


def jagged(line, rng, j, k):
    # Fast zigzag with long points, as scratched over a photo.
    count, pts = [4, 7, 8, 6][k], []
    for i in range(count + 1):
        t, side = i / count * 2 - 1, 1 if i % 2 else -1
        pts.append((t * 0.75 + side * 0.16 + j(0.07), side * rng.uniform(0.35, 0.85) * (1 - 0.35 * abs(t)) - 0.15 * t))
    if k < 3:
        line(pts, [0.10, 0.095, 0.06, 0.04][k])
    else:
        for a, b in zip(pts, pts[1:]):
            line([a, tuple(np.array(a) + (np.array(b) - a) * rng.uniform(0.3, 0.8))], 0.05)


def jagged_cross(line, rng, j, k):
    # Two bundles of scratches across each other.
    for angle in (28, -42):
        for _ in range([3, 5, 5, 3][k]):
            half, y = [0.5, 0.92, 0.85, 0.5][k] * rng.uniform(0.6, 1.0), rng.normal(0, 0.1)
            x = j(0.15) + (j(0.4) if k == 3 else 0)
            line(turned([(x - half, y), (x, y * 0.6 + j(0.03)), (x + half, y * 0.3)], angle + j(6)), [0.10, 0.09, 0.06, 0.04][k] * rng.uniform(0.6, 1.1))


def arc(line, rng, j, k):
    for i in range([1, 3, 3, 2][k]):
        r = [0.6, 0.72, 0.8, 0.86][k] * (1 - 0.17 * i)
        a0, a1 = [(-0.9, 0.3), (-1.1, 1.1), (-0.7, 1.2), (0.2, 1.2)][k]
        line([(r * math.cos(a) - 0.2 + j(0.015), r * math.sin(a) + j(0.015)) for a in np.linspace(a0 + j(0.15), a1 + j(0.15), 14)], [0.12, 0.11, 0.07, 0.045][k])


def swoosh(line, rng, j, k):
    for i in range([2, 4, 4, 3][k]):
        x0, x1 = [(-0.9, 0.0), (-0.9, 0.85), (-0.4, 0.9), (0.2, 0.92)][k]
        bow, y = 0.42 + j(0.06), (i - 1.5) * 0.13 + j(0.03)
        line([(x, y + bow * (x * x - 0.4)) for x in np.linspace(x0 + abs(j(0.2)), x1 - abs(j(0.2)), 12)], [0.11, 0.10, 0.065, 0.045][k] * rng.uniform(0.6, 1.1))


# In the order of the atlas, as in DriftAccents.cs; the rest of the 16 kinds are free.
ACCENTS = [cross, scribble, sparks, streak, star, tall_cross, small_ring, hatching, dashes, jagged, jagged_cross, arc, swoosh]


def stroke_cell(size, seed, paint):
    """Alpha of a cell of white strokes, from paint(line, rng, j)."""
    s = size * 4
    rng = np.random.default_rng(seed)
    img = Image.new("L", (s, s), 0)
    draw = ImageDraw.Draw(img)
    paint(lambda points, width: brush(draw, points, width, s), rng, lambda a=0.05: rng.uniform(-a, a))
    return np.asarray(img.resize((size, size), Image.LANCZOS))


def build_accents(cells_dir):
    size = ACCENT_CELL
    out = np.zeros((size * ACCENT_CELLS, size * ACCENT_CELLS, 4), np.uint8)
    out[..., :3] = 255
    replaced = []
    for kind in range(ACCENT_CELLS * 2):
        for k in range(4):
            name = f"accent_{kind + 1:02d}_{k + 1}.png"
            row, col = kind // 2 * size, (kind % 2 * 4 + k) * size
            img = read_drawn(name, (size, size))
            if img:
                replaced.append(name)
                a = np.asarray(img, dtype=float) / 255
                out[row:row + size, col:col + size] = to_rgba(a[..., :3].mean(axis=2), a[..., 3])
            elif kind < len(ACCENTS):
                out[row:row + size, col:col + size, 3] = stroke_cell(size, 300 + 10 * kind + k, lambda line, rng, j: ACCENTS[kind](line, rng, j, k))
                Image.fromarray(out[row:row + size, col:col + size]).save(os.path.join(cells_dir, name))
    return out, replaced


def build_rings():
    """Two circles scribbled around a wheel: drawn on, whole, gone over again, and broken up."""
    size = RING_CELL
    out = np.zeros((size * 2, size * 4, 4), np.uint8)
    out[..., :3] = 255

    def paint(line, rng, j, k, kind):
        if kind == 0:
            # Thin, around several times.
            if k < 3:
                for _ in range([1, 4, 5][k]):
                    # Each time around misses the others.
                    pts = loop(rng, 0.75 * rng.uniform(0.9, 1.1), 0.75 * rng.uniform(0.9, 1.1), rng.uniform(0, 6.3), [0.85, 1.15, 1.1][k], 0.05, 40)
                    x, y = j(0.05), j(0.05)
                    line([(p + x, q + y) for p, q in pts], [0.05, 0.034, 0.026][k])
                if k > 0:
                    # A quick scribble where the pen leaves it.
                    line([(0.35 + 0.07 * i + (0.16 if i % 2 else -0.12) + j(0.03), 0.72 - 0.08 * i + (-0.2 if i % 2 else 0.14) + j(0.03)) for i in range(8)], 0.028)
        elif k < 3:
            # Thick, about twice around.
            for _ in range([1, 2, 3][k]):
                x, y = j(0.04), j(0.04)
                pts = loop(rng, 0.78 * rng.uniform(0.92, 1.08), 0.78 * rng.uniform(0.92, 1.08), rng.uniform(1.8, 2.8), [0.7, 1.1, 1.05][k], 0.05, 40)
                line([(p + x, q + y) for p, q in pts], [0.085, 0.07, 0.045][k])
        if k == 3:
            for _ in range(9 if kind == 0 else 6):
                r = 0.82 * rng.uniform(0.93, 1.1)
                line(loop(rng, r, r, rng.uniform(0, 6.3), rng.uniform(0.05, 0.14), 0.02, 60), 0.03 if kind == 0 else 0.05)

    for kind in range(2):
        for k in range(4):
            out[kind * size:(kind + 1) * size, k * size:(k + 1) * size, 3] = stroke_cell(size, 500 + 10 * kind + k, lambda line, rng, j: paint(line, rng, j, k, kind))
    return out


def build_nitro_side():
    """Long spikes out of the middle of the left edge: they shoot out, are whole, leave, and break up."""
    size, s = NITRO_CELL, NITRO_CELL * 2
    out = np.zeros((size * 2, size * 2, 4), np.uint8)
    # Grain in streaks along the spikes.
    grain = ndimage.zoom(np.random.default_rng(77).random((s // 5, s // 40 + 1)), (5.0, 41.0), order=1)[:s, :s]
    grain = np.pad(grain, ((0, s - grain.shape[0]), (0, s - grain.shape[1])), mode="edge")
    for k in range(4):
        # The same spikes in each frame.
        rng, tremble = np.random.default_rng(61), np.random.default_rng(600 + k)
        light, alpha = Image.new("L", (s, s), 0), Image.new("L", (s, s), 0)
        dl, da = ImageDraw.Draw(light), ImageDraw.Draw(alpha)
        px = lambda q: [((x + 1) / 2 * s, (y + 1) / 2 * s) for x, y in q]
        start, end, thin = [(0.0, 0.5, 1.0), (0.02, 1.0, 1.0), (0.28, 1.0, 0.7), (0.6, 1.0, 0.4)][k]
        for i in range(17):
            a = math.radians((i / 16 * 2 - 1) * 24 + rng.normal(0, 2.5) + tremble.normal(0, 0.6))
            length, wide, y0 = rng.uniform(1.0, 1.86) * (1 - 0.15 * abs(i / 8 - 1)), rng.uniform(0.028, 0.075), (i / 16 * 2 - 1) * 0.16
            p, q = start * length * tremble.uniform(0.8, 1.15), end * length * tremble.uniform(0.93, 1.0)
            if q < p + 0.08:
                continue
            at = lambda d, w: (-0.96 + d * math.cos(a) - w * math.sin(a), y0 + d * math.sin(a) + w * math.cos(a))
            belly, w = p + (q - p) * 0.3, wide * thin
            shape = [at(p, 0), at(belly, w), at(q, 0), at(belly, -w)]
            da.polygon(px(shape), fill=255)
            dl.polygon(px(shape), fill=185)
            # Light edges, as of torn paper.
            dl.line(px([shape[0], shape[1], shape[2]]), fill=255, width=max(4, int(11 * thin)))
            dl.line(px([shape[0], shape[3], shape[2]]), fill=255, width=max(3, int(7 * thin)))
            # Loose scratches beside it.
            if tremble.random() < 0.6:
                b = at(p + (q - p) * 0.35, w * 1.8), at(p + (q - p) * tremble.uniform(0.6, 0.9), w * 1.1)
                da.line(px(b), fill=255, width=6)
                dl.line(px(b), fill=255, width=6)
        l, a = np.asarray(light, dtype=float) / 255, np.asarray(alpha, dtype=float) / 255
        # Grain toward the car.
        yy, xx = np.mgrid[0:s, 0:s] / s * 2 - 1
        a = a * ((grain > 0.58 * smooth(0.35, -0.8, xx)) | (l > 0.9))
        mean = lambda m: m.reshape(size, 2, size, 2).mean(axis=(1, 3))
        weight = mean(a)
        row, col = k // 2 * size, k % 2 * size
        out[row:row + size, col:col + size] = to_rgba(np.where(weight > 0, mean(l * a) / np.maximum(weight, 1e-6), 1.0), weight)
    return out


# The spread right wing's lines, x from the car to the tip and y down from the top, in widths of the wing.
WING_LINES = [
    ((0.007, 0.151), (0.055, 0.037)), ((0.050, 0.042), (0.210, 0.000)), ((0.200, 0.000), (0.390, 0.006)), ((0.370, 0.004), (1.000, 0.085)),
    ((1.000, 0.080), (0.500, 0.131)), ((0.487, 0.108), (0.553, 0.232)), ((0.572, 0.186), (0.316, 0.179)), ((0.338, 0.130), (0.376, 0.232)),
    ((0.378, 0.226), (0.112, 0.246)), ((0.195, 0.176), (0.274, 0.264)), ((0.099, 0.198), (0.121, 0.252)),
]
# Places scrubbed over, as for emphasis: line, part of the way along it, and length.
WING_SCRUBS = [(2, 0.75, 0.10), (5, 0.45, 0.10), (7, 0.6, 0.07), (9, 0.5, 0.07)]


def draw_wing(frame):
    """The right wing as scratchy lines: each is a few thin strokes that miss the corners, over black ones a little off."""
    w, h = WING_CELL[0] * 2, WING_CELL[1] * 2
    rng = np.random.default_rng(80 + frame)
    img = Image.new("RGBA", (w, h), (255, 255, 255, 0))
    draw = ImageDraw.Draw(img)
    # Length, lift in degrees, and depth.
    scale, lift, deep = [(0.45, 22, 1.0), (0.78, 13, 1.0), (1.0, 0, 0.97), (1.0, -3, 0.82), (0.98, 5, 1.0)][frame]
    c, sn = math.cos(math.radians(lift)), math.sin(math.radians(lift))

    def place(q):
        x, y = q[0] * scale, q[1] * (0.6 + 0.4 * scale) * deep
        return np.array([0.04 + 0.91 * (x * c + y * sn), WING_ROOT * 0.5 + 0.91 * (-x * sn + y * c)]) * w

    def scratch(a, b, width, color):
        """Thin stroke, uneven and pointed at both ends."""
        d = b - a
        length = np.hypot(*d)
        if length < 2:
            return
        n = np.array([-d[1], d[0]]) / length
        bow = rng.normal(0, 0.004) * length
        left, right = [], []
        for t in np.linspace(0, 1, 14):
            at = a + d * t + n * bow * 4 * t * (1 - t)
            half = width / 2 * min(1.0, 0.2 + 6 * t, 0.1 + 4 * (1 - t)) * rng.uniform(0.6, 1.25)
            left.append(tuple(at + n * half))
            right.append(tuple(at - n * half))
        draw.polygon(left + right[::-1], fill=color)

    def line(a, b, count, spread, low, high, color, shift=(0.0, 0.0)):
        a, b = place(a) + np.array(shift) * w, place(b) + np.array(shift) * w
        d = (b - a) / max(1.0, np.hypot(*(b - a)))
        n = np.array([-d[1], d[0]])
        for _ in range(count):
            over = rng.uniform(-0.015, 0.045, 2) * w * scale
            off = rng.normal(0, spread, 2) * w
            p, q = a - d * over[0] + n * off[0], b + d * over[1] + n * off[1]
            if rng.random() < 0.4:  # some stop short, or start late
                cut_ = rng.uniform(0.35, 0.8)
                p, q = (p, p + (q - p) * cut_) if rng.random() < 0.5 else (q + (p - q) * cut_, q)
            scratch(p, q, rng.uniform(low, high) * w, color)

    black, white = (0, 0, 0, 255), (255, 255, 255, 255)
    for a, b in WING_LINES:
        line(a, b, 5, 0.0062, 0.0025, 0.009, black, (0.004, 0.006))
    for a, b in WING_LINES:
        line(a, b, 8, 0.0046, 0.0012, 0.0046, white)
    for i, t, length in WING_SCRUBS:
        a, b = np.array(WING_LINES[i][0]), np.array(WING_LINES[i][1])
        d = (b - a) / np.hypot(*(b - a))
        mid = a + (b - a) * (t + rng.uniform(-0.12, 0.12))
        line(mid - d * length / 2, mid + d * length / 2, 10, 0.0075, 0.002, 0.0065, white)
    return img.resize(WING_CELL, Image.LANCZOS)


def build_wings(cells_dir):
    w, h = WING_CELL
    out = np.zeros((h * 4, w * 2, 4), np.uint8)
    out[..., :3] = 255
    replaced = []
    for k in range(WING_FRAMES):
        name = f"wing_{k + 1}.png"
        img = read_drawn(name, WING_CELL)
        if img:
            replaced.append(name)
        else:
            img = draw_wing(k)
        img.save(os.path.join(cells_dir, name))
        a = np.asarray(img, dtype=float) / 255
        row, col = k // 2 * h, k % 2 * w
        out[row:row + h, col:col + w] = to_rgba(a[..., :3].mean(axis=2), a[..., 3])
    return out, replaced


# Aura test

def streaks(seed, across, along, shape):
    """Smooth noise, 0 to 1, with about `across` features across the cell and `along` up it; shape is height, width."""
    h, w = shape
    rng = np.random.default_rng(seed)
    g = rng.random((along + 4, across + 4))
    yy, xx = np.meshgrid((np.arange(h) + 0.5) / h * along + 1.5, (np.arange(w) + 0.5) / w * across + 1.5, indexing="ij")
    return np.clip(ndimage.map_coordinates(g, [yy, xx], order=3, mode="grid-wrap"), 0, 1)


def aura_axes():
    """Cell coordinates: X -1 to 1 across, Y 0 at the bottom to 1 at the top."""
    w, h = AURA_CELL
    return np.meshgrid((np.arange(w) + 0.5) / w * 2 - 1, 1 - (np.arange(h) + 0.5) / h)


def aura_tongue():
    """A flame tongue, widest low and tapering to a bent tip, with faint streaks: alpha, and the core's alpha."""
    X, Y = aura_axes()
    bend = 0.18 * np.sin(Y * 3.0 + 0.5) * Y
    half = 0.45 * (1 - Y) ** 0.6 + 0.03
    d = np.abs(X - bend) / half
    grain = 0.7 + 0.3 * streaks(1, 14, 3, X.shape)
    fade = smooth(0.0, 0.1, Y) * (1 - smooth(0.7, 1.0, Y))
    alpha = np.clip(1 - d, 0, 1) ** 1.6 * fade * grain
    core = np.clip(1 - d / 0.4, 0, 1) ** 2 * smooth(0.04, 0.2, Y) * (1 - smooth(0.45, 0.85, Y))
    return alpha, core


def aura_curtain():
    """A curtain of fine vertical streaks, brightest at the base, with glitter: alpha, and the core's alpha."""
    X, Y = aura_axes()
    lines = streaks(2, 48, 4, X.shape) ** 4 * 3
    base = (1 - Y) ** 2
    sides = 1 - smooth(0.6, 1.0, np.abs(X))
    fade = smooth(0.0, 0.04, Y) * (1 - smooth(0.5, 1.0, Y))
    alpha = np.clip(0.3 * base + lines * (0.35 + 0.65 * (1 - Y)), 0, 1) * sides * fade
    rng = np.random.default_rng(3)
    glitter = np.zeros_like(X)
    for x0, y0 in zip(rng.uniform(-0.7, 0.7, 40), rng.uniform(0.05, 0.8, 40)):
        glitter += np.exp(-(((X - x0) * 64) ** 2 + ((Y - y0) * 128) ** 2))
    core = np.clip(lines * base * 1.5 + glitter, 0, 1) * sides * fade
    return np.clip(alpha + glitter, 0, 1), core


def build_aura_test():
    w, h = AURA_CELL
    fill = np.zeros((h, w * 2, 4), np.uint8)
    core = np.zeros_like(fill)
    for i, cell in enumerate((aura_tongue, aura_curtain)):
        alpha, bright = cell()
        fill[:, i * w:(i + 1) * w] = to_rgba(np.ones_like(alpha), alpha)
        core[:, i * w:(i + 1) * w] = to_rgba(np.ones_like(bright), bright)
    return fill, core


# DDS

def halve(a):
    """Next mip level, with colors weighted by alpha."""
    h, w = a.shape[:2]
    b = a.reshape(h // 2, 2, w // 2, 2, 4).astype(float)
    weight = b[..., 3:] + 1e-3
    rgb = (b[..., :3] * weight).sum(axis=(1, 3)) / weight.sum(axis=(1, 3))
    return np.clip(np.dstack([rgb, b[..., 3].mean(axis=(1, 3))]) + 0.5, 0, 255).astype(np.uint8)


def write_dds(a, path):
    """Writes RGBA as a BC3 DDS with MIPS levels."""
    h, w = a.shape[:2]
    data = b""
    level = a
    for _ in range(MIPS):
        buf = io.BytesIO()
        Image.fromarray(level).save(buf, "DDS", pixel_format="DXT5")
        size = (level.shape[0] // 4) * (level.shape[1] // 4) * 16
        data += buf.getvalue()[-size:]
        level = halve(level)
    flags = 0x1 | 0x2 | 0x4 | 0x1000 | 0x20000 | 0x80000  # caps, height, width, pixel format, mip count, linear size
    pf = struct.pack("<2I4s5I", 32, 0x4, b"DXT5", 0, 0, 0, 0, 0)
    header = struct.pack("<7I", 124, flags, h, w, (h // 4) * (w // 4) * 16, 0, MIPS) + bytes(44) + pf
    header += struct.pack("<5I", 0x1000 | 0x8 | 0x400000, 0, 0, 0, 0)  # texture, complex, mipmap
    with open(path, "wb") as f:
        f.write(b"DDS " + header + data)


# Preview

INK = (0x08, 0x07, 0x08)
YELLOW, GREEN, GREY = (0xF0, 0xE7, 0x08), (0x04, 0xDC, 0x04), (0x80, 0x82, 0x80)
PALETTES = {  # smoke colors by age, and accents
    "Yellow": ([YELLOW, GREEN, GREY], [YELLOW, GREEN]),
    "YellowGrey": ([YELLOW, GREY], [YELLOW, (0xD0, 0xD2, 0xD0)]),
    "LimeBlue": ([(0xB4, 0xD8, 0x1E), (0x2C, 0x6E, 0xB0)], [(0xC8, 0xE6, 0x30), (0x8C, 0xC8, 0xF0)]),
    "PinkPurple": ([(0xFF, 0x4F, 0xA8), (0x5B, 0x3A, 0xA8)], [(0xFF, 0x7A, 0xC0), (0x6C, 0xE0, 0xF0)]),
    "OrangeRed": ([(0xFF, 0xA0, 0x18), (0xA8, 0x28, 0x24)], [(0xFF, 0xC8, 0x40), (0xFF, 0xFF, 0xFF)]),
    "White": ([(0xF4, 0xF4, 0xF0), (0x8C, 0x90, 0x98)], [(0xFF, 0xFF, 0xFF), (0xC0, 0xC4, 0xCC)]),
    "RedBlue": ([(0xF0, 0x28, 0x30), (0x24, 0x50, 0xD0)], [(0xFF, 0x50, 0x50), (0x60, 0xA0, 0xFF)]),
    "GreenPink": ([(0x90, 0xF0, 0x98), (0xFF, 0xF0, 0xC0), (0xFF, 0x70, 0xB8)], [(0xB0, 0xFF, 0xB0), (0xFF, 0x98, 0xD0)]),
    "PurpleGrey": ([(0x98, 0x40, 0xF0), GREY], [(0xB8, 0x78, 0xFF), (0xE0, 0xE0, 0xE8)]),
    "CottonCandy": ([(0x84, 0xD4, 0xFF), (0xFF, 0x94, 0xCC), (0xFF, 0xF4, 0xFA)], [(0xA8, 0xE4, 0xFF), (0xFF, 0xB0, 0xDC)]),
    "BlueSky": ([(0x24, 0x64, 0xD8), (0x78, 0xC8, 0xF8), (0xF6, 0xFB, 0xFF)], [(0x78, 0xC8, 0xF8), (0xFF, 0xFF, 0xFF)]),
}


def ramp(colors, t):
    # Holds the new color, then changes quickly, so most puffs are one of the palette's colors.
    t = float(smooth(0.1, 0.36, t))
    t = min(max(t, 0.0), 0.9999) * (len(colors) - 1)
    i = int(t)
    return np.array(colors[i]) + (np.array(colors[i + 1]) - np.array(colors[i])) * (t - i)


def on_grey(layers, size):
    """Atlases, each with its tint, over each other on asphalt grey."""
    out = Image.new("RGBA", (layers[0][0].shape[1], layers[0][0].shape[0]), (58, 60, 64, 255))
    for atlas, tint in layers:
        a = atlas.astype(float)
        a[..., :3] *= np.array(tint) / 255
        out.alpha_composite(Image.fromarray(a.astype(np.uint8)))
    return out.convert("RGB").resize(size, Image.LANCZOS)


def main():
    out_dir = sys.argv[1]
    cells_dir = os.path.join(out_dir, "cells")
    os.makedirs(cells_dir, exist_ok=True)
    fill, ink, replaced = build_puffs(cells_dir)
    accents, replaced_accents = build_accents(cells_dir)
    nitro, rings = build_nitro_side(), build_rings()
    wings, replaced_wings = build_wings(cells_dir)
    aura, aura_core = build_aura_test()
    for name, a in (("puffs", fill), ("puffs_ink", ink), ("accents", accents), ("nitro_side", nitro), ("rings", rings), ("wings", wings),
                    ("aura_test", aura), ("aura_test_core", aura_core)):
        write_dds(a, os.path.join(out_dir, name + ".dds"))
    on_grey([(ink, INK), (fill, (0x78, 0xC8, 0xF8))], (1280, 2560)).save(os.path.join(out_dir, "preview_frames.png"))
    on_grey([(accents, (255, 255, 255))], (1024, 1024)).save(os.path.join(out_dir, "preview_accents.png"))
    on_grey([(nitro, (0xFF, 0x7A, 0xC0))], (1024, 1024)).save(os.path.join(out_dir, "preview_nitro_side.png"))
    on_grey([(rings, (0xFF, 0x7A, 0xC0))], (1024, 512)).save(os.path.join(out_dir, "preview_rings.png"))
    on_grey([(wings, (0xA8, 0xE4, 0xFF))], (2048, 2048)).save(os.path.join(out_dir, "preview_wings.png"))
    on_grey([(aura, (0xB8, 0x78, 0xFF)), (aura_core, (255, 255, 255))], (1024, 1024)).save(os.path.join(out_dir, "preview_aura_test.png"))
    print("drawn cells used:", ", ".join(replaced + replaced_accents + replaced_wings) or "none")


if __name__ == "__main__":
    main()
