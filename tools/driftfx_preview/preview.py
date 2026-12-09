"""Render videos of the drift effects' motion: DriftPhysicsV's own code, run outside the game.

usage: preview.py <out_dir> [scenario ...] [--palette NAME] [--outline accent] [--light] [--still SECONDS ... | --cover]

Scenarios: steady, donut, switch, brake, slow, burst, fast, spikes, and circles; default all. Writes
motion_<scenario>.mp4 to out_dir: chase camera above, side below; still air at the left, wind at the right. With
--still, writes motion_<scenario>.png with those moments instead. With --cover, prints how much of the chase camera's
view, and of the car in it, the smoke hides: mean, and highest.

Draws with the textures of DriftPhysicsV/driftfx/textures/, from build_driftfx_textures.py. Uses half the
processor's cores. Needs NumPy, Pillow, ffmpeg, and the .NET SDK.
"""
import argparse
import math
import os
import subprocess
import sys
from concurrent.futures import ProcessPoolExecutor

import numpy as np
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
FX = os.path.join(HERE, "..", "..", "DriftPhysicsV", "driftfx")
sys.path.insert(0, FX)
import build_driftfx_textures as art  # noqa: E402

W, H, RATE = 640, 360, 30
SCENARIOS = ("steady", "donut", "switch", "brake", "slow", "burst", "fast", "spikes", "circles")
OUTLINE = "black"
WORKERS = max(1, (os.cpu_count() or 2) // 2)
atlases = {}


def atlas(name):
    if name not in atlases:
        atlases[name] = Image.open(os.path.join(FX, "textures", name + ".dds")).convert("RGBA")
    return atlases[name]


def read(path):
    """Frames of {view: (camera, puffs, accents)}."""
    frames, view = [], None
    for line in open(path):
        kind, *rest = line.split()
        if kind == "view":
            if rest[0] == "chase":
                frames.append({})
            v = [float(x) for x in rest[1:]]
            camera = dict(eye=v[0:3], fwd=v[3:6], right=v[6:9], up=v[9:12], focal=v[12], car=v[13:16], nose=v[16:19], side=v[19:22], speed=v[22])
            camera = {k: np.array(x) if isinstance(x, list) else x for k, x in camera.items()}
            view = frames[-1][rest[0]] = (camera, [], [])
            spikes, circles = camera["spikes"], camera["circles"] = [], []
        elif kind == "circle":
            circles.append([float(x) for x in rest])
        elif kind == "spikes":
            spikes.append([float(x) for x in rest])
        else:
            view[1 if kind == "puff" else 2].append([float(x) for x in rest])
    return frames


def paste(img, name, box, q, tint, mirror=False, hidden=None, ground=H):
    """The atlas cell in box on the parallelogram q: center, and edges to the right and up; hidden by the mask, and below row ground."""
    cx, cy, xx, xy, yx, yy = q
    rx, ry = abs(xx) + abs(yx), abs(xy) + abs(yy)
    x0, y0, x1, y1 = max(0, int(cx - rx)), max(0, int(cy - ry)), min(W, int(cx + rx) + 2), min(H, int(cy + ry) + 2, int(ground))
    det = xx * yy - xy * yx
    if x1 <= x0 or y1 <= y0 or abs(det) < 1:
        return
    size = box[2] - box[0]
    cell = atlas(name).crop(box)
    if mirror:
        cell = cell.transpose(Image.FLIP_LEFT_RIGHT)
    # Smaller first, so small puffs aren't jagged.
    small = size
    while small > 16 and small > 2.5 * max(math.hypot(xx, xy), math.hypot(yx, yy)) * 2:
        small //= 2
    cell = cell.convert("RGBa")
    if small != size:
        cell = cell.resize((small, small), Image.BOX)
    # Screen to the cell: p = center + x * u + y * v, with u and v from -1 to 1, v up.
    h = small / 2
    a, b = yy / det * h, -yx / det * h
    c, d = xy / det * h, -xx / det * h  # row = h - v * h
    ox, oy = x0 - cx, y0 - cy
    out = cell.transform((x1 - x0, y1 - y0), Image.AFFINE, (a, b, h + a * ox + b * oy, c, d, h + c * ox + d * oy), Image.BILINEAR).convert("RGBA")
    r, g, bl, al = out.split()
    out = Image.merge("RGBA", [ch.point(lambda v, t=t: int(v * t / 255)) for ch, t in zip((r, g, bl), tint)] + [al])
    if hidden is not None:
        out.putalpha(Image.composite(Image.new("L", out.size, 0), out.getchannel("A"), hidden.crop((x0, y0, x1, y1))))
    img.alpha_composite(out, (x0, y0))


def paste_corners(img, name, box, q, tint, mirror, hidden):
    """The atlas cell in box in perspective: corners from its top left, clockwise; hidden by the mask."""
    cell = atlas(name).crop(box)
    if mirror:
        cell = cell.transpose(Image.FLIP_LEFT_RIGHT)
    s, m, v = cell.width, [], []
    for (x, y), (u0, v0) in zip(np.reshape(q, (4, 2)), ((0, 0), (s, 0), (s, s), (0, s))):
        m += [[x, y, 1, 0, 0, 0, -u0 * x, -u0 * y], [0, 0, 0, x, y, 1, -v0 * x, -v0 * y]]
        v += [u0, v0]
    # Twice the size, for thin lines.
    k = 2
    c = np.linalg.solve(np.array(m), np.array(v))
    c[[0, 1, 3, 4, 6, 7]] /= k
    out = cell.convert("RGBa").transform((W * k, H * k), Image.PERSPECTIVE, c.tolist(), Image.BILINEAR).resize((W, H), Image.BOX).convert("RGBA")
    r, g, b, al = out.split()
    out = Image.merge("RGBA", [ch.point(lambda v, t=t: int(v * t / 255)) for ch, t in zip((r, g, b), tint)] + [Image.composite(Image.new("L", (W, H), 0), al, hidden)])
    img.alpha_composite(out)


def ground_row(cam, depth):
    """Row below which what faces the camera at a depth is under the road."""
    return min(H, max(0, H / 2 + cam["focal"] * (cam["eye"][2] / depth + cam["fwd"][2]) / cam["up"][2]))


def draw_view(view, palette, label):
    cam, puffs, accents = view
    colors, accent_colors = art.PALETTES[palette]
    eye, fwd, right, up, focal = cam["eye"], cam["fwd"], cam["right"], cam["up"], cam["focal"]

    def project(p):
        d = np.asarray(p) - eye
        z = d @ fwd
        return W / 2 + focal * (d @ right) / max(z, 0.05), H / 2 - focal * (d @ up) / max(z, 0.05), z

    img = Image.new("RGBA", (W, H), (70, 78, 92, 255))
    draw = ImageDraw.Draw(img)
    horizon = int(H / 2 + focal * fwd[2] / math.hypot(fwd[0], fwd[1]))
    draw.rectangle((0, horizon, W, H), fill=(62, 63, 66, 255))
    # Marks on the road every 4 m, to show the speed.
    base = np.floor(cam["car"][:2] / 4) * 4
    for i in range(-9, 10):
        for j in range(-9, 10):
            x, y = base + (i * 4, j * 4)
            q = [project((x + a, y + b, 0)) for a, b in ((-0.5, -0.06), (0.5, -0.06), (0.5, 0.06), (-0.5, 0.06))]
            if min(p[2] for p in q) > 0.5:
                draw.polygon([p[:2] for p in q], fill=(92, 93, 96, 255))
    mask = Image.new("L", (W, H), 0)
    mask_draw = ImageDraw.Draw(mask)
    for (y0, y1, x, z0, z1), color in (((-2.2, 2.3, 0.92, -0.3, 0.3), (150, 40, 46)), ((-1.6, 0.8, 0.72, 0.3, 0.8), (88, 26, 32))):
        corner = lambda a, b, c: cam["car"] + cam["nose"] * a + cam["side"] * b + np.array([0, 0, c])
        faces = [[(y0, -x, z0), (y0, x, z0), (y0, x, z1), (y0, -x, z1)], [(y1, -x, z0), (y1, x, z0), (y1, x, z1), (y1, -x, z1)],
                 [(y0, -x, z0), (y1, -x, z0), (y1, -x, z1), (y0, -x, z1)], [(y0, x, z0), (y1, x, z0), (y1, x, z1), (y0, x, z1)],
                 [(y0, -x, z1), (y0, x, z1), (y1, x, z1), (y1, -x, z1)]]
        for n, q in sorted(enumerate(faces), key=lambda f: -np.mean([project(corner(*c))[2] for c in f[1]])):
            poly = [project(corner(*c))[:2] for c in q]
            draw.polygon(poly, fill=tuple(int(v * (0.65 + 0.09 * n)) for v in color) + (255,))
            mask_draw.polygon(poly, fill=255)
    depth = project(cam["car"])[2]

    puffs = sorted(puffs, key=lambda p: -p[0])[-139:]
    c, n = art.CELL, art.CELLS
    for name in ("puffs_ink", "puffs"):
        for p in puffs:
            cell = int(p[8])
            box = (cell % n * c, cell // n * c, cell % n * c + c, cell // n * c + c)
            tint = art.INK if name == "puffs_ink" else art.ramp(colors, p[7])
            q = list(p[1:7])
            if name == "puffs_ink" and OUTLINE == "accent":
                tint, q[1] = accent_colors[0], q[1] - p[10]
            paste(img, name, box, q, tint, p[9] > 0, mask if p[0] > depth else None, ground_row(cam, p[0]))
    s = art.RING_CELL
    for a in cam["circles"]:
        # The car's mask has no depth: circles on the near side are in front of it.
        i = int(a[8])
        paste(img, "rings", (i % 4 * s, i // 4 * s, i % 4 * s + s, i // 4 * s + s), a[1:7], accent_colors[int(a[7])], False, None if a[10] else mask)
    s = art.NITRO_CELL
    for a in cam["spikes"]:
        i = int(a[10])
        paste_corners(img, "nitro_side", (i % 2 * s, i // 2 * s, i % 2 * s + s, i // 2 * s + s), a[1:9], accent_colors[int(a[9])], a[11] > 0, mask)
    s = art.ACCENT_CELL
    for a in accents:
        i = int(a[8]) * 4 + int(a[9])
        box = (i % art.ACCENT_CELLS * s, i // art.ACCENT_CELLS * s, i % art.ACCENT_CELLS * s + s, i // art.ACCENT_CELLS * s + s)
        paste(img, "accents", box, a[1:7], accent_colors[int(a[7])], False, mask if a[0] > depth + 1 else None)
    ImageDraw.Draw(img).text((8, 6), f"{label}, {cam['speed'] * 3.6:.0f} km/h", fill=(255, 255, 255, 255), font_size=14)
    return img.convert("RGB")


def cover(job):
    """Parts of the chase view and of the car in it that smoke hides, for still air and wind."""
    out = []
    for frame in job[:2]:
        cam, puffs, _ = frame["chase"]
        rgb = np.asarray(draw_view((cam, [], []), job[2], "")).astype(int)
        car = rgb[..., 0] > rgb[..., 1] * 2
        layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
        depth = (cam["car"] - cam["eye"]) @ cam["fwd"]
        c, n = art.CELL, art.CELLS
        for p in sorted(puffs, key=lambda p: -p[0])[-139:]:
            cell = int(p[8])
            box = (cell % n * c, cell // n * c, cell % n * c + c, cell // n * c + c)
            paste(layer, "puffs_ink", box, p[1:7], art.INK, p[9] > 0, Image.fromarray(car.astype(np.uint8) * 255) if p[0] > depth else None, ground_row(cam, p[0]))
        hidden = np.asarray(layer)[..., 3] > 127
        out += [hidden.mean(), hidden[car].mean() if car.any() else 0]
    return out


def draw_frame(job):
    old, new, palette = job
    out = Image.new("RGB", (W * 2, H * 2))
    for col, (frame, label) in enumerate(((old, "Still air"), (new, "Wind"))):
        for row, view in enumerate(("chase", "side")):
            out.paste(draw_view(frame[view], palette, label), (col * W, row * H))
    return out.tobytes()


def set_outline(name):
    global OUTLINE
    OUTLINE = name


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("out_dir")
    parser.add_argument("scenarios", nargs="*", default=SCENARIOS)
    parser.add_argument("--palette", default="Yellow")
    parser.add_argument("--outline", choices=("black", "accent"), default="black")
    parser.add_argument("--still", type=float, nargs="+")
    parser.add_argument("--light", action="store_true", help="Light preset")
    parser.add_argument("--cover", action="store_true", help="print how much the smoke hides")
    args = parser.parse_args()
    os.makedirs(args.out_dir, exist_ok=True)
    subprocess.run(["dotnet", "build", "-c", "Release", "-v", "quiet", "-nologo", "-clp:ErrorsOnly", HERE], check=True)
    exe = os.path.join(HERE, "bin", "Release", "driftfx_preview.exe")
    with ProcessPoolExecutor(WORKERS, initializer=set_outline, initargs=(args.outline,)) as pool:
        for name in args.scenarios or SCENARIOS:
            runs = []
            for scale in ("0", "1"):
                path = os.path.join(HERE, "obj", f"{name}_{scale}.txt")
                subprocess.run([exe, name, scale, path] + ["Light"] * args.light, check=True)
                runs.append(read(path))
            jobs = [(a, b, args.palette) for a, b in zip(*runs)]
            if args.cover:
                c = np.array(list(pool.map(cover, jobs[::4], chunksize=2))) * 100
                print(f"{name:7}" + "   ".join(f"{label}: view {c[:, i].mean():3.0f} {c[:, i].max():3.0f}  car {c[:, i + 1].mean():3.0f} {c[:, i + 1].max():3.0f}"
                                               for label, i in (("still air", 0), ("wind", 2))), flush=True)
                continue
            if args.still:
                jobs = [jobs[min(len(jobs) - 1, int(t * RATE))] for t in args.still]
                images = [Image.frombytes("RGB", (W * 2, H * 2), b) for b in pool.map(draw_frame, jobs)]
                sheet = Image.new("RGB", (W * 2, H * 2 * len(images)))
                for i, image in enumerate(images):
                    sheet.paste(image, (0, i * H * 2))
                sheet.save(os.path.join(args.out_dir, f"motion_{name}.png"))
                continue
            out = os.path.join(args.out_dir, f"motion_{name}.mp4")
            ffmpeg = subprocess.Popen(["ffmpeg", "-y", "-loglevel", "error", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{W * 2}x{H * 2}", "-r", str(RATE), "-i", "-",
                                       "-c:v", "libx264", "-crf", "18", "-pix_fmt", "yuv420p", out], stdin=subprocess.PIPE)
            for frame in pool.map(draw_frame, jobs, chunksize=2):
                ffmpeg.stdin.write(frame)
            ffmpeg.stdin.close()
            ffmpeg.wait()
            print(out)


if __name__ == "__main__":
    main()
