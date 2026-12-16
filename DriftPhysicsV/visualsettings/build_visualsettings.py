"""Writes a visualsettings.dat from the game's vanilla file, with brake lights brighter.

usage: build_visualsettings.py <vanilla visualsettings.dat> <output visualsettings.dat> [taillight scale] [brake light scale]

Scales the emissive of lit taillights, and of lit brake and middle brake lights, by day and at night; every other line
keeps its vanilla value and layout. Default scales are 1 and 6. A lamp that is both taillight and brake light goes from
the taillight's emissive to the brake light's when braking.

The vanilla file is common/data/visualsettings.dat in mods/update/update.rpf:

    python tools/rpf.py extract "<game>/mods/update/update.rpf" <out_dir> common/data/visualsettings.dat

In an update.rpf where it's encrypted, export it with an RPF editor. Each edition has its own, packaged into the release
from visualsettings.dat next to this script for Legacy, and enhanced/visualsettings.dat.
"""
import re
import sys

KEY = re.compile(rb"^(car\.(taillight|brakelight|middlebrakelight)\.(?:day|night)\.emissive\.on)([ \t]+)([0-9.]+)", re.M)


def main():
    src, dst = sys.argv[1], sys.argv[2]
    tail = float(sys.argv[3]) if len(sys.argv) > 3 else 1.0
    brake = float(sys.argv[4]) if len(sys.argv) > 4 else 6.0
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
    open(dst, "wb").write(out)
    print("\n".join(changed))


if __name__ == "__main__":
    main()
