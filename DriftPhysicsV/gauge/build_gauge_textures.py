"""Draw the gauge overlay's textures for driftgauge.ytd, and the C# constants that place them.

usage: build_gauge_textures.py <out_dir> [<cs_file>]

Writes face, rpm_glow, nitro_glow, health_glow, line, needle, glyphs, glyphs_shadow, bottle, wrench, blob, dot, and the
dash cam stamp's stamp and stamp_shadow to out_dir as uncompressed DDS files, with preview.png and preview_nitro.png: the
gauge put together from them; and stamp_preview.png. With cs_file, also writes the C# constants, normally
DriftPhysicsV/GaugeTextures.cs.

Sizes are in pixels of a 720-high screen at gauge scale 1, from the gauge's center; angles are degrees clockwise from
12 o'clock. Needs Pillow and NumPy, and OPTIEdgarBold-Extended.otf and Iosevka-Light.ttf next to this script.
"""
import math
import os
import struct
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
FONT = os.path.join(HERE, "OPTIEdgarBold-Extended.otf")
WIDEN = 1.0
STAMP_FONT = os.path.join(HERE, "Iosevka-Light.ttf")

# Texels per pixel for sharp textures: sharp at 1440p.
S = 2

SWEEP_START, SWEEP_END = -135.0, 135.0
REDLINE = 8.0

TACH_R, TACH_W = 80.0, 2.0
TICK_LEN, TICK_W = 8.0, 1.5
RED_R, RED_W = 77.0, 4.0
NUMBER_R, NUMBER_CAP = 63.0, 6.5
NITRO_R, NITRO_W, NITRO_GAP = 96.0, 4.0, 1.2
NITRO_FADE, NITRO_FADE_ALPHA = 12.0, 0.7  # fade inside the nitro ring: depth in pixels, and alpha at the ring
NITRO_FADE_DEEP = (0.9, 0.55, 0.75)  # fade's color at its inner end, times the nitro color: a deeper blue
NITRO_GLOW_ALPHA, HEALTH_TRACK_ALPHA = 0.8, 0.45  # alphas the game draws them with, for the preview
HEALTH_R, HEALTH_W, HEALTH_START, HEALTH_END = 120.0, 5.0, -135.0, -45.0
LABEL_Y, LABEL_CAP, SUB_Y, SUB_CAP = -34.0, 5.5, -27.0, 3.5
NEEDLE_R0, NEEDLE_R1, NEEDLE_W0, NEEDLE_W1 = 32.0, 86.0, 1.0, 2.2
GLOW_SIGMA = 3.0
SPEED_CAP, SPEED_Y, UNIT_Y, GEAR_CAP, GEAR_Y = 17.0, -2.0, 14.0, 14.0, 36.0
BOTTLE_Y, BOTTLE_W, BOTTLE_H = 89.0, 17.5, 42.0
WRENCH_R, WRENCH_ANGLE, WRENCH_SIZE = 118.0, -144.0, 20.0
SHADOW_SIGMA, SHADOW_ALPHA = 1.2, 0.4  # soft dark shadow under text and the face's marks
SWEEP_LIGHT = 16.0

WHITE = (255, 255, 255)
RED = (235, 45, 45)
NEEDLE_RED = (255, 50, 50)
BLUE = (55, 160, 248)  # NFS Heat's nitro blue, measured from a screenshot
BLUE_FIRING = (95, 185, 255)
NAVY = (20, 50, 110)  # empty part of the nitro bottle
TEXT = (250, 250, 250)

FACE_HALF = 128.0  # face covers -128 to 128 px around the center
ATLAS, CELLS = 1024, 10
CELL = ATLAS // CELLS
FRAMES = CELLS * CELLS
RPM_HALF, NITRO_HALF, HEALTH_HALF = 92.0, 112.0, 134.0
NEEDLE_TEX = (32, 128)
NEEDLE_SPAN = (30.0, 98.0)  # radius range the needle texture covers
LINE_TEX = (8, 8)
LINE_COVER = 5.0 / 8.0  # rows 1 and 6 are half, 2 to 5 full
ICON = 48
BOTTLE_TEX = (32, 64)
BOLT_SCALE = 0.7  # lightning bolt's size in the bottle
BOTTLE_TOP, BOTTLE_BOTTOM = 0.5, 39.5  # the bottle's ink on its 20 × 40 grid, top of the valve to bottom of the body
GLYPH_CAP, WORD_CAP = 48, 12  # texels
GLYPH_PAD = 8  # texels around each glyph, room for its shadow
# Stamp: printable ASCII and the degree sign, monospaced, in cells of a fixed grid; cap height and padding in texels,
# stretched across by STAMP_WIDEN.
STAMP_CHARS = "".join(chr(c) for c in range(32, 127)) + "\u00b0"
STAMP_CAP, STAMP_PAD, STAMP_WIDEN = 40, 8, 1.1
STAMP_WIDTH = 1024
STAMP_SHADOW_SIGMA = 1.0  # pixels, at a cap of STAMP_SHADOW_CAP pixels
STAMP_SHADOW_CAP = 22.0


def angle_of(dx, dy):
    return np.degrees(np.arctan2(dx, -dy))


def polar(r, a):
    a = math.radians(a)
    return r * math.sin(a), -r * math.cos(a)


def grid(w, h, half_w, half_h):
    """Pixel-space coordinates of each texel's center, for a texture covering -half to half around the center."""
    xs = (np.arange(w) + 0.5) / w * 2 * half_w - half_w
    ys = (np.arange(h) + 0.5) / h * 2 * half_h - half_h
    x, y = np.meshgrid(xs, ys)
    return x, y, np.hypot(x, y), angle_of(x, y)


def arc_cover(r, th, radius, width, a0, a1, density):
    """Coverage of a flat-ended arc, anti-aliased over one texel."""
    radial = np.clip((width / 2 - np.abs(r - radius)) * density + 0.5, 0, 1)
    s = np.minimum(np.radians(th - a0), np.radians(a1 - th)) * radius
    return radial * np.clip(s * density + 0.5, 0, 1)


def arc_distance(x, y, r, th, radius, a0, a1):
    inside = (th >= a0) & (th <= a1)
    ends = [polar(radius, a0), polar(radius, a1)]
    d_end = np.minimum(*[np.hypot(x - ex, y - ey) for ex, ey in ends])
    return np.where(inside, np.abs(r - radius), d_end)


def gauss(d, sigma):
    return np.exp(-(d * d) / (2 * sigma * sigma))


def radial_cover(x, y, angle, r0, r1, w0, w1, density):
    """Coverage of a straight line along angle from radius r0 to r1, tapering from width w0 to w1."""
    ux, uy = polar(1.0, angle)
    along = x * ux + y * uy
    across = np.abs(x * -uy + y * ux)
    t = np.clip((along - r0) / max(r1 - r0, 1e-6), 0, 1)
    w = w0 + (w1 - w0) * t
    side = np.clip((w / 2 - across) * density + 0.5, 0, 1)
    ends = np.clip(np.minimum(along - r0, r1 - along) * density + 0.5, 0, 1)
    return side * ends


class Canvas:
    """Straight-alpha RGBA in floats, painted with over."""

    def __init__(self, w, h):
        self.rgb = np.zeros((h, w, 3))
        self.a = np.zeros((h, w))

    def paint(self, color, alpha):
        alpha = np.clip(alpha, 0, 1)
        c = np.array(color, dtype=float) / 255.0
        out_a = alpha + self.a * (1 - alpha)
        num = c * alpha[..., None] + self.rgb * (self.a * (1 - alpha))[..., None]
        self.rgb = np.where(out_a[..., None] > 0, num / np.maximum(out_a, 1e-9)[..., None], 0)
        self.a = out_a

    def paint_canvas(self, other):
        """Paints another canvas of the same size over this one."""
        out_a = other.a + self.a * (1 - other.a)
        num = other.rgb * other.a[..., None] + self.rgb * (self.a * (1 - other.a))[..., None]
        self.rgb = np.where(out_a[..., None] > 0, num / np.maximum(out_a, 1e-9)[..., None], 0)
        self.a = out_a

    def paste_mask(self, mask, color, alpha, x0, y0):
        """Paints a 0..1 mask with its top-left at texel (x0, y0)."""
        h, w = mask.shape
        full = np.zeros_like(self.a)
        ys, xs = slice(max(y0, 0), min(y0 + h, full.shape[0])), slice(max(x0, 0), min(x0 + w, full.shape[1]))
        full[ys, xs] = mask[ys.start - y0:ys.stop - y0, xs.start - x0:xs.stop - x0]
        self.paint(color, full * alpha)

    def image(self):
        rgba = np.dstack([bleed(self.rgb, self.a), self.a]) * 255
        return Image.fromarray(np.clip(rgba + 0.5, 0, 255).astype(np.uint8))


def bleed(rgb, a, passes=4):
    """Fills the color of clear texels from their neighbors, so filtering doesn't darken the edges."""
    rgb = rgb.copy()
    known = a > 0
    for _ in range(passes):
        total = np.zeros_like(rgb)
        count = np.zeros(a.shape)
        for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1)):
            k = np.roll(known, (dy, dx), axis=(0, 1))
            total += np.roll(rgb, (dy, dx), axis=(0, 1)) * k[..., None]
            count += k
        fill = ~known & (count > 0)
        rgb[fill] = total[fill] / count[fill][..., None]
        known = known | fill
    return rgb


def blur(mask, sigma):
    """Gaussian blur of a 0..1 mask, sigma in texels."""
    img = Image.fromarray((np.clip(mask, 0, 1) * 255 + 0.5).astype(np.uint8))
    return np.asarray(img.filter(ImageFilter.GaussianBlur(sigma)), dtype=float) / 255.0


def write_dds(img, path):
    """Writes RGBA as an uncompressed 32-bit DDS, B8G8R8A8, one mip level."""
    w, h = img.size
    flags = 0x1 | 0x2 | 0x4 | 0x8 | 0x1000  # caps, height, width, pitch, pixel format
    pf = struct.pack("<8I", 32, 0x41, 0, 32, 0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000)
    header = struct.pack("<7I", 124, flags, h, w, w * 4, 0, 1) + bytes(44) + pf + struct.pack("<5I", 0x1000, 0, 0, 0, 0)
    bgra = np.asarray(img.convert("RGBA"))[..., [2, 1, 0, 3]]
    with open(path, "wb") as f:
        f.write(b"DDS " + header + np.ascontiguousarray(bgra).tobytes())


def text_mask(text, cap_texels):
    """Mask of text in OPTI Edgar Bold Extended, cap height cap_texels, cropped to its ink; and its advance width."""
    probe = ImageFont.truetype(FONT, 400)
    l, t, r, b = probe.getbbox("0")
    size = 400 * cap_texels * 4 / (b - t)
    f = ImageFont.truetype(FONT, int(round(size)))
    l, t, r, b = f.getbbox(text)
    adv = f.getlength(text)
    pad = 8
    big = Image.new("L", (int(r - l) + 2 * pad, int(b - t) + 2 * pad), 0)
    ImageDraw.Draw(big).text((pad - l, pad - t), text, font=f, fill=255)
    w = max(1, int(round(big.width * WIDEN / 4)))
    h = max(1, int(round(big.height / 4)))
    small = big.resize((w, h), Image.LANCZOS)
    return np.asarray(small, dtype=float) / 255.0, adv * WIDEN / 4


def place_text(canvas, text, cap_px, cx, cy, color, alpha, density, half):
    """Paints text centered on (cx, cy) in pixels."""
    mask, _ = text_mask(text, cap_px * density)
    h, w = mask.shape
    tx = (cx + half) * density - w / 2
    ty = (cy + half) * density - h / 2
    canvas.paste_mask(mask, color, alpha, int(round(tx)), int(round(ty)))


def nitro_segments(a0, a1):
    """The nitro ring from a0 to a1, split at a gap at each 1 on the scale."""
    gaps = [SWEEP_START + (SWEEP_END - SWEEP_START) * i / 10 for i in range(1, 10)]
    segs, start = [], a0
    for g in gaps:
        if g - NITRO_GAP / 2 > start and g + NITRO_GAP / 2 < a1:
            segs.append((start, g - NITRO_GAP / 2))
            start = g + NITRO_GAP / 2
    if a1 > start:
        segs.append((start, a1))
    return segs


def dial_angle(d):
    return SWEEP_START + (SWEEP_END - SWEEP_START) * d / 10


def face():
    n = int(FACE_HALF * 2 * S)
    c = Canvas(n, n)
    x, y, r, th = grid(n, n, FACE_HALF, FACE_HALF)
    red0 = dial_angle(REDLINE)
    # Ticks, numbers, and labels, drawn apart first for their shadow.
    marks = Canvas(n, n)
    for i in range(11):
        a = dial_angle(i)
        marks.paint(WHITE, 0.9 * radial_cover(x, y, a, TACH_R - TICK_LEN / 2, TACH_R + TICK_LEN / 2, TICK_W, TICK_W, S))
        px, py = polar(NUMBER_R, a)
        place_text(marks, str(i), NUMBER_CAP, px, py, TEXT, 1.0, S, FACE_HALF)
    for a0, a1 in nitro_segments(SWEEP_START, SWEEP_END):
        c.paint(BLUE, 0.22 * arc_cover(r, th, NITRO_R, NITRO_W, a0, a1, S))
    c.paint((0, 0, 0), SHADOW_ALPHA * blur(marks.a, SHADOW_SIGMA * S))
    c.paint(RED, 0.35 * gauss(arc_distance(x, y, r, th, RED_R, red0, SWEEP_END), GLOW_SIGMA))
    c.paint(RED, arc_cover(r, th, RED_R, RED_W, red0, SWEEP_END, S))
    c.paint_canvas(marks)
    return c.image()


def glow_atlas(half, radius, a0, span, sweep_light=False, inner_fade=None):
    """
    FRAMES frames of a white glow on an arc from a0 to a0 + span × i / (FRAMES - 1). inner_fade, (edge, depth, alpha),
    adds a fade inward from radius edge over depth pixels, deepening to NITRO_FADE_DEEP, halves the glow, and
    keeps everything inside radius.
    """
    atlas = Canvas(ATLAS, ATLAS)
    x, y, r, th = grid(CELL, CELL, half, half)
    density = CELL / (2 * half)
    for i in range(FRAMES):
        a1 = a0 + span * i / (FRAMES - 1)
        cell = Canvas(CELL, CELL)
        if a1 > a0 + 0.01:
            if sweep_light:
                inside = np.clip((r - (radius - SWEEP_LIGHT)) / SWEEP_LIGHT, 0, 1) * (r <= radius)
                s_out = np.maximum(np.radians(np.maximum(a0 - th, th - a1)) * radius, 0)
                cell.paint(WHITE, 0.55 * inside ** 2 * gauss(s_out, GLOW_SIGMA))
            glow, outside = 1.0, 1.0
            if inner_fade:
                edge, depth, alpha = inner_fade
                u = np.clip((edge - r) / depth, 0, 1) * (r <= edge)
                ends = np.clip(np.minimum(np.radians(th - a0), np.radians(a1 - th)) * r * density + 0.5, 0, 1)
                color = 255 * (1 + (np.array(NITRO_FADE_DEEP) - 1) * u[..., None])
                cell.paint(color, alpha * (1 - u) ** 2 * (r <= edge) * ends)
                glow, outside = 0.5, r <= radius
            cell.paint(WHITE, glow * outside * gauss(arc_distance(x, y, r, th, radius, a0, a1), GLOW_SIGMA))
        row, col = divmod(i, CELLS)
        atlas.rgb[row * CELL:(row + 1) * CELL, col * CELL:(col + 1) * CELL] = cell.rgb
        atlas.a[row * CELL:(row + 1) * CELL, col * CELL:(col + 1) * CELL] = cell.a
    return atlas.image()


def line():
    w, h = LINE_TEX
    a = np.array([0, 0.5, 1, 1, 1, 1, 0.5, 0])
    img = np.zeros((h, w, 4), dtype=np.uint8)
    img[..., :3] = 255
    img[..., 3] = (a[:, None] * 255 + 0.5).astype(np.uint8)
    return Image.fromarray(img)


def needle():
    w, h = NEEDLE_TEX
    r0, r1 = NEEDLE_SPAN
    half_w = (r1 - r0) * w / h / 2
    c = Canvas(w, h)
    xs = (np.arange(w) + 0.5) / w * 2 * half_w - half_w
    rs = r1 - (np.arange(h) + 0.5) / h * (r1 - r0)  # tip at the top
    x, along = np.meshgrid(xs, rs)
    density = h / (r1 - r0)
    t = np.clip((along - NEEDLE_R0) / (NEEDLE_R1 - NEEDLE_R0), 0, 1)
    d = np.hypot(x, np.maximum(along - NEEDLE_R1, 0) + np.maximum(NEEDLE_R0 - along, 0))
    c.paint(NEEDLE_RED, 0.6 * t ** 1.5 * gauss(d, 2.5))
    width = NEEDLE_W0 + (NEEDLE_W1 - NEEDLE_W0) * t
    side = np.clip((width / 2 - np.abs(x)) * density + 0.5, 0, 1)
    ends = np.clip(np.minimum(along - NEEDLE_R0, NEEDLE_R1 - along) * density + 0.5, 0, 1)
    c.paint(NEEDLE_RED, side * ends)
    return c.image()


def glyphs():
    """
    Atlases of glyphs, digits and R at GLYPH_CAP, then words at WORD_CAP, each with GLYPH_PAD around it; and of their
    shadows. Returns both images, rects, and size.
    """
    # Words are drawn at cap / S pixels: the unit, and the RPM label, which is drawn over the needle.
    items = [(ch, GLYPH_CAP) for ch in "0123456789R"] + [("km/h", WORD_CAP), ("mph", WORD_CAP),
                                                          ("RPM", LABEL_CAP * S), ("x1000", SUB_CAP * S)]
    masks = [(text, cap, np.pad(m, GLYPH_PAD), adv) for text, cap in items for m, adv in [text_mask(text, cap)]]
    width = 512
    x, y, row_h, rects = 0, 0, 0, {}
    placed = []
    for text, cap, mask, adv in masks:
        h, w = mask.shape
        if x + w > width:
            x, y, row_h = 0, y + row_h + 2, 0
        placed.append((text, mask, x, y))
        rects[text] = (x, y, w, h, cap)
        x += w + 2
        row_h = max(row_h, h)
    height = 1 << max(5, int(math.ceil(math.log2(y + row_h + 1))))
    img = np.zeros((height, width, 4), dtype=np.uint8)
    img[..., :3] = 255
    shadow = np.zeros((height, width, 4), dtype=np.uint8)
    for (text, mask, gx, gy), (_, cap, _, _) in zip(placed, masks):
        h, w = mask.shape
        img[gy:gy + h, gx:gx + w, 3] = (mask * 255 + 0.5).astype(np.uint8)
        # Shadow blur in texels: SHADOW_SIGMA pixels at the size the text is usually drawn.
        sigma = SHADOW_SIGMA * (cap / SPEED_CAP if cap == GLYPH_CAP else S)
        shadow[gy:gy + h, gx:gx + w, 3] = (blur(mask, sigma) * 255 + 0.5).astype(np.uint8)
    return Image.fromarray(img), Image.fromarray(shadow), rects, (width, height)


def stamp():
    """
    Atlases of the stamp's characters, each centered in its cell on a shared baseline, and of their shadows. Returns
    both images and the layout: columns, cell width and height, advance, and baseline from the cell's top, in texels.
    """
    probe = ImageFont.truetype(STAMP_FONT, 1000)
    cap_units = -probe.getbbox("H", anchor="ls")[1]
    ascent, descent = probe.getmetrics()
    em = STAMP_CAP * 1000 / cap_units
    advance = probe.getlength("0") / 1000 * em * STAMP_WIDEN
    cell_w = int(math.ceil(advance)) + 2 * STAMP_PAD
    cell_h = int(math.ceil((ascent + descent) / 1000 * em)) + 2 * STAMP_PAD
    baseline = STAMP_PAD + ascent / 1000 * em
    columns = STAMP_WIDTH // cell_w
    rows = int(math.ceil(len(STAMP_CHARS) / columns))
    height = 1 << max(5, int(math.ceil(math.log2(rows * cell_h))))
    # Drawn four times larger, stretched across, and scaled down.
    font = ImageFont.truetype(STAMP_FONT, int(round(em * 4)))
    mask = np.zeros((height, STAMP_WIDTH))
    for i, ch in enumerate(STAMP_CHARS):
        big = Image.new("L", (int(round(cell_w * 4 / STAMP_WIDEN)), cell_h * 4), 0)
        ImageDraw.Draw(big).text((big.width / 2, baseline * 4), ch, font=font, fill=255, anchor="ms")
        small = np.asarray(big.resize((cell_w, cell_h), Image.LANCZOS), dtype=float) / 255.0
        row, col = divmod(i, columns)
        mask[row * cell_h:(row + 1) * cell_h, col * cell_w:(col + 1) * cell_w] = small
    sigma = STAMP_SHADOW_SIGMA * STAMP_CAP / STAMP_SHADOW_CAP
    img = np.zeros((height, STAMP_WIDTH, 4), dtype=np.uint8)
    img[..., :3] = 255
    img[..., 3] = (np.clip(mask, 0, 1) * 255 + 0.5).astype(np.uint8)
    shadow = np.zeros((height, STAMP_WIDTH, 4), dtype=np.uint8)
    shadow[..., 3] = (blur(mask, sigma) * 255 + 0.5).astype(np.uint8)
    layout = (columns, cell_w, cell_h, advance, baseline)
    return Image.fromarray(img), Image.fromarray(shadow), layout


def stamp_preview(textures, layout, path):
    """The stamp in the VIOFO A329S layout at 1440p, as text over a mid-grey picture, as StampDraw draws it."""
    columns, cell_w, cell_h, advance, baseline = layout
    w, h, cap = 2560, 80, 22.0
    out = Image.new("RGBA", (w, h), (90, 92, 96, 255))
    k = cap / STAMP_CAP
    for text, x, align in (("025MPH", 40, 0), ("DPV V180R", w / 2, 0.5), ("06/29/2025 09:38:22 PM", w - 40, 1)):
        left = x - len(text) * advance * k * align
        for tex, color, alpha in (("stamp_shadow", (0, 0, 0), 0.5), ("stamp", (240, 240, 240), 1.0)):
            for i, ch in enumerate(text):
                row, col = divmod(STAMP_CHARS.index(ch), columns)
                cell = textures[tex].crop((col * cell_w, row * cell_h, (col + 1) * cell_w, (row + 1) * cell_h))
                cell = cell.resize((int(round(cell_w * k)), int(round(cell_h * k))), Image.LANCZOS)
                arr = np.asarray(cell, dtype=float)
                arr[..., :3] = color
                arr[..., 3] *= alpha
                cx = left + (i + 0.5) * advance * k
                out.alpha_composite(Image.fromarray(arr.astype(np.uint8)),
                                    (int(round(cx - cell.width / 2)), int(round(h - 20 - baseline * k))))
    out.convert("RGB").save(path)


def icon(draw_fn):
    big = Image.new("L", (ICON * 4, ICON * 4), 0)
    draw_fn(ImageDraw.Draw(big), ICON * 4)
    mask = big.resize((ICON, ICON), Image.LANCZOS)
    img = Image.new("RGBA", (ICON, ICON), (255, 255, 255, 0))
    img.putalpha(mask)
    return img


def bottle():
    """Nitro bottle, BOTTLE_TEX: tall body, neck, and valve, with a small bolt cut out."""
    w, h = BOTTLE_TEX
    big = Image.new("L", (w * 4, h * 4), 0)
    d = ImageDraw.Draw(big)
    u = w * 4 / 20  # drawn on a 20 × 40 grid
    d.rounded_rectangle((1 * u, 9 * u, 19 * u, BOTTLE_BOTTOM * u), radius=4.5 * u, fill=255)  # body
    d.rectangle((6.5 * u, 4 * u, 13.5 * u, 10 * u), fill=255)  # neck
    d.rounded_rectangle((4.5 * u, BOTTLE_TOP * u, 15.5 * u, 5 * u), radius=1.5 * u, fill=255)  # valve
    bolt = [(12, 16), (6.5, 25.5), (10, 25.5), (8.5, 33), (14, 22.5), (10.5, 22.5), (13.5, 16)]
    bx, by = 10.25, 24.5  # the bolt's center, which BOLT_SCALE shrinks it toward
    d.polygon([((bx + (px - bx) * BOLT_SCALE) * u, (by + (py - by) * BOLT_SCALE) * u) for px, py in bolt], fill=0)
    img = Image.new("RGBA", (w, h), (255, 255, 255, 0))
    img.putalpha(big.resize((w, h), Image.LANCZOS))
    return img


def draw_wrench(d, n):
    u = n / 48
    big = Image.new("L", (n, n), 0)
    bd = ImageDraw.Draw(big)
    bd.rounded_rectangle((21.5 * u, 14 * u, 26.5 * u, 46 * u), radius=2.5 * u, fill=255)  # handle
    bd.ellipse((16 * u, 2 * u, 32 * u, 18 * u), fill=255)  # head
    bd.rectangle((21 * u, 0 * u, 27 * u, 9 * u), fill=0)  # jaw opening
    rotated = big.rotate(-45, resample=Image.BICUBIC, center=(n / 2, n / 2))
    d.bitmap((0, 0), rotated, fill=255)


def blob():
    n = 64
    x, y, r, _ = grid(n, n, 1.0, 1.0)
    a = gauss(r, 0.38) * np.clip((1 - r) / 0.15, 0, 1)
    img = np.zeros((n, n, 4), dtype=np.uint8)
    img[..., :3] = 255
    img[..., 3] = (a * 255 + 0.5).astype(np.uint8)
    return Image.fromarray(img)


def dot():
    """Filled disc, anti-aliased over one texel; the nitro bar's rounded ends, and its middle from the center column."""
    n = 64
    x, y, r, _ = grid(n, n, n / 2, n / 2)
    a = np.clip(n / 2 - r, 0, 1)
    img = np.zeros((n, n, 4), dtype=np.uint8)
    img[..., :3] = 255
    img[..., 3] = (a * 255 + 0.5).astype(np.uint8)
    return Image.fromarray(img)


# Preview: the gauge put together from the textures, as the game draws it.

def preview(textures, rects, glyph_size, state, path):
    half = 150.0
    n = int(half * 2 * S)
    bg = Image.new("RGBA", (n, n), (58, 60, 64, 255))
    noise = np.random.default_rng(1).normal(0, 9, (n, n))
    bg_arr = np.asarray(bg, dtype=float)
    bg_arr[..., :3] += noise[..., None]
    out = Image.fromarray(np.clip(bg_arr, 0, 255).astype(np.uint8))

    def put(img, cx, cy, w, h, tint=(255, 255, 255), alpha=1.0, angle=0.0):
        img = img.convert("RGBA").resize((max(1, int(round(w * S))), max(1, int(round(h * S)))), Image.LANCZOS)
        if angle:
            img = img.rotate(-angle, resample=Image.BICUBIC, expand=True)
        arr = np.asarray(img, dtype=float)
        arr[..., :3] *= np.array(tint) / 255.0
        arr[..., 3] *= alpha
        img = Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8))
        out.alpha_composite(img, (int(round((cx + half) * S - img.width / 2)), int(round((cy + half) * S - img.height / 2))))

    def frame(atlas, i):
        row, col = divmod(i, CELLS)
        return atlas.crop((col * CELL, row * CELL, (col + 1) * CELL, (row + 1) * CELL))

    def arc(radius, width, a0, a1, color, alpha=1.0):
        c = Canvas(n, n)
        x, y, r, th = grid(n, n, half, half)
        c.paint(color, alpha * arc_cover(r, th, radius, width, a0, a1, S))
        out.alpha_composite(c.image())

    def text(s, cap_px, cx, cy, tint=TEXT):
        """Like HudDraw.Text: a whole word when the atlas has it, else character by character, with a shadow."""
        parts = [s] if s in rects and len(s) > 1 else list(s)
        advances = [(rects[p][2] - 2 * GLYPH_PAD) * cap_px / rects[p][4] for p in parts]
        for tex, color, alpha in (("glyphs_shadow", (0, 0, 0), SHADOW_ALPHA), ("glyphs", tint, 1.0)):
            x = cx - sum(advances) / 2
            for p, adv in zip(parts, advances):
                gx, gy, gw, gh, cap = rects[p]
                img = textures[tex].crop((gx, gy, gx + gw, gy + gh))
                put(img, x + adv / 2, cy, gw * cap_px / cap, gh * cap_px / cap, color, alpha)
                x += adv

    rpm, nitro, health, speed, gear, firing = state
    dial = min(REDLINE, rpm * REDLINE)
    put(textures["face"], 0, 0, FACE_HALF * 2, FACE_HALF * 2)
    hv = HEALTH_START + (HEALTH_END - HEALTH_START) * health
    put(frame(textures["health_glow"], round(health * (FRAMES - 1))), 0, 0, HEALTH_HALF * 2, HEALTH_HALF * 2, WHITE, 0.25)
    arc(HEALTH_R, HEALTH_W, HEALTH_START, HEALTH_END, RED, HEALTH_TRACK_ALPHA)
    arc(HEALTH_R, HEALTH_W, HEALTH_START, hv, WHITE)
    nitro_color = BLUE_FIRING if firing else BLUE
    put(frame(textures["nitro_glow"], round(nitro * (FRAMES - 1))), 0, 0, NITRO_HALF * 2, NITRO_HALF * 2, nitro_color,
        1.0 if firing else NITRO_GLOW_ALPHA)
    for a0, a1 in nitro_segments(SWEEP_START, dial_angle(nitro * 10)):
        arc(NITRO_R, NITRO_W, a0, a1, nitro_color)
    put(frame(textures["rpm_glow"], round(dial / REDLINE * (FRAMES - 1))), 0, 0, RPM_HALF * 2, RPM_HALF * 2, WHITE, 0.45)
    arc(TACH_R, TACH_W, SWEEP_START, dial_angle(dial), WHITE)
    r0, r1 = NEEDLE_SPAN
    mid = (r0 + r1) / 2
    nx, ny = polar(mid, dial_angle(dial))
    put(textures["needle"], nx, ny, NEEDLE_TEX[0] * (r1 - r0) / NEEDLE_TEX[1], r1 - r0, angle=dial_angle(dial))
    text("RPM", LABEL_CAP, 0, LABEL_Y)
    text("x1000", SUB_CAP, 0, SUB_Y)
    if firing:
        put(textures["blob"], 0, SPEED_Y, 84, 44, (60, 150, 255), 0.7)

    text(str(speed), SPEED_CAP, 0, SPEED_Y)
    text("km/h", WORD_CAP / S, 0, UNIT_Y)
    text(str(gear), GEAR_CAP, 0, GEAR_Y)
    # Bottle: dark navy, filled from the bottom to the nitro level, like Gauge.Draw.
    put(textures["bottle"], 0, BOTTLE_Y, BOTTLE_W, BOTTLE_H, NAVY)
    v = (BOTTLE_BOTTOM - (BOTTLE_BOTTOM - BOTTLE_TOP) * nitro) / 40
    bw, bh = textures["bottle"].size
    fill = textures["bottle"].crop((0, round(v * bh), bw, bh))
    put(fill, 0, BOTTLE_Y - BOTTLE_H / 2 + BOTTLE_H * (1 + v) / 2, BOTTLE_W, BOTTLE_H * (1 - v), nitro_color)
    hx, hy = polar(WRENCH_R, WRENCH_ANGLE)
    put(textures["wrench"], hx, hy, WRENCH_SIZE, WRENCH_SIZE)
    out.convert("RGB").save(path)


def write_cs(path, rects, glyph_size, stamp_layout, stamp_size):
    gw, gh = glyph_size
    columns, cell_w, cell_h, advance, baseline = stamp_layout
    sw, sh = stamp_size
    lines = [
        "// Generated by DriftPhysicsV/gauge/build_gauge_textures.py; edit that script and run it again.",
        "",
        "namespace DriftPhysics",
        "{",
        "    /// <summary>Textures in driftgauge.ytd, and where their content sits, in pixels at gauge scale 1.</summary>",
        "    static class GaugeTextures",
        "    {",
        '        public const string Dict = "driftgauge";',
        f"        public const float FaceHalf = {FACE_HALF}f;",
        f"        public const float RpmGlowHalf = {RPM_HALF}f, NitroGlowHalf = {NITRO_HALF}f, HealthGlowHalf = {HEALTH_HALF}f;",
        f"        public const int AtlasCells = {CELLS}, Frames = {FRAMES};",
        f"        public const float RpmGlowSpan = {dial_angle(REDLINE) - SWEEP_START}f;",
        f"        public const float NeedleInner = {NEEDLE_SPAN[0]}f, NeedleOuter = {NEEDLE_SPAN[1]}f, NeedleWidth = {NEEDLE_TEX[0] * (NEEDLE_SPAN[1] - NEEDLE_SPAN[0]) / NEEDLE_TEX[1]}f;",
        f"        public const float LineCoverage = {LINE_COVER}f;",
        f"        public const float Redline = {REDLINE}f;",
        f"        public const float TachRadius = {TACH_R}f, TachWidth = {TACH_W}f;",
        f"        public const float NitroRadius = {NITRO_R}f, NitroWidth = {NITRO_W}f, NitroGap = {NITRO_GAP}f;",
        f"        public const float HealthRadius = {HEALTH_R}f, HealthWidth = {HEALTH_W}f, HealthStart = {HEALTH_START}f, HealthEnd = {HEALTH_END}f;",
        f"        public const float SpeedCap = {SPEED_CAP}f, SpeedY = {SPEED_Y}f, UnitY = {UNIT_Y}f, GearCap = {GEAR_CAP}f, GearY = {GEAR_Y}f, WordCap = {WORD_CAP / S}f;",
        f"        public const float LabelY = {LABEL_Y}f, LabelCap = {LABEL_CAP}f, SubY = {SUB_Y}f, SubCap = {SUB_CAP}f;",
        f"        public const float BottleY = {BOTTLE_Y}f, BottleWidth = {BOTTLE_W}f, BottleHeight = {BOTTLE_H}f;",
        "        /// <summary>V of the bottle's top and bottom in bottle.dds, the range its fill covers.</summary>",
        f"        public const float BottleFillTop = {BOTTLE_TOP / 40}f, BottleFillBottom = {BOTTLE_BOTTOM / 40}f;",
        f"        public const float WrenchRadius = {WRENCH_R}f, WrenchAngle = {WRENCH_ANGLE}f, WrenchSize = {WRENCH_SIZE}f;",
        f"        public const int TextShadowAlpha = {round(SHADOW_ALPHA * 255)};",
        f"        public const int LineWidth = {LINE_TEX[0]}, LineHeight = {LINE_TEX[1]}, AtlasSize = {ATLAS}, AtlasCell = {CELL};",
        "",
        "        /// <summary>",
        "        /// Stamp's characters in stamp.dds and stamp_shadow.dds, in cells of StampColumns columns: each cell's size in UV,",
        "        /// and its width and height, the advance, and the baseline from the cell's top, over cap height.",
        "        /// </summary>",
        f'        public const string StampChars = "{STAMP_CHARS[:-1].replace(chr(92), chr(92) * 2).replace(chr(34), chr(92) + chr(34))}\\u00b0";',
        f"        public const int StampColumns = {columns}, StampWidth = {sw}, StampHeight = {sh};",
        f"        public const float StampCellU = {cell_w / sw:.6f}f, StampCellV = {cell_h / sh:.6f}f;",
        f"        public const float StampCellWidth = {cell_w / STAMP_CAP:.6f}f, StampCellHeight = {cell_h / STAMP_CAP:.6f}f;",
        f"        public const float StampAdvance = {advance / STAMP_CAP:.6f}f, StampBaseline = {baseline / STAMP_CAP:.6f}f;",
        "",
        "        /// <summary>",
        "        /// Glyphs in glyphs.dds and glyphs_shadow.dds: u1, v1, u2, v2, width over height, height over cap height, and",
        "        /// padding on each side over cap height.",
        "        /// </summary>",
        "        public static readonly System.Collections.Generic.Dictionary<string, float[]> Glyphs =",
        "            new System.Collections.Generic.Dictionary<string, float[]>",
        "        {",
    ]
    for text, (x, y, w, h, cap) in rects.items():
        lines.append(f'            ["{text}"] = new[] {{ {x / gw:.6f}f, {y / gh:.6f}f, {(x + w) / gw:.6f}f, {(y + h) / gh:.6f}f, '
                     f"{w / h:.6f}f, {h / cap:.6f}f, {GLYPH_PAD / cap:.6f}f }},")
    lines += ["        };", "    }", "}", ""]
    with open(path, "w", newline="\n") as f:
        f.write("\n".join(lines))


def main():
    out_dir = sys.argv[1]
    os.makedirs(out_dir, exist_ok=True)
    textures = {
        "face": face(),
        "rpm_glow": glow_atlas(RPM_HALF, TACH_R, SWEEP_START, dial_angle(REDLINE) - SWEEP_START, True),
        "nitro_glow": glow_atlas(NITRO_HALF, NITRO_R, SWEEP_START, SWEEP_END - SWEEP_START,
                                 inner_fade=(NITRO_R, NITRO_W / 2 + NITRO_FADE, NITRO_FADE_ALPHA)),
        "health_glow": glow_atlas(HEALTH_HALF, HEALTH_R, HEALTH_START, HEALTH_END - HEALTH_START),
        "line": line(),
        "needle": needle(),
        "bottle": bottle(),
        "wrench": icon(draw_wrench),
        "blob": blob(),
        "dot": dot(),
    }
    textures["glyphs"], textures["glyphs_shadow"], rects, glyph_size = glyphs()
    textures["stamp"], textures["stamp_shadow"], stamp_layout = stamp()
    for name, img in textures.items():
        write_dds(img, os.path.join(out_dir, name + ".dds"))
    preview(textures, rects, glyph_size, (0.72, 0.6, 0.7, 125, 3, False), os.path.join(out_dir, "preview.png"))
    preview(textures, rects, glyph_size, (0.95, 0.35, 0.7, 186, 4, True), os.path.join(out_dir, "preview_nitro.png"))
    stamp_preview(textures, stamp_layout, os.path.join(out_dir, "stamp_preview.png"))
    if len(sys.argv) > 2:
        write_cs(sys.argv[2], rects, glyph_size, stamp_layout, textures["stamp"].size)
    print("wrote", ", ".join(sorted(textures)), "to", out_dir)


if __name__ == "__main__":
    main()
