"""Packages the release zip from a Release build of DriftPhysicsV.

usage: package.py <version> <out_dir>

Run from the repo root after building:

    dotnet build DriftPhysicsV -c Release

Writes DriftPhysicsV-<version>.zip with DriftPhysicsV, its INI, LemonUI, the sounds in scripts/DriftPhysics/sounds/,
surface grip, the gauge's textures from DriftPhysicsV/gauge/driftgauge.ytd when present, and licenses. {version} in
readme.txt is replaced with the version.
"""
import argparse
import glob
import os
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("version")
    parser.add_argument("out_dir")
    args = parser.parse_args()
    version, out_dir = args.version, args.out_dir
    name = f"DriftPhysicsV-{version}"
    files = {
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
        files["scripts/DriftPhysics/sounds/" + os.path.basename(path)] = os.path.relpath(path, ROOT)
    gauge = "DriftPhysicsV/gauge/driftgauge.ytd"
    if os.path.isfile(os.path.join(ROOT, gauge)):
        files["Optional/Gauge/driftgauge.ytd"] = gauge
    else:
        print("warning: " + gauge + " not found; the zip has no gauge textures")

    readme = open(os.path.join(ROOT, "release/readme.txt"), encoding="utf-8").read()
    readme = readme.replace("{version}", version)

    os.makedirs(out_dir, exist_ok=True)
    zip_path = os.path.join(out_dir, name + ".zip")
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr(f"{name}/readme.txt", readme.replace("\n", "\r\n"))
        for dest, src in files.items():
            z.write(os.path.join(ROOT, src), f"{name}/{dest}")
    print(zip_path)


if __name__ == "__main__":
    main()
