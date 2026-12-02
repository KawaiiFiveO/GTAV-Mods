"""Packages the release zips from a Release build of DriftPhysicsV, one for each edition of the game.

usage: package.py <version> <out_dir>

Run from the repo root after building:

    dotnet build DriftPhysicsV -c Release

Writes DriftPhysicsV-<version>.zip for Legacy and DriftPhysicsV-Enhanced-<version>.zip, with the same DriftPhysicsV, INI,
LemonUI, sounds in scripts/DriftPhysics/sounds/, surface grip, and licenses. Each has its edition's gauge textures, when
present, and install guide. {version} in the guide is replaced with the version.
"""
import argparse
import glob
import os
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


# Zip name, install guide, and gauge textures of each edition. The textures' format differs between editions.
EDITIONS = [
    ("DriftPhysicsV", "release/readme.txt", "DriftPhysicsV/gauge/driftgauge.ytd"),
    ("DriftPhysicsV-Enhanced", "release/readme-enhanced.txt", "DriftPhysicsV/gauge/enhanced/driftgauge.ytd"),
]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("version")
    parser.add_argument("out_dir")
    args = parser.parse_args()
    version, out_dir = args.version, args.out_dir
    shared = {
        "scripts/DriftPhysicsV.dll": "DriftPhysicsV/bin/Release/DriftPhysicsV.dll",
        "scripts/DriftPhysicsV.ini": "DriftPhysicsV/DriftPhysicsV.ini",
        "scripts/LemonUI.SHVDN3.dll": "DriftPhysicsV/bin/Release/LemonUI.SHVDN3.dll",
        "Optional/Surface grip/materials.dat": "DriftPhysicsV/materials/materials.dat",
        "Licenses/DriftPhysicsV.txt": "LICENSE.txt",
        "Licenses/LemonUI.txt": "release/licenses/LemonUI.txt",
    }
    sounds = sorted(glob.glob(os.path.join(ROOT, "DriftPhysicsV/sounds/*.wav")))
    if not sounds:
        raise SystemExit("no sounds in DriftPhysicsV/sounds/; run DriftPhysicsV/sounds/build_sounds.py")
    for path in sounds:
        shared["scripts/DriftPhysics/sounds/" + os.path.basename(path)] = os.path.relpath(path, ROOT)

    os.makedirs(out_dir, exist_ok=True)
    for edition, guide, gauge in EDITIONS:
        name = f"{edition}-{version}"
        files = dict(shared)
        if os.path.isfile(os.path.join(ROOT, gauge)):
            files["Optional/Gauge/driftgauge.ytd"] = gauge
        else:
            print(f"warning: {gauge} not found; {name}.zip has no gauge textures")
        with open(os.path.join(ROOT, guide), encoding="utf-8") as f:
            readme = f.read().replace("{version}", version)

        zip_path = os.path.join(out_dir, name + ".zip")
        with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
            z.writestr(f"{name}/readme.txt", readme.replace("\n", "\r\n"))
            for dest, src in files.items():
                z.write(os.path.join(ROOT, src), f"{name}/{dest}")
        print(zip_path)


if __name__ == "__main__":
    main()
