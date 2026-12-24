"""Minimal RPF7 reader and writer (OPEN/unencrypted archives only).

usage: rpf.py list <archive>
       rpf.py extract <archive> <out_dir> [substring-filter ...]
       rpf.py pack <folder> <archive>
Nested .rpf archives are descended into automatically. Extract skips files whose path leads out of out_dir. Pack stores
plain files only, no resources such as .ytd.
"""
import os
import struct
import sys
import zlib

MAGIC = 0x52504637
ENC_OPEN = 0x4E45504F
ENC_NONE = 0
DIR_MARK = 0x7FFFFF00
BLOCK = 512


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
        if w1 == DIR_MARK:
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


def pack(files):
    """An archive's bytes from {path: content}, with paths in / form; compressed, names in order as the game's."""
    root = {}
    for path, content in files.items():
        *folders, name = path.lower().split("/")
        if content[:4] == b"RSC7":
            raise ValueError(f"{path}: a resource; only plain files are supported")
        node = root
        for folder in folders:
            node = node.setdefault(folder, {})
        node[name] = content

    # A folder's entries are in one run, so the table is filled a folder at a time.
    entries, queue = [("", root)], [0]
    first = {}
    while queue:
        at = queue.pop(0)
        first[at] = len(entries)
        for name, node in sorted(entries[at][1].items()):
            if isinstance(node, dict):
                queue.append(len(entries))
            entries.append((name, node))

    names, offsets = b"", []
    for name, _ in entries:
        offsets.append(len(names))
        names += name.encode() + b"\0"
    names += bytes(-len(names) % 16)
    if len(names) > 0xFFFF:
        raise ValueError("too many names")

    block = -(-(16 + len(entries) * 16 + len(names)) // BLOCK)
    toc, body = b"", b""
    for i, (name, node) in enumerate(entries):
        if isinstance(node, dict):
            toc += struct.pack("<IIII", offsets[i], DIR_MARK, first[i], len(node))
            continue
        deflate = zlib.compressobj(9, zlib.DEFLATED, -15)
        packed = deflate.compress(node) + deflate.flush()
        toc += struct.pack("<QII", offsets[i] | len(packed) << 16 | (block + len(body) // BLOCK) << 40, len(node), 0)
        body += packed + bytes(-len(packed) % BLOCK)
    head = struct.pack("<IIII", MAGIC, len(entries), len(names), ENC_OPEN) + toc + names
    archive = head + bytes(block * BLOCK - len(head)) + body

    if {full: content for full, _, content in read_archive(archive)} != {p.lower(): c for p, c in files.items()}:
        raise ValueError("packed files don't read back the same")
    return archive


def read_folder(folder):
    files = {}
    for parent, _, names in os.walk(folder):
        for name in names:
            path = os.path.join(parent, name)
            files[os.path.relpath(path, folder).replace(os.sep, "/")] = open(path, "rb").read()
    return files


def destination(out_dir, full):
    """Where an archive's file goes in out_dir; None when a name in its path, such as .., leads elsewhere."""
    parts = full.split("/")
    if any(p in ("", ".", "..") or any(c in p for c in "\\:\0") for p in parts):
        return None
    return os.path.join(out_dir, *parts)


def main():
    cmd, path = sys.argv[1], sys.argv[2]
    if cmd == "pack":
        archive = pack(read_folder(path))
        open(sys.argv[3], "wb").write(archive)
        print(f"{sys.argv[3]}: {len(archive)} bytes")
        return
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
            dest = destination(out_dir, full)
            if dest is None:
                print("skipped, not a path in out_dir:", ascii(full), file=sys.stderr)
                continue
            os.makedirs(os.path.dirname(dest), exist_ok=True)
            open(dest, "wb").write(content)
            print("extracted", full)


if __name__ == "__main__":
    main()
