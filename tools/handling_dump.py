"""Match a DriftPhysics handling dump against its handling.meta entry, to map CHandlingData memory.

usage: handling_dump.py <dump.txt> <handling.meta>[::<handlingName>]

The handling name defaults to the dump's. For each handling.meta field, prints where the value is in
memory (main block, or a SubHandlingData block such as CCarHandlingData) and how it is stored: as is,
or converted, for example degrees to radians. Then lists the nonzero words no field explains, which are
fields the game derives from others. Then compares ScriptHookVDotNet's values with handling.meta.

From Git Bash, pass Windows paths (cygpath -w): MSYS does not convert arguments with a :: suffix.
"""
import math
import re
import struct
import sys
import xml.etree.ElementTree as ET

# Conversions the game may apply when it loads a value; v is the handling.meta value.
TRANSFORMS = (
    ("as is", lambda v: v),
    ("deg to rad", lambda v: math.radians(v)),
    ("km/h to m/s", lambda v: v / 3.6),
    ("x1.2 km/h to m/s", lambda v: v * 1.2 / 3.6),
    ("x2", lambda v: v * 2),
    ("2(1-v)", lambda v: 2 * (1 - v)),
    ("1-v", lambda v: 1 - v),
    ("1/v", lambda v: 1 / v),
    ("1/rad", lambda v: 1 / math.radians(v)),
    ("x0.0001", lambda v: v * 0.0001),
    ("x10", lambda v: v * 10),
    ("/10", lambda v: v / 10),
)

# ScriptHookVDotNet HandlingData property -> handling.meta field.
API_FIELDS = {
    "Mass": "fMass", "InitialDragCoefficient": "fInitialDragCoeff", "DownForceModifier": "fDownforceModifier",
    "PercentSubmerged": "fPercentSubmerged", "CenterOfMassOffset": "vecCentreOfMassOffset",
    "InertiaMultiplier": "vecInertiaMultiplier", "DriveBiasFront": "fDriveBiasFront",
    "InitialDriveGears": "nInitialDriveGears", "InitialDriveForce": "fInitialDriveForce",
    "DriveInertia": "fDriveInertia", "ClutchChangeRateScaleUpShift": "fClutchChangeRateScaleUpShift",
    "ClutchChangeRateScaleDownShift": "fClutchChangeRateScaleDownShift",
    "InitialDriveMaxFlatVelocity": "fInitialDriveMaxFlatVel", "BrakeForce": "fBrakeForce",
    "BrakeBiasFront": "fBrakeBiasFront", "HandBrakeForce": "fHandBrakeForce", "SteeringLock": "fSteeringLock",
    "TractionCurveMax": "fTractionCurveMax", "TractionCurveMin": "fTractionCurveMin",
    "TractionCurveLateral": "fTractionCurveLateral", "TractionSpringDeltaMax": "fTractionSpringDeltaMax",
    "LowSpeedTractionLossMultiplier": "fLowSpeedTractionLossMult", "CamberStiffness": "fCamberStiffnesss",
    "TractionBiasFront": "fTractionBiasFront", "TractionLossMultiplier": "fTractionLossMult",
    "SuspensionForce": "fSuspensionForce", "SuspensionCompressionDamping": "fSuspensionCompDamp",
    "SuspensionReboundDamping": "fSuspensionReboundDamp", "SuspensionUpperLimit": "fSuspensionUpperLimit",
    "SuspensionLowerLimit": "fSuspensionLowerLimit", "SuspensionRaise": "fSuspensionRaise",
    "SuspensionBiasFront": "fSuspensionBiasFront", "AntiRollBarForce": "fAntiRollBarForce",
    "AntiRollBarBiasFront": "fAntiRollBarBiasFront", "RollCenterHeightFront": "fRollCentreHeightFront",
    "RollCenterHeightRear": "fRollCentreHeightRear", "CollisionDamageMultiplier": "fCollisionDamageMult",
    "WeaponDamageMultiplier": "fWeaponDamageMult", "DeformationDamageMultiplier": "fDeformationDamageMult",
    "EngineDamageMultiplier": "fEngineDamageMult", "PetrolTankVolume": "fPetrolTankVolume",
    "OilVolume": "fOilVolume", "SeatOffsetDistanceX": "fSeatOffsetDistX",
    "SeatOffsetDistanceY": "fSeatOffsetDistY", "SeatOffsetDistanceZ": "fSeatOffsetDistZ",
    "MonetaryValue": "nMonetaryValue", "PopUpLightRotation": "fPopUpLightRotation",
}


def parse_dump(path):
    header, api, blocks = {}, {}, {}
    section, block = None, None
    for line in open(path, encoding="utf-8"):
        line = line.rstrip("\n")
        if not line or line.startswith("#"):
            continue
        m = re.match(r"\[block (\w+)(.*)\]", line)
        if m:
            section, block = "block", m.group(1)
            attrs = dict(re.findall(r"(\w+)=(\S+)", m.group(2)))
            blocks[block] = {"attrs": attrs, "bytes": bytearray(), "known": []}
            continue
        if line == "[api]":
            section = "api"
            continue
        if section == "block":
            off, _, hexes = line.partition(":")
            for h in hexes.split():
                blocks[block]["known"].append(h != "??")
                blocks[block]["bytes"].append(0 if h == "??" else int(h, 16))
        elif "=" in line:
            k, _, v = line.partition("=")
            (api if section == "api" else header)[k.strip()] = v.strip()
    return header, api, blocks


def load_meta(path, name):
    for it in ET.parse(path).getroot().iter("Item"):
        if it.get("type") == "CHandlingData" and (it.findtext("handlingName") or "").strip().upper() == name.upper():
            return it
    raise SystemExit(f"{name} not found in {path}")


def meta_fields(item):
    """(field, kind, value) for each handling.meta value; kind is float, int, hex or vec."""
    out = []

    def walk(elem, prefix):
        for child in elem:
            if child.tag == "SubHandlingData":
                for sub in child:
                    if sub.get("type") not in (None, "NULL"):
                        walk(sub, sub.get("type") + ".")
                continue
            if child.tag == "Item" or len(child):
                continue
            name = prefix + child.tag
            if child.get("x") is not None:
                out.append((name, "vec", tuple(float(child.get(a)) for a in "xyz")))
            elif child.get("value") is not None:
                v = child.get("value")
                out.append((name, "int" if child.tag.startswith("n") else "float", int(v) if child.tag.startswith("n") else float(v)))
            elif child.tag.startswith("str") and (child.text or "").strip():
                text = child.text.strip()
                if re.fullmatch(r"[0-9A-Fa-f]{1,8}", text):
                    out.append((name, "hex", int(text, 16)))

    walk(item, "")
    return out


def words(block):
    data, known = block["bytes"], block["known"]
    for off in range(0, len(data) - 3, 4):
        if all(known[off:off + 4]):
            yield off, struct.unpack_from("<f", data, off)[0], struct.unpack_from("<I", data, off)[0]


def close(a, b):
    return math.isfinite(a) and abs(a - b) <= 1e-5 * abs(b)


def find(blocks, field, kind, value, transforms, taken):
    """List of (block, offset, transform) where value is stored, skipping offsets in taken.

    CHandlingData fields are searched in the main block, sub-handling fields (Type.name) in sub blocks."""
    hits = []
    sub_field = "." in field
    for bname, block in blocks.items():
        if (bname != "main") != sub_field:
            continue
        ws = [(off, f, u) for off, f, u in words(block) if off not in taken[bname]]
        if kind in ("int", "hex"):
            hits += [(bname, off, "as is") for off, _, u in ws if u == (value & 0xFFFFFFFF)]
            continue
        if kind == "vec":
            floats = {off: f for off, f, _ in ws}
            for off in floats:
                if all(close(floats.get(off + 4 * i, math.nan), value[i]) for i in range(3)):
                    hits.append((bname, off, "as is"))
            continue
        for label, fn in transforms:
            try:
                target = fn(value)
            except ZeroDivisionError:
                continue
            if target != 0:
                hits += [(bname, off, label) for off, f, _ in ws if close(f, target)]
    return hits


def main():
    dump, meta = sys.argv[1], sys.argv[2]
    header, api, blocks = parse_dump(dump)
    if "::" in meta:
        meta, name = meta.rsplit("::", 1)
    else:
        name = header.get("handling", "")
    item = load_meta(meta, name)
    fields = meta_fields(item)

    print(f"{header.get('handling')} from {header.get('model')}, game {header.get('game_version')}")
    stated = int(header.get("handling_hash", "0x0").split()[0], 16)
    expected = joaat(name)
    print(f"name hash {stated:08X}, joaat('{name}') {expected:08X}: {'match' if stated == expected else 'MISMATCH'}")
    for bname, block in blocks.items():
        print(f"block {bname}: {' '.join(f'{k}={v}' for k, v in block['attrs'].items())}")
    print()

    # Pass 1 finds values stored as is. Pass 2 tries conversions on the floats still missing, away from
    # pass 1's offsets, so a converted value can't claim a slot that holds another field.
    explained = {b: set() for b in blocks}
    found = {}
    for first, transforms in ((True, TRANSFORMS[:1]), (False, TRANSFORMS[1:])):
        for field, kind, value in fields:
            zero = (kind == "vec" and not any(value)) or (kind != "vec" and value == 0)
            if zero or found.get(field) or (not first and kind != "float"):
                continue
            hits = find(blocks, field, kind, value, transforms, explained)
            found[field] = hits
            if 0 < len(hits) <= 4:
                for b, off, _ in hits:
                    explained[b].update(range(off, off + (12 if kind == "vec" else 4), 4))

    print(f"{'field':48} {'meta value':>16}  location")
    for field, kind, value in fields:
        shown = f"{value:X}" if kind == "hex" else (",".join(f"{x:g}" for x in value) if kind == "vec" else f"{value:g}")
        hits = found.get(field)
        if hits is None:
            where = "(zero, not searched)"
        elif not hits:
            where = "NOT FOUND"
        elif len(hits) > 4:
            where = f"{len(hits)} places, ambiguous" + ("" if hits[0][2] == "as is" else f" ({hits[0][2]})")
        else:
            where = ", ".join(f"{b}+0x{off:X}" + ("" if t == "as is" else f" ({t})") for b, off, t in hits)
        print(f"{field:48} {shown:>16}  {where}")

    print("\nNonzero words no field explains (derived fields, pointers, padding):")
    for bname, block in blocks.items():
        data = block["bytes"]
        for off, f, u in words(block):
            if u == 0 or off in explained[bname] or (bname == "main" and off < 0x10) or (bname != "main" and off < 8):
                continue
            plausible = math.isfinite(f) and 1e-6 < abs(f) < 1e7
            origins = derivations(fields, f) if plausible else []
            print(f"  {bname}+0x{off:03X}  0x{u:08X}  " + (f"{f:<12.6g}" if plausible else "")
                  + (" maybe " + ", ".join(origins[:3]) + (" ..." if len(origins) > 3 else "") if origins else ""))

    if api:
        meta_values = {f: v for f, _, v in fields}
        print(f"\n{'ScriptHookVDotNet property':34} {'API value':>22} {'meta value':>22}")
        for prop, value in api.items():
            mv = meta_values.get(API_FIELDS.get(prop, ""), "")
            if isinstance(mv, tuple):
                mv = ",".join(f"{x:g}" for x in mv)
            print(f"{prop:34} {value:>22} {str(mv):>22}")


def derivations(fields, f):
    """Fields and conversions that give the float f."""
    out = []
    for field, kind, value in fields:
        if kind != "float" or value == 0:
            continue
        for label, fn in TRANSFORMS:
            try:
                target = fn(value)
            except ZeroDivisionError:
                continue
            if target != 0 and close(f, target):
                out.append(field if label == "as is" else f"{field} {label}")
    return out


def joaat(text):
    h = 0
    for c in text.lower().encode():
        h = (h + c) & 0xFFFFFFFF
        h = (h + (h << 10)) & 0xFFFFFFFF
        h ^= h >> 6
    h = (h + (h << 3)) & 0xFFFFFFFF
    h ^= h >> 11
    return (h + (h << 15)) & 0xFFFFFFFF


if __name__ == "__main__":
    main()
