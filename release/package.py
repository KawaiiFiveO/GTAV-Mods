"""Packages the release zips from a Release build of DriftPhysicsV, one for each edition of the game.

usage: package.py <version> <out_dir>

Run from the repo root after building:

    dotnet build DriftPhysicsV -c Release
    python reshade-addon/build.py

Writes DriftPhysicsV-<version>.zip for Legacy and DriftPhysicsV-Enhanced-<version>.zip, with the same DriftPhysicsV, INI,
LemonUI, sounds in scripts/DriftPhysics/sounds/, surface grip, dlcpack, ReShade shader and add-on, and licenses. Each has its edition's
install guide, and gauge textures, DriftFX textures, and brake lights, with and without motion blur, when present. {version} in the guide is replaced with the version.
"""
import argparse
import glob
import os
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


# Zip name, install guide, and folder of each edition's own files.
EDITIONS = [
    ("DriftPhysicsV", "release/readme.txt", ""),
    ("DriftPhysicsV-Enhanced", "release/readme-enhanced.txt", "enhanced/"),
]
# Optional files that differ between editions: place in the zip, folder in the repo, and name.
EDITION_FILES = [
    ("Optional/Gauge/", "DriftPhysicsV/gauge/", "driftgauge.ytd"),
    ("Optional/DriftFX/", "DriftPhysicsV/driftfx/", "driftfx.ytd"),
    ("Optional/Brake lights/", "DriftPhysicsV/visualsettings/", "visualsettings.dat"),
    ("Optional/Brake lights, no motion blur/", "DriftPhysicsV/visualsettings/no-motion-blur/", "visualsettings.dat"),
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
        "Optional/Dlcpack/driftphysicsv/dlc.rpf": "DriftPhysicsV/dlcpack/dlc.rpf",
        "Optional/ReShade/DriftPhysicsV.fx": "DriftPhysicsV/shaders/DriftPhysicsV.fx",
        "Optional/ReShade/DriftPhysicsV.addon64": "reshade-addon/bin/DriftPhysicsV.addon64",
        "Licenses/ReShade.txt": "release/licenses/ReShade.txt",
        "Licenses/DriftPhysicsV.txt": "LICENSE.txt",
        "Licenses/LemonUI.txt": "release/licenses/LemonUI.txt",
    }
    sounds = sorted(glob.glob(os.path.join(ROOT, "DriftPhysicsV/sounds/*.wav")))
    if not sounds:
        raise SystemExit("no sounds in DriftPhysicsV/sounds/; run DriftPhysicsV/sounds/build_sounds.py")
    for path in sounds:
        shared["scripts/DriftPhysics/sounds/" + os.path.basename(path)] = os.path.relpath(path, ROOT)

    if not os.path.isfile(os.path.join(ROOT, "reshade-addon/bin/DriftPhysicsV.addon64")):
        raise SystemExit("no ReShade add-on; run reshade-addon/build.py")

    os.makedirs(out_dir, exist_ok=True)
    for edition, guide, folder in EDITIONS:
        name = f"{edition}-{version}"
        files = dict(shared)
        for dest, source, file in EDITION_FILES:
            path = source + folder + file
            if os.path.isfile(os.path.join(ROOT, path)):
                files[dest + file] = path
            else:
                print(f"warning: {path} not found; {name}.zip is without it")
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
