"""Writes a visualsettings.dat from the game's vanilla file, with brake lights brighter, and optionally no motion blur.

usage: build_visualsettings.py <vanilla visualsettings.dat> <output visualsettings.dat> [taillight scale] [brake light scale]
           [--no-motion-blur]

Scales the emissive of lit taillights, and of lit brake and middle brake lights, by day and at night; every other line
keeps its vanilla value and layout. Default scales are 1 and 6. A lamp that is both taillight and brake light goes from
the taillight's emissive to the brake light's when braking.

With --no-motion-blur, the game's default motion blur is off, with strength 0: 2 lines on Legacy, 6 on Enhanced.

The vanilla file is common/data/visualsettings.dat in mods/update/update.rpf:

    python tools/rpf.py extract "<game>/mods/update/update.rpf" <out_dir> common/data/visualsettings.dat

In an update.rpf where it's encrypted, export it with an RPF editor. Each edition has its own, packaged into the release
from visualsettings.dat next to this script for Legacy, and enhanced/visualsettings.dat; and those with no motion blur from
no-motion-blur/, with the same two places in it.
"""
import re
import sys

KEY = re.compile(rb"^(car\.(taillight|brakelight|middlebrakelight)\.(?:day|night)\.emissive\.on)([ \t]+)([0-9.]+)", re.M)
BLUR = re.compile(rb"^(defaultmotionblur\.(?:new\.|fpv\.)?(enabled|strength)[ \t]+)[0-9.]+", re.M)


def main():
    args = [a for a in sys.argv[1:] if a != "--no-motion-blur"]
    src, dst = args[0], args[1]
    tail = float(args[2]) if len(args) > 2 else 1.0
    brake = float(args[3]) if len(args) > 3 else 6.0
    scales = {b"taillight": tail, b"brakelight": brake, b"middlebrakelight": brake}
    data = open(src, "rb").read()
    changed = []

    def scale(match):
        new = f"{float(match.group(4)) * scales[match.group(2)]:.2f}"
        changed.append(f"{match.group(1).decode()} {match.group(4).decode()} -> {new}")
        return match.group(1) + match.group(3) + new.encode()

    out = KEY.sub(scale, data)
    if len(changed) != 6:
        sys.exit(f"expected 6 emissive lines, found {len(changed)}")
    if "--no-motion-blur" in sys.argv:
        out, lines = BLUR.subn(lambda m: m.group(1) + (b"0" if m.group(2) == b"enabled" else b"0.0"), out)
        if lines not in (2, 6):
            sys.exit(f"expected 2 or 6 motion blur lines, found {lines}")
        changed.append(f"{lines} motion blur lines off")
    open(dst, "wb").write(out)
    print("\n".join(changed))


if __name__ == "__main__":
    main()
