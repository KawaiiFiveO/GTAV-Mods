"""Compare vehicles.meta entries; with two or more entries, only differing fields are shown.

usage: vehicles_compare.py <vehicles.meta>::<modelName> [<vehicles.meta>::<modelName> ...]

From Git Bash, pass Windows paths (cygpath -w): MSYS does not convert arguments with a :: suffix.
"""
import sys
import xml.etree.ElementTree as ET


def find(path, model):
    for it in ET.parse(path).getroot().iter("Item"):
        if (it.findtext("modelName") or "").strip().lower() == model.lower():
            return it
    return None


def flatten(item):
    values = {}
    for child in item:
        v = child.get("value")
        if v is None and child.get("x") is not None:
            v = f"{child.get('x')},{child.get('y')},{child.get('z')}"
        if v is None:
            text = " ".join((child.text or "").split())
            v = text or ("[" + ",".join((g.text or g.tag).strip() for g in child) + "]" if len(child) else "")
        values[child.tag] = v
    return values


def main():
    cols = []
    for arg in sys.argv[1:]:
        path, model = arg.rsplit("::", 1)
        item = find(path, model)
        cols.append(flatten(item) if item is not None else {})
    keys = list(dict.fromkeys(k for c in cols for k in c))
    for k in keys:
        vals = [str(c.get(k, "-")) for c in cols]
        if len(cols) > 1 and len(set(vals)) == 1:
            continue
        print(f"{k:30} " + " | ".join(v[:70] for v in vals))


if __name__ == "__main__":
    main()
