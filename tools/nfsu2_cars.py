"""Print NFSU2 per-car physics values from GLOBAL/GLOBALB.BUN (PC v1.2).

usage: nfsu2_cars.py <GLOBALB.BUN> [+0xOFFSET ...]

Reads CarTypeInfo (chunk 0x00034600: 8 bytes of padding, then 0x890-byte records). Each record's
physics block starts at +0x110; offsets given are physics-block offsets, as in references/nfsu2-physics.md.
Default columns: rear drive fraction (+0x1C0), stability base (+0x280), stability collision strength (+0x284).
"""
import struct
import sys

CHUNK_ID = 0x00034600
RECORD = 0x890
PHYSICS = 0x110


def find_chunk(data, chunk_id):
    off = 0
    while off + 8 <= len(data):
        cid, size = struct.unpack_from("<II", data, off)
        if cid == chunk_id:
            return off + 8, size
        off += 8 + size
    raise SystemExit(f"chunk 0x{chunk_id:08X} not found")


def main():
    data = open(sys.argv[1], "rb").read()
    offsets = [int(a, 16) for a in sys.argv[2:]] or [0x1C0, 0x280, 0x284]
    body, size = find_chunk(data, CHUNK_ID)
    start = body + 8
    count = (body + size - start) // RECORD
    print(f"{'car':14}" + "".join(f"{'+0x%X' % o:>9}" for o in offsets))
    for k in range(count):
        rec = start + k * RECORD
        name = data[rec:rec + 32].split(b"\0")[0].decode("ascii", "replace")
        vals = [struct.unpack_from("<f", data, rec + PHYSICS + o)[0] for o in offsets]
        print(f"{name:14}" + "".join(f"{v:9.3f}" for v in vals))


if __name__ == "__main__":
    main()
