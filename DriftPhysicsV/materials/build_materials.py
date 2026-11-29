"""Writes DriftPhysics' materials.dat from the game's vanilla file.

usage: build_materials.py <vanilla materials.dat> <output materials.dat>

Road surfaces get tire grip 1.00 and wet grip -0.05; every other field and row keeps its vanilla value and layout.
The vanilla file is common/data/materials/materials.dat in mods/update/update.rpf:

    python tools/rpf.py extract "<game>/mods/update/update.rpf" <out_dir> materials/materials.dat
"""
import re
import sys

# Column indexes of TYRE_GRIP and WET_GRIP in a material row, split on whitespace.
TYRE_GRIP, WET_GRIP = 9, 10

ROAD_GRIP, ROAD_WET_GRIP = 1.00, -0.05

ROADS = {
    "CONCRETE", "CONCRETE_DUSTY", "CONCRETE_PAVEMENT", "CONCRETE_POTHOLE",
    "TARMAC", "TARMAC_PAINTED", "TARMAC_POTHOLE",
    "BREEZE_BLOCK", "PAVING_SLAB",
    "STONE", "BRICK", "BRICK_PAVEMENT", "SANDSTONE_SOLID", "SANDSTONE_BRITTLE", "COBBLESTONE",
    "RUMBLE_STRIP", "METAL_SOLID_ROAD_SURFACE",
}


def set_field(line, tokens, index, value):
    """Replaces one field in place, keeping its decimals and the line's spacing."""
    match = tokens[index]
    old = match.group()
    decimals = len(old.split(".")[1]) if "." in old else 2
    new = f"{value:.{decimals}f}"
    return line[:match.start()] + new + line[match.end():], old, new


def main():
    src, dst = sys.argv[1], sys.argv[2]
    lines = open(src, encoding="latin-1", newline="").read().splitlines(keepends=True)
    found = set()
    out = []
    for line in lines:
        if line.lstrip().startswith("#") or not line.strip():
            out.append(line)
            continue
        tokens = list(re.finditer(r"\S+", line))
        name = tokens[0].group() if tokens else ""
        if name not in ROADS:
            out.append(line)
            continue
        found.add(name)
        # Replace the later field first, so the earlier field's offsets stay valid.
        line, old_wet, new_wet = set_field(line, tokens, WET_GRIP, ROAD_WET_GRIP)
        line, old_grip, new_grip = set_field(line, tokens, TYRE_GRIP, ROAD_GRIP)
        out.append(line)
        print(f"{name:26} grip {old_grip} -> {new_grip}  wet {old_wet} -> {new_wet}")
    missing = ROADS - found
    if missing:
        sys.exit("not found in the vanilla file: " + ", ".join(sorted(missing)))
    open(dst, "w", encoding="latin-1", newline="").write("".join(out))


if __name__ == "__main__":
    main()
