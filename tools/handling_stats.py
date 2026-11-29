"""Summarize how a modded set of handling.meta files changes a base set, over all entries in both.

usage: handling_stats.py "<base glob>" "<modded glob>"

Prints the median modded/base ratio of common fields, and the most common flag and low-speed wheelspin values.
Example base and modded sets: DriveV's Uninstall/content/**/handling.meta and Install/content/**/handling.meta.
"""
import collections
import glob
import statistics
import sys
import xml.etree.ElementTree as ET

RATIO_FIELDS = (
    "fInitialDragCoeff", "fInitialDriveMaxFlatVel", "fInitialDriveForce", "fDriveInertia",
    "fTractionCurveMax", "fTractionCurveMin", "fTractionCurveLateral", "fTractionLossMult",
    "fLowSpeedTractionLossMult", "fBrakeForce", "fHandBrakeForce", "fSteeringLock",
    "fSuspensionForce", "fAntiRollBarForce", "fCollisionDamageMult",
)


def load(pattern):
    out = {}
    for path in glob.glob(pattern, recursive=True):
        for it in ET.parse(path).getroot().iter("Item"):
            if it.get("type") == "CHandlingData" and it.findtext("handlingName"):
                out[it.findtext("handlingName").strip().upper()] = it
    return out


def flatten(item):
    values = {}
    for child in item:
        if child.tag == "SubHandlingData":
            for sub in child:
                if sub.get("type") == "CCarHandlingData":
                    for g in sub:
                        values["CCar." + g.tag] = g.get("value") if g.get("value") is not None else (g.text or "").strip()
            continue
        v = child.get("value")
        if v is None and child.get("z") is not None:
            v = child.get("z")
        if v is None:
            v = (child.text or "").strip()
        values[child.tag] = v
    return values


def main():
    base, modded = load(sys.argv[1]), load(sys.argv[2])
    common = [n for n in base if n in modded]
    print("entries in both:", len(common))
    ratios = collections.defaultdict(list)
    counters = {k: collections.Counter() for k in ("strHandlingFlags", "CCar.strAdvancedFlags", "fLowSpeedTractionLossMult")}
    for name in common:
        a, b = flatten(base[name]), flatten(modded[name])
        for k in RATIO_FIELDS:
            try:
                x, y = float(a[k]), float(b[k])
            except (KeyError, ValueError):
                continue
            if x:
                ratios[k].append(y / x)
        for k, c in counters.items():
            c[b.get(k)] += 1
    for k in RATIO_FIELDS:
        v = ratios.get(k)
        if v:
            print(f"{k:28} median {statistics.median(v):.2f}  (min {min(v):.2f}, max {max(v):.2f}, n={len(v)})")
    for k, c in counters.items():
        print(f"{k} (most common in modded):", c.most_common(5))


if __name__ == "__main__":
    main()
