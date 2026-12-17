"""Install an add-on DLC pack to Legacy: copy dlc.rpf to mods/update/x64/dlcpacks/<name>/ and add it to dlclist.xml in mods/update/update.rpf.

usage: install_dlc.py <pack> [--name NAME] [--replace]

<pack> is a dlc.rpf, a folder with one dlc.rpf at any depth, or the name of a pack already in dlcpacks/.
--name     folder name in dlcpacks/. Default is nameHash from the pack's setup2.xml.
--replace  overwrite an installed dlc.rpf that differs.

The game folder is GameDir in GameDir.props. The game and OpenIV must be closed.
"""
import argparse
import filecmp
import os
import re
import shutil
import struct
import subprocess
import sys
import xml.etree.ElementTree as ET
import zlib
from pathlib import Path

import rpf

BLOCK = 512
DIR_MARK = 0x7FFFFF00
DLCLIST = "common/data/dlclist.xml"


def game_dir():
    props = Path(__file__).resolve().parent.parent / "GameDir.props"
    if not props.is_file():
        sys.exit(f"{props} not found; create it from GameDir.props.example")
    return Path(ET.parse(props).getroot().findtext(".//GameDir").strip())


def check_closed():
    tasks = subprocess.run(["tasklist", "/fo", "csv", "/nh"], capture_output=True, text=True, check=True).stdout.lower()
    running = [exe for exe in ("GTA5.exe", "OpenIV.exe") if f'"{exe.lower()}"' in tasks]
    if running:
        sys.exit(f"close {' and '.join(running)} first")


def find_pack(arg, dlcpacks):
    path = Path(arg)
    if not path.exists() and re.fullmatch(r"\w+", arg):
        path = dlcpacks / arg
    if path.is_file():
        return path
    found = sorted(path.rglob("dlc.rpf"))
    if len(found) != 1:
        sys.exit("\n  ".join([f"{path}: {len(found)} dlc.rpf files found, 1 expected", *map(str, found)]))
    return found[0]


def pack_name(pack):
    try:
        for full, _, content in rpf.read_archive(pack.read_bytes()):
            if full.lower() == "setup2.xml" and content:
                name = re.search(rb"<nameHash>\s*(\w+)\s*</nameHash>", content)
                if name:
                    return name[1].decode()
    except ValueError as e:
        sys.exit(f"{pack}: {e}; pass --name")
    sys.exit(f"{pack}: no nameHash in setup2.xml; pass --name")


def copy_pack(pack, dest, replace):
    if dest.exists():
        if dest.samefile(pack) or filecmp.cmp(pack, dest, shallow=False):
            print(f"already in place: {dest}")
            return
        if not replace:
            sys.exit(f"{dest} exists and differs; pass --replace to overwrite it")
    dest.parent.mkdir(parents=True, exist_ok=True)
    part = dest.with_name("dlc.rpf.part")
    shutil.copyfile(pack, part)
    os.replace(part, dest)
    print(f"copied: {dest}")


def find_entry(f, path):
    """Return (position, raw bytes) of a file's 16-byte table entry."""
    f.seek(0)
    magic, count, names_len, enc = struct.unpack("<IIII", f.read(16))
    if magic != rpf.MAGIC:
        sys.exit(f"{f.name}: not RPF7")
    if enc not in (rpf.ENC_OPEN, rpf.ENC_NONE):
        sys.exit(f"{f.name}: encrypted; save any change to it in OpenIV to decrypt")
    toc = f.read(count * 16)
    names = f.read(names_len)

    def name_at(i):
        off = struct.unpack_from("<H", toc, i * 16)[0]
        return names[off:names.index(b"\0", off)].decode("utf-8", "replace").lower()

    idx = 0
    for part in path.split("/"):
        _, mark, first, children = struct.unpack_from("<IIII", toc, idx * 16)
        if mark != DIR_MARK:
            sys.exit(f"{f.name}: {path} not found")
        idx = next((i for i in range(first, first + children) if name_at(i) == part), None)
        if idx is None:
            sys.exit(f"{f.name}: {path} not found")
    return 16 + idx * 16, toc[idx * 16:(idx + 1) * 16]


def read_entry(f, raw):
    q, size, enc = struct.unpack("<QII", raw)
    if enc or q >> 63:
        sys.exit(f"{f.name}: {DLCLIST} is encrypted or a resource")
    packed = (q >> 16) & 0xFFFFFF
    f.seek(((q >> 40) & 0x7FFFFF) * BLOCK)
    data = f.read(packed or size)
    return zlib.decompress(data, -15) if packed else data


def write_entry(f, pos, raw, content):
    """Append new content to the archive, then point the table entry to it."""
    deflate = zlib.compressobj(9, zlib.DEFLATED, -15)
    packed = deflate.compress(content) + deflate.flush()
    block = -(-f.seek(0, os.SEEK_END) // BLOCK)
    if block > 0x7FFFFF:
        sys.exit(f"{f.name}: over 4 GB; rebuild it in OpenIV")
    f.seek(block * BLOCK)
    f.write(packed + bytes(-len(packed) % BLOCK))
    f.flush()
    os.fsync(f.fileno())

    name_off = struct.unpack_from("<H", raw)[0]
    new = struct.pack("<QII", name_off | len(packed) << 16 | block << 40, len(content), 0)
    if read_entry(f, new) != content:
        sys.exit(f"{f.name}: written data doesn't read back; {DLCLIST} is unchanged")
    f.seek(pos)
    f.write(new)
    f.flush()
    os.fsync(f.fileno())


def add_to_list(content, name):
    """Return dlclist.xml with the pack added last, or None if it's listed."""
    active = re.sub(rb"<!--.*?-->", b"", content, flags=re.S)
    if re.search(rb"dlcpacks:[/\\]+" + name.encode() + rb"[/\\]*\s*<", active, re.I):
        return None
    end = re.search(rb"[ \t]*</Paths>", content)
    if not end:
        sys.exit(f"{DLCLIST}: no </Paths>")
    eol = b"\r\n" if b"\r\n" in content else b"\n"
    item = b"\t\t<Item>dlcpacks:/" + name.encode() + b"/</Item>" + eol
    new = content[:end.start()] + item + content[end.start():]
    ET.fromstring(new)
    return new


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("pack")
    ap.add_argument("--name")
    ap.add_argument("--replace", action="store_true")
    args = ap.parse_args()

    update = game_dir() / "mods" / "update"
    archive = update / "update.rpf"
    dlcpacks = update / "x64" / "dlcpacks"
    if not archive.is_file():
        sys.exit(f"{archive} not found; copy update.rpf to the mods folder in OpenIV")
    check_closed()

    pack = find_pack(args.pack, dlcpacks)
    name = args.name or pack_name(pack)
    if not re.fullmatch(r"[A-Za-z0-9_]+", name):
        sys.exit(f"invalid pack name: {name}")

    with open(archive, "r+b") as f:
        pos, raw = find_entry(f, DLCLIST)
        new = add_to_list(read_entry(f, raw), name)
        copy_pack(pack, dlcpacks / name / "dlc.rpf", args.replace)
        if new is None:
            print(f"already in dlclist.xml: {name}")
        else:
            write_entry(f, pos, raw, new)
            print(f"added to dlclist.xml: {name}")


if __name__ == "__main__":
    main()
