"""Packages the release zip from Release builds of DriftPhysicsV, RealisticNitro, and, when present, GTAVSpeedo.

usage: package.py [--standalone | --with-lemonui] <version> <out_dir>

Run from the repo root after building:

    dotnet build DriftPhysicsV -c Release
    dotnet build RealisticNitro -c Release
    msbuild GTAVSpeedo/Speedo.sln -p:Configuration=Release -p:Platform=x64

The gauge overlay's textures, DriftPhysicsV/gauge/driftgauge.ytd, are included when present.

GTAVSpeedo is included when it is a submodule and GTAVSpeedo/Speedo/bin/iktSpeedo.asi exists; its source link in
readme.txt is the submodule's URL and commit.

--standalone packages DriftPhysicsV, surface grip, and the gauge only, as DriftPhysicsV-<version>-standalone.zip, with
no LemonUI, RealisticNitro, or GTAVSpeedo; only DriftPhysicsV needs building. Its readme.txt lists LemonUI as a requirement.

--with-lemonui is the same with LemonUI included, as DriftPhysicsV-<version>-lemonui.zip.

In readme.txt, lines between #<tag>-begin and #<tag>-end are kept when the tag applies. Tags are lemonui, no-lemonui,
extras (RealisticNitro and GTAVSpeedo), and speedo.
"""
import argparse
import os
import re
import subprocess
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def git(*args):
    return subprocess.run(["git", *args], cwd=ROOT, capture_output=True, text=True, check=True).stdout.strip()


def speedo_url():
    """The GTAVSpeedo submodule's URL, or None when GTAVSpeedo isn't a submodule."""
    try:
        return git("config", "-f", ".gitmodules", "submodule.GTAVSpeedo.url")
    except subprocess.CalledProcessError:
        return None


def section(text, tag, keep):
    """Keeps or drops every #<tag>-begin to #<tag>-end block in text; the marker lines are removed either way."""
    return re.sub(rf"^#{tag}-begin\n(.*?)^#{tag}-end\n", r"\1" if keep else "", text, flags=re.DOTALL | re.MULTILINE)


def main():
    parser = argparse.ArgumentParser()
    variant = parser.add_mutually_exclusive_group()
    variant.add_argument("--standalone", action="store_true")
    variant.add_argument("--with-lemonui", action="store_true")
    parser.add_argument("version")
    parser.add_argument("out_dir")
    args = parser.parse_args()
    version, out_dir = args.version, args.out_dir
    lemonui = not args.standalone
    extras = not args.standalone and not args.with_lemonui
    suffix = "-standalone" if args.standalone else "-lemonui" if args.with_lemonui else ""
    name = f"DriftPhysicsV-{version}"
    files = {
        "scripts/DriftPhysicsV.dll": "DriftPhysicsV/bin/Release/DriftPhysicsV.dll",
        "scripts/DriftPhysicsV.ini": "DriftPhysicsV/DriftPhysicsV.ini",
        "Optional/Surface grip/materials.dat": "DriftPhysicsV/materials/materials.dat",
        "Licenses/DriftPhysicsV.txt": "LICENSE.txt",
    }
    gauge = "DriftPhysicsV/gauge/driftgauge.ytd"
    if os.path.isfile(os.path.join(ROOT, gauge)):
        files["Optional/Gauge/driftgauge.ytd"] = gauge
    else:
        print("warning: " + gauge + " not found; the zip has no gauge textures")
    if lemonui:
        files["scripts/LemonUI.SHVDN3.dll"] = "DriftPhysicsV/bin/Release/LemonUI.SHVDN3.dll"
        files["Licenses/LemonUI.txt"] = "release/licenses/LemonUI.txt"
    if extras:
        files["Optional/RealisticNitro/scripts/RealisticNitro.dll"] = "RealisticNitro/bin/Release/RealisticNitro.dll"
        files["Optional/RealisticNitro/scripts/RealisticNitro.ini"] = "RealisticNitro/RealisticNitro.ini"

    url = speedo_url()
    speedo = extras and url is not None and os.path.isfile(os.path.join(ROOT, "GTAVSpeedo/Speedo/bin/iktSpeedo.asi"))
    readme = open(os.path.join(ROOT, "release/readme.txt"), encoding="utf-8").read()
    readme = section(readme, "speedo", speedo)
    readme = section(readme, "extras", extras)
    readme = section(readme, "lemonui", lemonui)
    readme = section(readme, "no-lemonui", not lemonui)
    if speedo:
        files["Optional/GTAVSpeedo/iktSpeedo.asi"] = "GTAVSpeedo/Speedo/bin/iktSpeedo.asi"
        files["Licenses/GTAVSpeedo.txt"] = "GTAVSpeedo/LICENSE"
        for path in git("-C", "GTAVSpeedo", "ls-files", "settings/iktSpeedo").splitlines():
            files["Optional/GTAVSpeedo/iktSpeedo/" + path[len("settings/iktSpeedo/"):]] = "GTAVSpeedo/" + path
        commit = git("-C", "GTAVSpeedo", "rev-parse", "HEAD")
        web = url.removesuffix(".git").replace("git@github.com:", "https://github.com/")
        readme = readme.replace("{speedo_source}", f"{web}/tree/{commit}")
        readme = readme.replace("{speedo_license}", ", and GTAVSpeedo.txt for GTAVSpeedo (MPL-2.0)")
    else:
        readme = readme.replace("{speedo_license}", "")
    readme = readme.replace("{version}", version)

    os.makedirs(out_dir, exist_ok=True)
    zip_path = os.path.join(out_dir, name + suffix + ".zip")
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr(f"{name}/readme.txt", readme.replace("\n", "\r\n"))
        for dest, src in files.items():
            z.write(os.path.join(ROOT, src), f"{name}/{dest}")
    print(zip_path)


if __name__ == "__main__":
    main()
