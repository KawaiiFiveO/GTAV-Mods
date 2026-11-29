"""Packages the release zip from Release builds of DriftPhysicsV, RealisticNitro, and, when present, GTAVSpeedo.

usage: package.py <version> <out_dir>

Run from the repo root after building:

    dotnet build DriftPhysicsV -c Release
    dotnet build RealisticNitro -c Release
    msbuild GTAVSpeedo/Speedo.sln -p:Configuration=Release -p:Platform=x64

GTAVSpeedo is included when it is a submodule and GTAVSpeedo/Speedo/bin/iktSpeedo.asi exists; its source link in
readme.txt is the submodule's URL and commit.
"""
import os
import subprocess
import sys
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


def main():
    version, out_dir = sys.argv[1], sys.argv[2]
    name = f"DriftPhysicsV-{version}"
    files = {
        "scripts/DriftPhysicsV.dll": "DriftPhysicsV/bin/Release/DriftPhysicsV.dll",
        "scripts/DriftPhysicsV.ini": "DriftPhysicsV/DriftPhysicsV.ini",
        "scripts/LemonUI.SHVDN3.dll": "DriftPhysicsV/bin/Release/LemonUI.SHVDN3.dll",
        "Optional/RealisticNitro/scripts/RealisticNitro.dll": "RealisticNitro/bin/Release/RealisticNitro.dll",
        "Optional/RealisticNitro/scripts/RealisticNitro.ini": "RealisticNitro/RealisticNitro.ini",
        "Optional/Surface grip/materials.dat": "DriftPhysicsV/materials/materials.dat",
        "Licenses/DriftPhysicsV.txt": "LICENSE.txt",
        "Licenses/LemonUI.txt": "release/licenses/LemonUI.txt",
    }

    url = speedo_url()
    speedo = url is not None and os.path.isfile(os.path.join(ROOT, "GTAVSpeedo/Speedo/bin/iktSpeedo.asi"))
    readme = open(os.path.join(ROOT, "release/readme.txt"), encoding="utf-8").read()
    begin, end = readme.index("#speedo-begin\n"), readme.index("#speedo-end\n")
    if speedo:
        files["Optional/GTAVSpeedo/iktSpeedo.asi"] = "GTAVSpeedo/Speedo/bin/iktSpeedo.asi"
        files["Licenses/GTAVSpeedo.txt"] = "GTAVSpeedo/LICENSE"
        for path in git("-C", "GTAVSpeedo", "ls-files", "settings/iktSpeedo").splitlines():
            files["Optional/GTAVSpeedo/iktSpeedo/" + path[len("settings/iktSpeedo/"):]] = "GTAVSpeedo/" + path
        commit = git("-C", "GTAVSpeedo", "rev-parse", "HEAD")
        readme = readme[:begin] + readme[begin + len("#speedo-begin\n"):end] + readme[end + len("#speedo-end\n"):]
        web = url.removesuffix(".git").replace("git@github.com:", "https://github.com/")
        readme = readme.replace("{speedo_source}", f"{web}/tree/{commit}")
        readme = readme.replace("{speedo_license}", ", and GTAVSpeedo.txt for GTAVSpeedo (MPL-2.0)")
    else:
        readme = readme[:begin] + readme[end + len("#speedo-end\n"):]
        readme = readme.replace("{speedo_license}", "")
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
