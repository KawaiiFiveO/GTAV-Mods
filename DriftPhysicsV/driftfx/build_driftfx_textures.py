"""Draw the drift effects' textures for driftfx.ytd.

usage: build_driftfx_textures.py <out_dir>

Writes to out_dir:
  puffs.dds      8 x 8 cells: 4 puff variants of 16 frames, 2 rows each; white, for tinting, with grey
                 shadows and black creases
  puffs_ink.dds  same cells: each puff's outline shape, drawn behind it in the ink color
  accents.dds    4 x 4 cells: a row each of crosses, scribbles, sparks, and streaks pointing right, 4 frames each; white
  wings.dds      2 x 2 cells: the right wing's 4 frames, two opening and two spread; white, with black scratches
  cells/         each puff and wing frame as a PNG file, to draw over
  preview_*.png  puff frames, accents, wings, and a simulated drift in each palette

Previews of drifts are still images with simple motion; tools/driftfx_preview renders videos with the game's own.

A PNG file in drawn/ next to this script replaces the generated puff of the same name, puff_<variant>_<frame>.png with
variants 1 to 4 and frames 01 to 16: square, transparent background, white where tinted, black creases. wing_<frame>.png,
frames 1 to 4, replaces a wing: the right wing from behind the car, twice as wide as high, with the car at the left edge
and its roof 45% of the way down; white where tinted, and black.

DDS files are BC3 with mipmaps. Needs NumPy, SciPy, and Pillow 11.2 or later.
"""
import io
import math
import os
import struct
import sys

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage

HERE = os.path.dirname(os.path.abspath(__file__))
DRAWN = os.path.join(HERE, "drawn")

CELL, CELLS = 256, 8
VARIANTS, FRAMES = 4, 16
SS = 2  # supersampling
N = CELL * SS
MIPS = 5  # down to 16-texel cells
COVER = 0.78  # puff's radius over its cell's half width, so a puff d m wide is drawn d / COVER m wide

# Puff size over its life, meters, as in DriftSmoke.cs, to keep the outline's width about the same in the world.
SIZE_NEW, SIZE_OLD, INK_WIDTH = 0.25, 2.0, 0.035
INK_MAX = 0.12  # cell half widths

ACCENT_CELL, ACCENT_CELLS = 128, 4
WING_CELL, WING_FRAMES = (1024, 512), 4
WING_SIZE, WING_ROOT = 3.3, 0.45  # cell's width in the world, meters, and how far down it the top of the wing is

axis = (np.arange(N) + 0.5) / N * 2 - 1
X, Y = np.meshgrid(axis, axis)  # cell coordinates, -1 to 1, Y down


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def puff_size(age):
    """Puff's width in meters at age 0 to 1: fast at first, so it is a cloud before it passes the camera."""
    return SIZE_NEW + (SIZE_OLD - SIZE_NEW) * (1 - (1 - age) ** 1.7)


def noise(seed, cells, stretch=1.0):
    """Smooth noise over the cell, 0 to 1, with features about 2 / cells wide."""
    rng = np.random.default_rng(seed)
    g = rng.random((int(cells * stretch) + 4, cells + 4))
    n = ndimage.map_coordinates(g, [(Y + 1) / 2 * cells * stretch + 1.5, (X + 1) / 2 * cells + 1.5], order=3, mode="nearest")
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
        """Distance from the center to the edge at angle a, for a lobe of radius 1."""
        a = a % (2 * math.pi)
        j = int(np.searchsorted(self.angles, a)) % len(self.angles)
        i = j - 1
        a0, a1 = self.angles[i], self.angles[j]
        r0, r1 = self.reach[i], self.reach[j]
        span, t = (a1 - a0) % (2 * math.pi), (a - a0) % (2 * math.pi)
        return r0 * r1 * math.sin(span) / (r0 * math.sin(t) + r1 * math.sin(span - t))

    def points(self, x, y, r):
        return [(x + r * q * math.cos(a), y + r * q * math.sin(a)) for a, q in zip(self.angles, self.reach)]


class Lobes:
    """
    One variant's lobes, as a cumulus cloud of faceted shapes: a center, and a ring that swells out of it, larger on
    top. Inner lobes only add creases.
    """

    def __init__(self, variant):
        rng = np.random.default_rng(140 + variant)
        self.n = [8, 7, 9, 8][variant]
        self.angle = np.arange(self.n) / self.n * 2 * math.pi + rng.uniform(-0.22, 0.22, self.n) + rng.uniform(0, 6)
        top = (1 - np.sin(self.angle)) / 2  # Y is down
        self.dist = rng.uniform(0.40, 0.56, self.n)
        self.radius = rng.uniform(0.22, 0.30, self.n) + 0.13 * top
        self.start = rng.uniform(0.0, 0.15, self.n)
        self.turn = rng.uniform(-0.2, 0.2, self.n)
        self.length = rng.uniform(0.9, 1.6, self.n)
        self.length[rng.permutation(self.n)[:self.n // 2 + 1]] = 0  # most notches stay plain, for large flat areas
        self.facets = [Facets(rng, int(rng.integers(7, 10))) for _ in range(self.n)] + [Facets(rng, 11)]
        # Inner lobes: x, y, radius, where the stroke starts, its length, and shape; over the top of each.
        self.inner = []
        for x, y in ((-0.2, 0.12), (0.2, -0.04)):
            left = rng.random() < 0.5
            a0 = math.radians(rng.uniform(165, 205) if left else rng.uniform(-25, 15))
            self.inner.append((x + rng.uniform(-0.09, 0.09), y + rng.uniform(-0.09, 0.09), rng.uniform(0.24, 0.34), a0,
                               rng.uniform(1.4, 2.1) * (1 if left else -1), Facets(rng, 6)))

    def at(self, f):
        """Lobes at life f, 0 to 1: center x, y, and radius; the last one is the center."""
        grow = 0.35 + 0.65 * smooth(0, 0.3, f - self.start + 0.04)
        a = self.angle + self.turn * f
        d = self.dist * (0.62 + 0.38 * grow)
        r = self.radius * (0.8 + 0.2 * grow + 0.1 * f)
        center = 0.56 - 0.06 * smooth(0, 0.4, f)
        circles = np.stack([np.append(d * np.cos(a), 0.0), np.append(d * np.sin(a), 0.0), np.append(r, center)], axis=1)
        reach = np.mean(np.sort(np.hypot(circles[:, 0], circles[:, 1]) + circles[:, 2])[-4:])
        return circles * (COVER / reach)


def to_pixels(points):
    return [((x + 1) / 2 * N, (y + 1) / 2 * N) for x, y in points]


def outline_distance(lobes, circles):
    """Signed distance to the edge of all the lobes together, negative inside, in cell half widths."""
    img = Image.new("L", (N, N), 0)
    draw = ImageDraw.Draw(img)
    for (x, y, r), facets in zip(circles, lobes.facets):
        draw.polygon(to_pixels(facets.points(x, y, r)), fill=255)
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


def edge_path(facets, x, y, r, a0, span):
    """Points along a lobe's edge from angle a0 over span: its ends, and the corners between them."""
    way = 1 if span > 0 else -1
    stops = [0.0] + sorted(q for q in (((a - a0) * way) % (2 * math.pi) for a in facets.angles) if 0.04 < q < abs(span) - 0.04) + [abs(span)]
    out = []
    for q in stops:
        a = a0 + way * q
        d = r * facets.radius(a)
        out.append((x + d * math.cos(a), y + d * math.sin(a)))
    return out


def spur(draw, path, length, width):
    """Short cut off the stroke's first corner, straight on past it."""
    if len(path) < 3:
        return
    (x0, y0), (x1, y1) = path[0], path[1]
    d = math.hypot(x1 - x0, y1 - y0)
    if d > 0.03:
        blade(draw, [(x1 - (x1 - x0) / d * 0.03, y1 - (y1 - y0) / d * 0.03), (x1 + (x1 - x0) / d * length, y1 + (y1 - y0) / d * length)], width)


def creases(lobes, circles, f):
    """
    Strokes that carry a lobe's edge on into its neighbor, from the notch between them, turning down on both sides, and
    strokes over the inner lobes.
    """
    img = Image.new("L", (N, N), 0)
    draw = ImageDraw.Draw(img)
    size = 0.6 + 0.4 * smooth(0.0, 0.25, f)
    width = 0.06 + 0.015 * smooth(0.0, 0.3, f)
    for i in range(lobes.n):
        j = (i + 1) % lobes.n
        if lobes.length[i] == 0:
            continue
        # The upper lobe's edge goes on, behind the lower one.
        u, v, way = (i, j, 1) if circles[i][1] < circles[j][1] else (j, i, -1)
        (x, y, r), (xv, yv, rv) = circles[u], circles[v]
        # Walks the edge from the upper lobe's outer side until it is inside the lower one.
        out = math.atan2(y, x)
        start = None
        for q in np.linspace(0, 2.6, 130):
            a = out + way * q
            d = r * lobes.facets[u].radius(a)
            px, py = x + d * math.cos(a), y + d * math.sin(a)
            if math.hypot(px - xv, py - yv) < rv * lobes.facets[v].radius(math.atan2(py - yv, px - xv)):
                start = a
                break
        if start is None:
            continue
        path = edge_path(lobes.facets[u], x, y, r, start - way * 0.08, way * lobes.length[i] * size)
        blade(draw, path, width)
    for k, (x, y, r, a0, span, facets) in enumerate(lobes.inner):
        path = edge_path(facets, x, y, r, a0, span * size)
        blade(draw, path, width * 0.95, True)
        if k == 0:
            spur(draw, path, 0.14 * size, width * 0.6)
    return np.asarray(img, dtype=float) / 255


def lit(lobes, circles):
    """
    1 in the light, from above, and 0 in the shadow: each lobe is lit on top, less the lower it is, with its own straight
    edges between. Lower lobes are in front, as in creases.
    """
    tone = np.zeros((N, N), dtype=bool)
    order = [lobes.n] + sorted(range(lobes.n), key=lambda i: circles[i][1])
    for i in order:
        x, y, r = circles[i]
        facets = lobes.facets[i]
        masks = []
        low = float(np.clip(y / COVER + 0.35, 0, 1))
        for cx, cy, cr in ((x, y, r), (x - 0.12 * r, y - (0.42 + 0.75 * low) * r, r * 1.02)):
            img = Image.new("L", (N, N), 0)
            ImageDraw.Draw(img).polygon(to_pixels(facets.points(cx, cy, cr)), fill=255)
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
    lobes = Lobes(variant)
    circles = lobes.at(f)
    sdf = outline_distance(lobes, circles)
    ink = creases(lobes, circles, f)
    # A little different each frame, so the edges move as if drawn by hand.
    seed = 1000 * variant + 10 * frame
    still = 5000 + 10 * variant
    sdf = warp(warp(sdf, still, 0.03), seed, 0.014)
    ink = warp(warp(ink, still, 0.03), seed, 0.014)

    depth = -sdf
    # Breaks up into scraps from the outside in.
    breakup = 0.84 * smooth(0.45, 1.0, f)
    n = 0.65 * noise(7000 + variant, 6, 1.3) + 0.35 * noise(7100 + variant, 13, 1.3)
    alive = n + 0.45 * np.clip(depth / 0.5, 0, 1) - (breakup * 1.08 + 0.05)
    margin = np.minimum(depth * 1.2, alive * 0.8) if breakup > 0 else depth * 1.2
    solid = margin > 0
    dots = 0.16 * smooth(0.25, 0.8, f)
    alpha = margin > dots * EDGE_SCREEN ** 1.5 if dots > 0 else solid

    # Small ink dots that trail off from the creases and edges, in patches all over the puff.
    from_ink = np.minimum(np.clip(depth, 0, None), ndimage.distance_transform_edt(ink < 0.5) / N * 2)
    patches = smooth(0.52, 0.68, noise(still + 5, 7))
    light = np.where(DOT_SCREEN < DOT_SIZE * patches * np.clip(1 - from_ink / DOT_REACH, 0, 1), DOT_LIGHT, 1.0)
    # Shadow, with dots of it that shrink into the light.
    tone = warp(warp(lit(lobes, circles), still, 0.03), seed, 0.014) > 0.5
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


def build_puffs(cells_dir):
    fill = np.zeros((CELL * CELLS, CELL * CELLS, 4), np.uint8)
    ink = np.zeros_like(fill)
    fill[..., :3] = ink[..., :3] = 255
    replaced = []
    for v in range(VARIANTS):
        for k in range(FRAMES):
            name = f"puff_{v + 1}_{k + 1:02d}.png"
            path = os.path.join(DRAWN, name)
            if os.path.exists(path):
                img = Image.open(path).convert("RGBA").resize((N, N), Image.LANCZOS)
                a = np.asarray(img, dtype=float) / 255
                light, alpha, solid = a[..., :3].mean(axis=2), a[..., 3], a[..., 3] > 0.5
                replaced.append(name)
            else:
                light, alpha, solid = puff(v, k)
            weight = down(alpha)
            grey = np.where(weight > 0, down(light * alpha) / np.maximum(weight, 1e-6), 1.0)
            cell = to_rgba(grey, weight)
            Image.fromarray(cell).save(os.path.join(cells_dir, name))
            i = v * FRAMES + k
            row, col = i // CELLS * CELL, i % CELLS * CELL
            fill[row:row + CELL, col:col + CELL] = cell
            ink[row:row + CELL, col:col + CELL, 3] = (down(ink_shape(solid, k, 9000 + 100 * v + k)) * 255 + 0.5).astype(np.uint8)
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


def build_accents():
    s = ACCENT_CELL * 4
    out = np.zeros((ACCENT_CELL * ACCENT_CELLS, ACCENT_CELL * ACCENT_CELLS, 4), np.uint8)
    out[..., :3] = 255
    for kind in range(4):
        for k in range(4):
            rng = np.random.default_rng(300 + 10 * kind + k)
            img = Image.new("L", (s, s), 0)
            draw = ImageDraw.Draw(img)
            j = lambda a=0.05: rng.uniform(-a, a)
            if kind == 0:
                size = [0.5, 0.8, 0.75, 0.55][k]
                width = [0.22, 0.2, 0.15, 0.08][k]
                brush(draw, [(-size + j(), j()), (j(0.02), j(0.02)), (size + j(), j())], width, s)
                brush(draw, [(j(), -size + j()), (j(0.02), j(0.02)), (j(), size + j())], width, s)
            elif kind == 1:
                turns = [5, 8, 10, 8][k]
                pts = []
                for i in range(turns + 1):
                    t = i / turns * 2 - 1
                    side = 1 if i % 2 else -1
                    reach = 0.62 - 0.3 * abs(t)
                    pts.append((t * 0.42 + side * reach + j(0.08), t * 0.22 - side * reach * 0.62 + j(0.05)))
                brush(draw, pts, [0.07, 0.07, 0.055, 0.035][k], s)
            elif kind == 2:
                r0, r1 = [(0.10, 0.45), (0.25, 0.80), (0.48, 0.90), (0.70, 0.92)][k]
                count = 9
                for i in range(count):
                    a = i / count * 2 * math.pi + j(0.25)
                    p, q = r0 + j(0.06), r1 * rng.uniform(0.65, 1.0)
                    if q > p + 0.05:
                        brush(draw, [(p * math.cos(a), p * math.sin(a)), (q * math.cos(a), q * math.sin(a))], [0.11, 0.10, 0.08, 0.05][k], s)
            else:
                # A blade of scratches, thick at first, that leaves and breaks up.
                x0, x1 = [(-0.9, 0.1), (-0.8, 0.9), (-0.3, 0.95), (0.3, 0.95)][k]
                for _ in range([7, 9, 7, 4][k]):
                    y = rng.normal(0, 0.1)
                    p, q = x0 + abs(rng.normal(0, 0.22)), x1 - abs(rng.normal(0, 0.22))
                    if q > p + 0.1:
                        brush(draw, [(p, y), (q, y * 0.35 + j(0.02))], [0.16, 0.14, 0.09, 0.05][k] * rng.uniform(0.5, 1.1), s)
            cell = np.asarray(img.resize((ACCENT_CELL, ACCENT_CELL), Image.LANCZOS))
            out[kind * ACCENT_CELL:(kind + 1) * ACCENT_CELL, k * ACCENT_CELL:(k + 1) * ACCENT_CELL, 3] = cell
    return out


# Wings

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
    scale, lift = [(0.45, 22), (0.78, 13), (1.0, 0), (1.0, -3)][frame]
    c, sn = math.cos(math.radians(lift)), math.sin(math.radians(lift))

    def place(q):
        x, y = q[0] * scale, q[1] * (0.6 + 0.4 * scale)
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
    out = np.zeros((h * 2, w * 2, 4), np.uint8)
    replaced = []
    for k in range(WING_FRAMES):
        name = f"wing_{k + 1}.png"
        path = os.path.join(DRAWN, name)
        if os.path.exists(path):
            img = Image.open(path).convert("RGBa").resize(WING_CELL, Image.LANCZOS).convert("RGBA")
            replaced.append(name)
        else:
            img = draw_wing(k)
        img.save(os.path.join(cells_dir, name))
        a = np.asarray(img, dtype=float) / 255
        row, col = k // 2 * h, k % 2 * w
        out[row:row + h, col:col + w] = to_rgba(a[..., :3].mean(axis=2), a[..., 3])
    return out, replaced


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
    "YellowGrey": ([YELLOW, GREY], [YELLOW, GREEN]),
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
LIFE, SPACING, CAR_VELOCITY, DRAG, RISE, WHEEL_DROP = 1.2, 0.5, 0.25, 3.0, 0.7, 0.2
PACE_SPEED = 12.0  # above this speed, m/s, puffs grow and change color faster in proportion
SPREAD, SIZE_VARIETY = 1.4, 0.3  # random sideways speed, m/s, and part of the size
# Burst on a near miss: swelling, its time, speed to the side and up, part of the car's velocity, and the age of full size.
BURST_SIZE, BURST_SWELL, BURST_OUT, BURST_UP, BURST_CARRY, BURST_AGE = 1.4, 0.15, 12.0, 1.2, 0.3, 0.3
# Wheels by axle: distance ahead of the car's center, puff scale, spacing and random speed against the rear's, and the
# longest trail, meters: a thin string at the front.
AXLES = ((-1.3, 1.0, 1.0, 1.0, 1e9), (1.35, 0.5, 0.7, 0.35, 4.5))
CAMERA_NEAR, CAMERA_FAR = 1.0, 4.5  # puffs shrink from CAMERA_FAR m from the camera to nothing at CAMERA_NEAR


def ramp(colors, t):
    # Holds the new color, then changes quickly, so most puffs are one of the palette's colors.
    t = float(smooth(0.1, 0.36, t))
    t = min(max(t, 0.0), 0.9999) * (len(colors) - 1)
    i = int(t)
    return np.array(colors[i]) + (np.array(colors[i + 1]) - np.array(colors[i])) * (t - i)


def simulate(burst=None, speed=14.0, radius=22.0, slip=35.0):
    """Puffs of a steady left-hand drift with the car at the origin, burst s after a burst started; and the car's axes."""
    rng = np.random.default_rng(5)
    heading = math.radians(slip)  # direction of travel is +Y; the nose points into the turn
    nose = np.array([-math.sin(heading), math.cos(heading), 0.0])
    side = np.array([nose[1], -nose[0], 0.0])
    puffs = []
    pace = max(1.0, speed / PACE_SPEED)
    for along, scale, gap, spread, trail in AXLES:
        life = min(LIFE, trail / speed)
        spacing = max(SPACING, speed * 2.8 / 220) * gap
        for wheel in (-1, 1):
            if along > 0 and wheel > 0:
                continue  # the car slides toward its right, over this wheel's smoke
            s = 0.0
            while s < speed * life:
                age = s / speed
                a = s / radius
                c, sn = math.cos(a), math.sin(a)
                center = np.array([-radius + radius * c, -radius * sn, 0.0])
                turn = lambda p: np.array([p[0] * c + p[1] * sn, -p[0] * sn + p[1] * c, p[2]])
                start = center + turn(nose * along + side * 0.78 * wheel) + np.array([0, 0, 0.33 - WHEEL_DROP])
                slowed = lambda t: (1 - math.exp(-DRAG * t)) / DRAG
                moved = (turn(np.array([0.0, speed * CAR_VELOCITY, 0.0])) + np.append(rng.uniform(-SPREAD, SPREAD, 2), rng.uniform(0, SPREAD / 2)) * spread) * slowed(age)
                swell = 1.0
                if burst is not None:
                    t = min(burst, age)
                    moved = moved + turn(np.array([wheel * BURST_OUT * rng.uniform(0.55, 1.15), speed * BURST_CARRY, BURST_UP])) * slowed(t)
                    swell = 1 + (BURST_SIZE - 1) * float(smooth(0, 1, t * pace / BURST_SWELL) * smooth(0, BURST_AGE, age * pace / LIFE))
                puffs.append(dict(swell=swell, grown=min(1.0, age * pace / LIFE), pos=start + moved + np.array([0, 0, RISE * age]), age=age / life,
                                  variant=int(rng.integers(VARIANTS)), scale=scale * float(rng.uniform(1 - SIZE_VARIETY, 1 + SIZE_VARIETY)),
                                  angle=float(rng.uniform(-30, 30)), mirror=bool(rng.random() < 0.5)))
                s += spacing
    return puffs, nose, side


def sprite(atlas, p, size, tint):
    i = p["variant"] * FRAMES + min(FRAMES - 1, int(p["age"] * FRAMES))
    row, col = i // CELLS * CELL, i % CELLS * CELL
    cell = atlas[row:row + CELL, col:col + CELL].astype(float)
    cell[..., :3] *= np.array(tint) / 255
    img = Image.fromarray(cell.astype(np.uint8))
    if p["mirror"]:
        img = img.transpose(Image.FLIP_LEFT_RIGHT)
    return img.convert("RGBa").resize((size, size), Image.BOX if size < CELL else Image.BILINEAR).rotate(p["angle"], Image.BILINEAR).convert("RGBA")


def scene(fill, ink, accents, palette, eye, target, burst=None, drift=(14.0, 22.0, 35.0), wings=None, event=None, w=1280, h=720, fov=50.0):
    colors, accent_colors = PALETTES[palette]
    puffs, nose, side = simulate(burst, *drift)
    if wings or (event and event[0] != "DriftStart"):
        puffs = []
    elif event:
        puffs = [p for p in puffs if p["age"] < 0.17 + 0.1 * event[1]]
    eye, target = np.array(eye, float), np.array(target, float)
    fwd = (target - eye) / np.linalg.norm(target - eye)
    right = np.cross(fwd, [0, 0, 1.0])
    right /= np.linalg.norm(right)
    up = np.cross(right, fwd)
    focal = h / 2 / math.tan(math.radians(fov / 2))

    def project(p):
        d = np.asarray(p) - eye
        z = max(0.05, d @ fwd)
        return w / 2 + focal * (d @ right) / z, h / 2 - focal * (d @ up) / z, d @ fwd

    horizon = int(np.clip(h / 2 + focal * fwd[2] / max(0.01, math.hypot(fwd[0], fwd[1])), 0, h))
    bg = np.zeros((h, w, 3))
    bg[:horizon] = (46, 52, 66)
    bg[horizon:] = np.array([44, 45, 48]) + np.linspace(0, 16, h - horizon)[:, None, None]
    bg[horizon:] += np.random.default_rng(2).normal(0, 3, (h - horizon, w, 1))
    img = Image.fromarray(np.clip(bg, 0, 255).astype(np.uint8)).convert("RGBA")

    # Stand-in car, 4.5 x 1.85 m: body and cabin as projected boxes.
    car = Image.new("L", (w, h), 0)
    layer = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    draw, mask = ImageDraw.Draw(layer), ImageDraw.Draw(car)
    for (y0, y1, x, z0, z1), color in (((-2.2, 2.3, 0.92, 0.25, 0.85), (58, 70, 150)), ((-1.6, 0.8, 0.72, 0.85, 1.35), (34, 40, 82))):
        corner = lambda a, b, c: np.array(nose) * a + np.array(side) * b + np.array([0, 0, c])
        faces = [[(y0, -x, z0), (y0, x, z0), (y0, x, z1), (y0, -x, z1)], [(y1, -x, z0), (y1, x, z0), (y1, x, z1), (y1, -x, z1)],
                 [(y0, -x, z0), (y1, -x, z0), (y1, -x, z1), (y0, -x, z1)], [(y0, x, z0), (y1, x, z0), (y1, x, z1), (y0, x, z1)],
                 [(y0, -x, z1), (y0, x, z1), (y1, x, z1), (y1, -x, z1)]]
        faces.sort(key=lambda q: -np.mean([project(corner(*c))[2] for c in q]))
        for n, q in enumerate(faces):
            poly = [project(corner(*c))[:2] for c in q]
            draw.polygon(poly, fill=tuple(int(v * (0.7 + 0.1 * n)) for v in color) + (255,))
            mask.polygon(poly, fill=255)
    for wheel in (-1, 1):
        x, y, _ = project(np.array(nose) * -2.2 + np.array(side) * 0.7 * wheel + np.array([0, 0, 0.68]))
        draw.ellipse((x - 9, y - 6, x + 9, y + 6), fill=(230, 40, 40, 255))
    img.alpha_composite(layer)
    car_depth = project((0, 0, 0.5))[2]
    open_ = Image.eval(car, lambda v: 255 - v)

    def paste(s, x, y, depth):
        full = Image.new("RGBA", (w, h), (0, 0, 0, 0))
        full.paste(s, (int(x - s.width / 2), int(y - s.height / 2)))
        if depth > car_depth:
            full.putalpha(Image.composite(full.getchannel("A"), Image.new("L", (w, h), 0), open_))
        img.alpha_composite(full)

    shown = []
    for p in puffs:
        x, y, z = project(p["pos"])
        near = np.linalg.norm(p["pos"] - eye)
        scale = min(1.0, max(0.0, (near - CAMERA_NEAR) / (CAMERA_FAR - CAMERA_NEAR)))
        size = puff_size(p["grown"]) * p["scale"] * p["swell"] * scale / COVER
        px = int(size * focal / max(z, 0.05))
        if z > 0.3 and px >= 2 and -px < x < w + px and -px < y < h + px:
            shown.append((z, x, y, min(px, 1600), p))
    shown.sort(key=lambda q: -q[0])
    for z, x, y, px, p in shown:
        paste(sprite(ink, p, px, INK), x, y, z)
    for z, x, y, px, p in shown:
        paste(sprite(fill, p, px, ramp(colors, p["grown"])), x, y, z)

    if wings:
        atlas, frame = wings
        cw, ch = WING_CELL
        cell = atlas[frame // 2 * ch:(frame // 2 + 1) * ch, frame % 2 * cw:(frame % 2 + 1) * cw].astype(float)
        cell[..., :3] *= np.array(accent_colors[0]) / 255
        art = Image.fromarray(cell.astype(np.uint8)).convert("RGBa")
        for wheel in (-1, 1):
            # Corners in the plane across the car, from the cell's top left, clockwise.
            root = nose * -0.4 + side * 0.92 * wheel + np.array([0, 0, 1.45])
            corner = lambda u, v: project(root + side * wheel * u * WING_SIZE + np.array([0, 0, (WING_ROOT - v) * WING_SIZE * ch / cw]))[:2]
            m, v = [], []
            for (x, y), (u0, v0) in zip([corner(0, 0), corner(1, 0), corner(1, 1), corner(0, 1)], [(0, 0), (cw, 0), (cw, ch), (0, ch)]):
                m += [[x, y, 1, 0, 0, 0, -u0 * x, -u0 * y], [0, 0, 0, x, y, 1, -v0 * x, -v0 * y]]
                v += [u0, v0]
            layer = art.transform((w, h), Image.PERSPECTIVE, np.linalg.solve(np.array(m), np.array(v)).tolist(), Image.BILINEAR)
            img.alpha_composite(layer.convert("RGBA"))
        ImageDraw.Draw(img).text((16, 12), palette, fill=(255, 255, 255, 255), font_size=24)
        return img.convert("RGB"), 0
    if event:
        # As in the first version of the effects, where accents moved with the car; with a car 4.5 x 1.85 x 1.1 m.
        name, last = event
        rng = np.random.default_rng(8)
        shown_accents = []
        for step in range(last + 1):
            for a in shown_accents:
                a["frame"] += 1
                a["at"] = a["at"] + a["move"]
                a["size"] *= a["grow"]
            count = ACCENT_COUNTS[name][step] if step < len(ACCENT_COUNTS[name]) else 0
            for i in range(count):
                u, s_ = rng.uniform, float(rng.choice((-1, 1)))
                a = dict(frame=0, grow=1.0, color=int(rng.integers(2)), angle=u(-40, 40), point=None)
                if name == "NearMiss":
                    a.update(kind=0 if rng.random() < 0.75 else 2, size=u(0.5, 0.9), at=np.array([0.92 + u(0.2, 1.8), u(-2.0, 1.8), 0.8 + u(-0.2, 0.9)]),
                             move=np.array([u(0.1, 0.35), u(-0.2, 0), u(0, 0.12)]))
                elif name == "Nitro":
                    t = 2 * math.pi * (i / count + 0.06 * u(-1, 1))
                    x, z = math.cos(t), math.sin(t)
                    a.update(kind=3, size=u(0.6, 1.0), grow=1.2, point=(x, z), at=np.array([x * 0.92, -2.35, 0.8 + z * 0.45]), move=np.array([x * 0.22, -u(0.3, 0.6), z * 0.16]))
                else:
                    a.update(kind=1, size=u(0.35, 0.65), at=np.array([s_ * (0.92 + u(0.05, 0.5)), -1.35 - u(0, 1), 0.8 + u(-0.3, 0.3)]),
                             move=np.array([s_ * u(0.05, 0.18), u(-0.12, 0), u(0, 0.08)]))
                shown_accents.append(a)
        for a in shown_accents:
            if a["frame"] > 3:
                continue
            x, y, z = project(side * a["at"][0] + nose * a["at"][1] + np.array([0, 0, a["at"][2]]))
            row, col = a["kind"] * ACCENT_CELL, a["frame"] * ACCENT_CELL
            cell = accents[row:row + ACCENT_CELL, col:col + ACCENT_CELL].astype(float)
            cell[..., :3] *= np.array(accent_colors[a["color"]]) / 255
            px = max(4, int(a["size"] * focal / max(z, 0.3)))
            angle = a["angle"]
            if a["point"]:
                d = side * a["point"][0] + np.array([0, 0, a["point"][1]])
                angle = math.degrees(math.atan2(d @ up, d @ right))
            paste(Image.fromarray(cell.astype(np.uint8)).convert("RGBa").resize((px, px), Image.BILINEAR).rotate(angle, Image.BILINEAR).convert("RGBA"), x, y, 0)
    draw = ImageDraw.Draw(img)
    draw.text((16, 12), palette if burst is None else f"{palette}, {burst:.2f} s into a burst", fill=(255, 255, 255, 255), font_size=24)
    return img.convert("RGB"), len(shown)


ACCENT_COUNTS = {"DriftStart": (4, 3, 2), "NearMiss": (4, 3, 3), "Nitro": (10, 5)}  # new ones in each drawing, of the first variants in DriftAccents.cs


def sheet(fill, ink):
    """Every frame with its outline, in the Yellow palette, on asphalt grey."""
    s = 110
    out = Image.new("RGBA", (s * FRAMES, s * VARIANTS), (58, 60, 64, 255))
    for v in range(VARIANTS):
        for k in range(FRAMES):
            p = dict(variant=v, age=(k + 0.5) / FRAMES, angle=0.0, mirror=False)
            for atlas, tint in ((ink, INK), (fill, ramp(PALETTES["Yellow"][0], p["age"]))):
                out.alpha_composite(sprite(atlas, p, s, tint), (k * s, v * s))
    return out.convert("RGB")


def main():
    out_dir = sys.argv[1]
    cells_dir = os.path.join(out_dir, "cells")
    os.makedirs(cells_dir, exist_ok=True)
    fill, ink, replaced = build_puffs(cells_dir)
    accents = build_accents()
    wings, replaced_wings = build_wings(cells_dir)
    for name, a in (("puffs", fill), ("puffs_ink", ink), ("accents", accents), ("wings", wings)):
        write_dds(a, os.path.join(out_dir, name + ".dds"))

    sheet(fill, ink).save(os.path.join(out_dir, "preview_frames.png"))
    dark = Image.new("RGBA", (accents.shape[1], accents.shape[0]), (58, 60, 64, 255))
    dark.alpha_composite(Image.fromarray(accents))
    dark.convert("RGB").save(os.path.join(out_dir, "preview_accents.png"))
    views = {"chase": ((0.8, -7.0, 2.2), (-0.2, 1.0, 0.6)), "side": ((9.5, -9.0, 2.2), (-0.8, -4.5, 0.6))}
    for view, (eye, target) in views.items():
        shots = [scene(fill, ink, accents, name, eye, target) for name in PALETTES]
        rows = math.ceil(len(shots) / 3)
        big = Image.new("RGB", (1280 * 3, 720 * rows))
        for i, (shot, _) in enumerate(shots):
            big.paste(shot, (i % 3 * 1280, i // 3 * 720))
        big.resize((2400, 450 * rows), Image.LANCZOS).save(os.path.join(out_dir, f"preview_{view}.png"))
        shots[0][0].save(os.path.join(out_dir, f"preview_{view}_large.png"))
        print(view, shots[0][1], "puffs")
    burst = Image.new("RGB", (1280 * 3, 720 * 2))
    for row, (eye, target) in enumerate(views.values()):
        for col, time in enumerate((None, 0.15, 0.5)):
            burst.paste(scene(fill, ink, accents, "Yellow", eye, target, time)[0], (col * 1280, row * 720))
    burst.resize((2400, 900), Image.LANCZOS).save(os.path.join(out_dir, "preview_burst.png"))
    fast = Image.new("RGB", (1280 * 3, 720 * 2))
    for row, name in enumerate(("Yellow", "CottonCandy")):
        for col, drift in enumerate(((14.0, 22.0, 35.0), (28.0, 60.0, 30.0), (42.0, 120.0, 25.0))):  # 50, 100, and 150 km/h
            shot, _ = scene(fill, ink, accents, name, *views["chase"], None, drift)
            ImageDraw.Draw(shot).text((16, 44), f"{drift[0] * 3.6:.0f} km/h", fill=(255, 255, 255), font_size=24)
            fast.paste(shot, (col * 1280, row * 720))
    fast.resize((2400, 900), Image.LANCZOS).save(os.path.join(out_dir, "preview_fast.png"))
    shots = [scene(fill, ink, accents, "Yellow", *views["chase"], None, (14.0, 60.0, 8.0), (wings, k))[0] for k in range(WING_FRAMES)]
    shots += [scene(fill, ink, accents, name, *views["chase"], None, (14.0, 60.0, 8.0), (wings, 2))[0] for name in ("CottonCandy", "RedBlue")]
    sheet_ = Image.new("RGB", (1280 * 3, 720 * 2))
    for i, shot in enumerate(shots):
        sheet_.paste(shot, (i % 3 * 1280, i // 3 * 720))
    sheet_.resize((2400, 900), Image.LANCZOS).save(os.path.join(out_dir, "preview_wings.png"))
    shots[-1].save(os.path.join(out_dir, "preview_wings_large.png"))
    events = Image.new("RGB", (1280 * 3, 720 * 3))
    for row, name in enumerate(ACCENT_COUNTS):
        for col, step in enumerate((0, 1, 3)):
            turn = (14.0, 22.0, 30.0) if name == "DriftStart" else (14.0, 60.0, 5.0)
            shot, _ = scene(fill, ink, accents, "CottonCandy", *views["chase"], None, turn, None, (name, step))
            ImageDraw.Draw(shot).text((16, 44), f"{name}, drawing {step + 1}", fill=(255, 255, 255), font_size=24)
            events.paste(shot, (col * 1280, row * 720))
    events.resize((2400, 1350), Image.LANCZOS).save(os.path.join(out_dir, "preview_events.png"))
    print("drawn cells used:", ", ".join(replaced + replaced_wings) or "none")


if __name__ == "__main__":
    main()
