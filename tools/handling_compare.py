"""Compare handling.meta entries side by side; differing rows are marked with <--.

usage: handling_compare.py <handling.meta>::<handlingName> [<handling.meta>::<handlingName> ...]

From Git Bash, pass Windows paths (cygpath -w): MSYS does not convert arguments with a :: suffix.
"""
import sys
import xml.etree.ElementTree as ET


def load(path):
    out = {}
    for it in ET.parse(path).getroot().iter("Item"):
        if it.get("type") != "CHandlingData":
            continue
        name = it.findtext("handlingName")
        if name:
            out[name.strip().upper()] = it
    return out


def flatten(item):
    values = {}

    def walk(elem, prefix):
        for child in elem:
            if child.tag == "SubHandlingData":
                for sub in child:
                    walk(sub, f"{sub.get('type')}.")
                continue
            if child.tag == "Item":
                continue
            v = child.get("value")
            if v is None and child.get("x") is not None:
                v = f"{child.get('x')},{child.get('y')},{child.get('z')}"
            if v is None:
                v = (child.text or "").strip()
            values[prefix + child.tag] = v

    walk(item, "")
    return values


def main():
    cols = []
    for arg in sys.argv[1:]:
        path, name = arg.rsplit("::", 1)
        entries = load(path)
        cols.append(flatten(entries[name.upper()]) if name.upper() in entries else None)
    keys = list(dict.fromkeys(k for c in cols if c for k in c))
    for k in keys:
        vals = [(c.get(k, "-") if c else "N/A") for c in cols]
        mark = "" if len(set(vals)) == 1 else "  <--"
        print(f"{k:45} " + " | ".join(f"{v:>14}" for v in vals) + mark)


if __name__ == "__main__":
    main()
