"""Table of key handling values for vehicle models, found through vehicles.meta handlingId.

usage: handling_survey.py <content dir> <modelName> [<modelName> ...]

Reads every vehicles.meta and handling.meta under <content dir>, for example DriveV's Install/content
or a folder extracted with rpf.py.
"""
import glob
import os
import sys
import xml.etree.ElementTree as ET

COLUMNS = (
    ("mass", "fMass"), ("drvFront", "fDriveBiasFront"), ("gears", "nInitialDriveGears"),
    ("force", "fInitialDriveForce"), ("maxVel", "fInitialDriveMaxFlatVel"),
    ("tcMax", "fTractionCurveMax"), ("tcMin", "fTractionCurveMin"), ("lat", "fTractionCurveLateral"),
)


def main():
    root, wanted = sys.argv[1], sys.argv[2:]
    handlings, models = {}, {}
    for path in glob.glob(os.path.join(root, "**", "handling.meta"), recursive=True):
        for it in ET.parse(path).getroot().iter("Item"):
            if it.get("type") == "CHandlingData" and it.findtext("handlingName"):
                handlings[it.findtext("handlingName").strip().upper()] = it
    for path in glob.glob(os.path.join(root, "**", "vehicles.meta"), recursive=True):
        pack = os.path.basename(os.path.dirname(path))
        for it in ET.parse(path).getroot().iter("Item"):
            m = it.findtext("modelName")
            if m:
                models[m.strip().lower()] = (pack, (it.findtext("handlingId") or "").strip().upper(),
                                             (it.findtext("vehicleClass") or "").strip().replace("VC_", ""))
    print(f"{'model':12} {'pack':14} {'class':14} " + " ".join(f"{c:>8}" for c, _ in COLUMNS))
    for m in wanted:
        if m.lower() not in models:
            print(f"{m:12} not in any vehicles.meta")
            continue
        pack, hid, cls = models[m.lower()]
        it = handlings.get(hid)
        if it is None:
            print(f"{m:12} {pack:14} {cls:14} handling {hid} not found")
            continue
        vals = []
        for _, tag in COLUMNS:
            e = it.find(tag)
            vals.append((e.get("value") if e is not None else "-")[:8])
        print(f"{m:12} {pack:14} {cls:14} " + " ".join(f"{v:>8}" for v in vals))


if __name__ == "__main__":
    main()
