"""Draw the aura's textures for driftfx.ytd.

usage: build_aura_textures.py <out_dir>

Writes to out_dir:
  aura_plasma.dds          8 x 16 cells of 128 x 256: the Plasma style's sheet, 128 frames; white, with soft alpha. Streaks
                           flow up through it like a liquid, bent by a swirling flow, into a fade out toward the top
  aura_plasma_core.dds     same cells: thin highlights that slide up along the streaks, low in the sheet
  aura_aurora.dds          8 x 16 cells of 128 x 256: the Aurora style's sheet of glow, 128 frames; white, with soft
                           alpha. Soft tongues rise through it slowly, in groups that blend across, meandering from side
                           to side, into a flow that fades out toward the top; its sides are soft, for sheets that
                           overlap
  aura_aurora_core.dds     same cells: the glow low in the sheet, near the car, drawn over it in a lighter color
  aura_cloud.dds           as aura_aurora, for the Cloud style: wider tongues, blurred more, with no strands and only a
                           little meander; a soft cloud. The game plays it at half Aurora's frame rate
  aura_cloud_core.dds      as aura_aurora_core, for it
  aura_glow.dds            4 x 1 cells of 256 x 256: haze, wide and brightest low; a speck; and two long feathers,
                           pointing up, one slightly bent and one more; white, tinted dark for feathers
  aura_halo.dds            1 x 4 cells of 1024 x 128 for the Halo style: ribbons of silk, each a ring laid flat, with no
                           seam; white, with soft alpha. Halo's cloud is aura_cloud
  preview_aura_halo.png     its cells, tinted, on grey
  preview_aura_<style>.png  every cell, tinted, with its core, on grey
  motion_aura_<style>.gif   the loop at the game's frame rate for it

The textures go into driftfx.ytd with build_driftfx_textures.py's. Needs NumPy, SciPy, and Pillow 11.2 or later.
"""
import math
import os
import sys

import numpy as np
from PIL import Image
from scipy import ndimage

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from build_driftfx_textures import on_grey, smooth, to_rgba, write_dds  # noqa: E402

CELL_W, CELL_H, SS = 128, 256, 2
VARIANTS, FRAMES = 1, 128
COLUMNS = 8
# Each style's frame rate, as in CarAura.cs; how far the flow swings from side to side, in cell half widths; whether it
# has brushed strands; its blur, up and across, in pixels of the cell; and its tongues' widths, in cell half widths.
STYLES = {
    "plasma": dict(fps=24, plasma=True),
    "aurora": dict(fps=24, meander=0.12, strands=True, blur=(6, 5), wide=(0.15, 0.32)),
    "cloud": dict(fps=12, meander=0.03, strands=False, blur=(12, 10), wide=(0.25, 0.45)),
}
# Plasma: turns of the streak pattern up the sheet a loop, the highlights making one more; and cycles of the flow's
# bending a loop.
PLASMA_TURNS, PLASMA_CYCLES = 3, 4
GLOW = 256
BLUE, CYAN = (0x40, 0x90, 0xFF), (0x70, 0xE8, 0xFF)  # as AuraFx.cs's Blue and its glow


def periodic_noise(seed, across, along, shape, up=0.0):
    """Smooth noise, 0 to 1, wrapping up the cell; `up` moves it up, in cell heights, so 1 is a whole turn."""
    h, w = shape
    rng = np.random.default_rng(seed)
    g = rng.random((along, across + 4))
    y = ((np.arange(h) + 0.5) / h + up) * along
    x = (np.arange(w) + 0.5) / w * across + 1.5
    yy, xx = np.meshgrid(y, x, indexing="ij")
    return np.clip(ndimage.map_coordinates(g, [yy % along, xx], order=3, mode="grid-wrap"), 0, 1)


def axes():
    """Supersampled cell coordinates: X -1 to 1 across, Y 0 at the bottom to 1 at the top."""
    w, h = CELL_W * SS, CELL_H * SS
    return np.meshgrid((np.arange(w) + 0.5) / w * 2 - 1, 1 - (np.arange(h) + 0.5) / h)


def zigzag(y, cycles, phase):
    """Triangle wave, -1 to 1."""
    t = (y * cycles + phase) % 1.0
    return 4 * np.abs(t - 0.5) - 1


TONGUES, GROUPS = 24, 6  # in each sheet; a group's tongues rise together, side by side


def strands(seed, across, x, Y, t):
    """
    Thin vertical strands, 0 to 1, about `across` of them over the cell's width, each brighter and dimmer along its
    length; they rise one cell height over the loop.
    """
    rng = np.random.default_rng(seed)
    grid = rng.random((3, across + 4))
    rows = ((1 - Y) * 3 + t * 3) % 3
    cols = (x + 1) / 2 * across + 1.5
    return np.clip(ndimage.map_coordinates(grid, [rows, cols], order=3, mode="grid-wrap"), 0, 1) ** 2


def sheet(variant, frame, style):
    """
    A sheet's alpha and core alpha at a frame: soft tongues that rise through it in groups side by side, each moving up
    1 + its length over the loop and coming back in from below, so it flows without a seam; blurred together, so a
    group rises as one wide front. A slow wave carries them from side to side as they rise, and, with the style's strands,
    fine brushed strands run up through the flow with it. Only the outline stays: soft sides, a short fade in at the
    bottom, and a long fade out to the top.
    """
    meander_size, (blur_up, blur_across) = style["meander"], style["blur"]
    X, Y = axes()
    t = frame / FRAMES
    rng = np.random.default_rng(100 * variant)
    sides = 1 - smooth(0.5, 1.0, np.abs(X))
    outline = sides * smooth(0.0, 0.12, Y) * (1 - smooth(0.25, 1.0, Y)) ** 1.3
    clear = np.ones_like(X)
    groups = [(rng.uniform(-0.6, 0.6), (g + rng.uniform(0, 0.5)) / GROUPS, rng.uniform(0.4, 0.65)) for g in range(GROUPS)]
    for i in range(TONGUES):
        gx, gphase, glength = groups[i % GROUPS]
        x0, phase = gx + rng.uniform(-0.3, 0.3), gphase + rng.uniform(-0.03, 0.03)
        length, wide = glength * rng.uniform(0.8, 1.1), rng.uniform(*style["wide"])
        lean, cycles, jag_size = rng.uniform(-0.15, 0.15), rng.uniform(3, 5), rng.uniform(0.005, 0.015)
        bottom = -length + ((phase + t) % 1.0) * (1 + length)
        u = (Y - bottom) / length  # 0 at the tongue's base, 1 at its tip
        inside = (u > 0) & (u < 1)
        uc = np.clip(u, 0, 1)
        # Zigzag edges fixed to the tongue, so they rise with it; bigger toward the tip.
        jag = zigzag(uc * length, cycles, rng.uniform(0, 1)) * jag_size * (0.3 + uc)
        # The meander: a wave that rises through the sheet, twice a loop, so the flow swings back and forth.
        meander = meander_size * np.sin(2 * math.pi * (1.5 * Y - 2 * t) + 2 * x0)
        center = x0 + lean * uc * uc + jag + meander
        half = wide * (1 - uc) ** 0.65 * smooth(0.0, 0.12, uc) + 1e-3
        d = np.abs(X - center) / half
        body = np.clip(1 - d, 0, 1) ** 1.5 * inside
        clear *= 1 - 0.5 * body
    # Blurred across too, so a group's tongues run together into one front.
    flames = ndimage.gaussian_filter(1 - clear, sigma=(blur_up * SS, blur_across * SS))
    if style["strands"]:
        # Brushed strands, fine and coarser, rising with the flow and swinging with its meander.
        sway = meander_size * np.sin(2 * math.pi * (1.5 * Y - 2 * t))
        brush = 0.6 * strands(100 * variant + 7, 56, X - sway, Y, t) + 0.4 * strands(100 * variant + 8, 18, X - sway, Y, t)
        flames = flames * (0.35 + 0.9 * brush)
    # The glow follows the flow, strongest near the car.
    core = 0.8 * flames * (1 - smooth(0.05, 0.5, Y)) * outline
    alpha = np.clip(0.12 * outline + flames * outline, 0, 1)
    return alpha, np.clip(core, 0, 1)


def wrapped(grid, rows, cols):
    """Smooth samples of a grid that wraps both ways, at rows and cols in grid cells."""
    h, w = grid.shape
    return ndimage.map_coordinates(grid, [rows % h, cols % w], order=3, mode="grid-wrap")


def plasma(frame):
    """
    A Plasma sheet's alpha and core alpha at a frame, flowing like a liquid: streaks that scroll up one turn of their
    pattern a loop, bent by a swirling flow that is crossfaded between two staggered copies, so the bending never
    visibly resets; and thin highlights that scroll up faster, sliding along the streaks. Only the outline stays.
    """
    X, Y = axes()
    t = frame / FRAMES
    sides = 1 - smooth(0.5, 1.0, np.abs(X))
    outline = sides * smooth(0.0, 0.12, Y) * (1 - smooth(0.3, 1.0, Y)) ** 1.2
    rng = np.random.default_rng(300)
    swirl = rng.random((3, 4))  # the flow's potential, wrapping: 3 cells up the sheet, 4 across
    streak_grid, broad_grid, light_grid = rng.random((2, 7)), rng.random((2, 3)), rng.random((3, 11))
    # Swirl from the potential's curl, in sheet heights and half widths, moving up with the flow.
    rows = ((1 - Y) * 3 + t * 3)
    cols = (X + 1) / 2 * 4
    eps = 0.05
    dpdy = (wrapped(swirl, rows - eps, cols) - wrapped(swirl, rows + eps, cols)) / (2 * eps) * 3
    dpdx = (wrapped(swirl, rows, cols + eps) - wrapped(swirl, rows, cols - eps)) / (2 * eps) * 2
    flow_x, flow_y = dpdy * 0.06, -dpdx * 0.03

    def layers(sample):
        """The pattern bent by the flow: two copies half a cycle apart, each bent more through its cycle, crossfaded."""
        out = 0.0
        for shift in (0.0, 0.5):
            f = (t * PLASMA_CYCLES + shift) % 1.0
            weight = 1 - abs(2 * f - 1)
            out = out + weight * sample(X - flow_x * f, Y - flow_y * f)
        return out

    def streaks(x, y):
        # Ridged noise stretched up the sheet, scrolling up a whole turn of its pattern a loop.
        up = (1 - y) * 2 + t * 2 * PLASMA_TURNS
        ridge = 1 - np.abs(2 * wrapped(streak_grid, up, (x + 1) / 2 * 7) - 1)
        broad = wrapped(broad_grid, up, (x + 1) / 2 * 3)
        return ridge ** 2 * (0.35 + 0.65 * broad)

    def highlights(x, y):
        # Thin bright lines, scrolling up faster than the streaks.
        up = (1 - y) * 3 + t * 3 * (PLASMA_TURNS + 1)
        return (1 - np.abs(2 * wrapped(light_grid, up, (x + 1) / 2 * 11) - 1)) ** 8

    flames = layers(streaks)
    shine = layers(highlights) * flames
    alpha = np.clip((0.15 + 0.95 * flames) * outline, 0, 1)
    core = np.clip(1.2 * shine * (1 - smooth(0.1, 0.75, Y)) * outline, 0, 1)
    return alpha, core


def down(a):
    h, w = a.shape
    return a.reshape(h // SS, SS, w // SS, SS).mean(axis=(1, 3))


def build_sheets(style):
    rows = VARIANTS * FRAMES // COLUMNS
    fill = np.zeros((rows * CELL_H, COLUMNS * CELL_W, 4), np.uint8)
    core = np.zeros_like(fill)
    for v in range(VARIANTS):
        for k in range(FRAMES):
            a, c = plasma(k) if style.get("plasma") else sheet(v, k, style)
            i = v * FRAMES + k
            r, col = i // COLUMNS * CELL_H, i % COLUMNS * CELL_W
            a, c = down(a), down(c)
            fill[r:r + CELL_H, col:col + CELL_W] = to_rgba(np.ones_like(a), a)
            core[r:r + CELL_H, col:col + CELL_W] = to_rgba(np.ones_like(c), c)
    return fill, core


def feather(seed, bend):
    """
    A long feather's alpha, pointing up, as a flight feather: a slender vane, nearly as wide along most of its length and
    pointed at the tip, with notches in its edges and a thin quill showing through, bent sideways by bend.
    """
    n = GLOW * SS
    axis = (np.arange(n) + 0.5) / n * 2 - 1
    X, Y = np.meshgrid(axis, -axis)  # Y up
    rng = np.random.default_rng(seed)
    u = (Y + 0.92) / 1.84  # 0 at the quill's end, 1 at the tip
    center = bend * (u - 0.5) ** 2 - bend / 4
    vane = 0.15 * np.sin(np.pi * np.clip(u, 0, 1) ** 1.6) ** 0.45 * smooth(0.1, 0.2, u)
    # Notches: splits between barbs, slanting toward the tip.
    slant = (u - 0.8 * np.abs(X - center)) * 22 + rng.uniform(0, 1)
    notches = 1 - 0.9 * smooth(0.6, 1.0, np.abs(np.sin(np.pi * slant)) ** 6) * smooth(0.3, 0.9, np.abs(X - center) / (vane + 1e-3))
    d = np.abs(X - center)
    body = smooth(0.0, 0.03, vane - d) * notches * (u > 0) * (u < 1)
    quill = np.clip(1 - d / 0.012, 0, 1) * (u > -0.05) * (u < 0.95) * 0.6
    alpha = np.clip(np.maximum(body * (1 - 0.35 * quill / 0.6), quill), 0, 1)
    return alpha.reshape(GLOW, SS, GLOW, SS).mean(axis=(1, 3))


def build_glow():
    n = GLOW
    axis = (np.arange(n) + 0.5) / n * 2 - 1
    X, Y = np.meshgrid(axis, -axis)  # Y up
    haze = np.exp(-(X / 0.55) ** 2) * np.exp(-((Y + 0.6) / 0.9) ** 2) * (1 - smooth(0.8, 1.0, np.abs(X))) * (1 - smooth(0.8, 1.0, np.abs(Y)))
    speck = np.clip(np.exp(-(X ** 2 + Y ** 2) / 0.02) + 0.6 * np.exp(-(X ** 2 + Y ** 2) / 0.003), 0, 1) * (1 - smooth(0.8, 1.0, np.hypot(X, Y)))
    out = np.zeros((n, 4 * n, 4), np.uint8)
    for i, a in enumerate((haze / haze.max(), speck, feather(1, 0.6), feather(2, 0.9))):
        out[:, i * n:(i + 1) * n] = to_rgba(np.ones_like(a), a)
    return out


HALO_W, HALO_H, RIBBONS = 1024, 128, 4


def around(rng, waves, x):
    """A smooth wave around a ring, -1 to 1, from a few whole waves, so it has no seam; x is 0 to 1."""
    parts = [(k, rng.uniform(0.4, 1.0) / k ** 0.6, rng.uniform(0, 2 * math.pi)) for k in waves]
    return sum(a * np.sin(2 * math.pi * k * x + p) for k, a, p in parts) / sum(a for _, a, _ in parts)


def ribbon(seed):
    """
    A ribbon's alpha: silk whose middle and height wander along it, down to a thin twist in places, so neither edge is ever
    straight. Threads run along it, spread over its height, each brighter and dimmer on its way, with a thin veil between
    them that is gone before the edges, and stray wisps that leave them.
    """
    rng = np.random.default_rng(seed)
    w, h = HALO_W * SS, HALO_H * SS
    x, y = np.meshgrid((np.arange(w) + 0.5) / w, 1 - (np.arange(h) + 0.5) / h)  # y up, 0 to 1
    middle = 0.5 + 0.13 * around(rng, (1, 2, 3), x)
    half = 0.05 + 0.25 * np.clip(0.5 + 0.6 * around(rng, (1, 2, 3, 4), x), 0, 1) ** 1.3
    inside = (y - middle) / half
    # A soft veil, uneven along the ribbon, strongest between the threads.
    veil = 0.16 * np.clip(0.5 + 0.7 * around(rng, (2, 3, 5), x + 0.25 * y), 0, 1) * np.exp(-1.8 * inside ** 2)
    clear = 1 - veil
    for place in (-0.95, -0.6, -0.15, 0.3, 0.7, 1.0):
        height = middle + half * (place + 0.35 * around(rng, (2, 3, 4), x)) + 0.018 * around(rng, (5, 8, 11), x)
        light = np.clip(0.42 + 0.85 * around(rng, (1, 2, 3, 5), x), 0, 1) * rng.uniform(0.55, 1.0)
        thick = 0.010 * (1 + 0.6 * around(rng, (2, 3, 6), x))
        d = y - height
        toward = np.where(d * place < 0, 0.09, 0.022)  # its glow falls toward the middle
        clear *= 1 - np.clip(light * (0.85 * np.exp(-(d / thick) ** 2) + 0.22 * np.exp(-np.abs(d) / toward)), 0, 1)
    for _ in range(7):
        # A wisp starts on the ribbon, leaves it, and thins out.
        start, length, way = rng.uniform(0, 1), rng.uniform(0.10, 0.22), rng.choice([-1, 1])
        u = ((x - start) % 1.0) / length
        d = y - (middle + half * way * (0.5 + 0.9 * u ** 1.5))
        clear *= 1 - 0.4 * np.exp(-(d / 0.008) ** 2) * smooth(0, 0.25, u) * np.clip(1 - u, 0, 1)
    return np.clip(1 - clear, 0, 1) * smooth(0.0, 0.05, y) * (1 - smooth(0.95, 1.0, y))


def build_halo():
    out = np.zeros((RIBBONS * HALO_H, HALO_W, 4), np.uint8)
    for i in range(RIBBONS):
        a = down(ribbon(40 + i))
        out[i * HALO_H:(i + 1) * HALO_H] = to_rgba(np.ones_like(a), a)
    return out


def motion(fill, core, path, fps):
    """The variants side by side, looping once, tinted with the core over them."""
    frames = []
    for k in range(FRAMES):
        strip = Image.new("RGBA", (VARIANTS * CELL_W, CELL_H), (58, 60, 64, 255))
        for v in range(VARIANTS):
            i = v * FRAMES + k
            r, col = i // COLUMNS * CELL_H, i % COLUMNS * CELL_W
            for atlas, tint in ((fill, BLUE), (core, CYAN)):
                cell = atlas[r:r + CELL_H, col:col + CELL_W].astype(float)
                cell[..., :3] *= np.array(tint) / 255
                strip.alpha_composite(Image.fromarray(cell.astype(np.uint8)), (v * CELL_W, 0))
        frames.append(strip.convert("RGB").resize((VARIANTS * CELL_W * 2, CELL_H * 2), Image.LANCZOS))
    frames[0].save(path, save_all=True, append_images=frames[1:], duration=1000 // fps, loop=0)


def main():
    out_dir = sys.argv[1]
    os.makedirs(out_dir, exist_ok=True)
    write_dds(build_glow(), os.path.join(out_dir, "aura_glow.dds"))
    halo = build_halo()
    write_dds(halo, os.path.join(out_dir, "aura_halo.dds"))
    on_grey([(halo, CYAN)], (1024, 512)).save(os.path.join(out_dir, "preview_aura_halo.png"))
    for name, style in STYLES.items():
        fill, core = build_sheets(style)
        write_dds(fill, os.path.join(out_dir, f"aura_{name}.dds"))
        write_dds(core, os.path.join(out_dir, f"aura_{name}_core.dds"))
        on_grey([(fill, BLUE), (core, CYAN)], (1024, 4096)).save(os.path.join(out_dir, f"preview_aura_{name}.png"))
        motion(fill, core, os.path.join(out_dir, f"motion_aura_{name}.gif"), style["fps"])


if __name__ == "__main__":
    main()
