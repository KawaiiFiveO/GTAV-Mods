"""Minimal read-only RPF7 reader (OPEN/unencrypted archives only).

usage: rpf.py list <archive>
       rpf.py extract <archive> <out_dir> [substring-filter ...]
Nested .rpf archives are descended into automatically.
"""
import os
import struct
import sys
import zlib

MAGIC = 0x52504637
ENC_OPEN = 0x4E45504F
ENC_NONE = 0


def read_archive(data, base=0, prefix=""):
    magic, count, names_len, enc = struct.unpack_from("<IIII", data, base)
    if magic != MAGIC:
        raise ValueError(f"{prefix or 'archive'}: not RPF7")
    if enc not in (ENC_OPEN, ENC_NONE):
        raise ValueError(f"{prefix or 'archive'}: encrypted (0x{enc:08X}); only OPEN archives are supported")
    toc = data[base + 16: base + 16 + count * 16]
    names = data[base + 16 + count * 16: base + 16 + count * 16 + names_len]

    def name_at(off):
        end = names.index(b"\0", off)
        return names[off:end].decode("utf-8", "replace")

    entries = []
    for i in range(count):
        raw = toc[i * 16:(i + 1) * 16]
        w0, w1, w2, w3 = struct.unpack("<IIII", raw)
        if w1 == 0x7FFFFF00:
            entries.append(("dir", name_at(w0), w2, w3))
        else:
            q = struct.unpack_from("<Q", raw)[0]
            name_off = q & 0xFFFF
            size = (q >> 16) & 0xFFFFFF
            offset = (q >> 40) & 0x7FFFFF
            is_res = (q >> 63) & 1
            entries.append(("res" if is_res else "bin", name_at(name_off), offset * 512, size, w2, w3))

    out = []

    def walk(idx, path):
        e = entries[idx]
        if e[0] == "dir":
            for j in range(e[2], e[2] + e[3]):
                walk(j, path + entries[j][1] + ("/" if entries[j][0] == "dir" else ""))
            return
        kind, name, off, size, w2, w3 = e
        full = prefix + path
        if kind == "bin":
            if w3 not in (0,):
                out.append((full, "encrypted", None))
                return
            if name.lower().endswith(".rpf"):
                try:
                    out.extend(read_archive(data, base + off, full + "/"))
                except ValueError:
                    out.append((full, "encrypted", None))
                return
            raw = data[base + off: base + off + (size or w2)]
            content = zlib.decompress(raw, -15) if size else raw
            out.append((full, "bin", content))
        else:
            # Resources: stored as-is (size field may be 0xFFFFFF for large ones).
            out.append((full, "res", None))

    walk(0, "")
    return out


def main():
    cmd, path = sys.argv[1], sys.argv[2]
    data = open(path, "rb").read()
    items = read_archive(data)
    if cmd == "list":
        for full, kind, content in items:
            print(f"{kind:9} {len(content) if content is not None else '':>9} {full}")
    elif cmd == "extract":
        out_dir, filters = sys.argv[3], [f.lower() for f in sys.argv[4:]]
        for full, kind, content in items:
            if content is None or (filters and not any(f in full.lower() for f in filters)):
                continue
            dest = os.path.join(out_dir, *full.split("/"))
            os.makedirs(os.path.dirname(dest), exist_ok=True)
            open(dest, "wb").write(content)
            print("extracted", full)


if __name__ == "__main__":
    main()
