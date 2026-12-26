"""Builds the ReShade add-on, reshade-addon/bin/DriftPhysicsV.addon64.

usage: build.py [version]

Needs Visual Studio 2022 or its build tools with C++. ReShade's headers are downloaded to bin/include/ the first time, and
checked. Default version is DriftPhysicsV.csproj's.
"""
import hashlib
import os
import re
import subprocess
import sys
import time
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "bin")
INCLUDE = os.path.join(OUT, "include")
VSWHERE = os.path.expandvars("%ProgramFiles(x86)%/Microsoft Visual Studio/Installer/vswhere.exe")
# Tag v6.8.0
RESHADE = "https://raw.githubusercontent.com/crosire/reshade/18deaa52de0c425a78b329e9cb3c497281cd00ec/include/"
HEADERS = {
    "reshade.hpp": "cf3cd150920ea310b4b1e2e4f11ab8d7221a9fc18755f4891a026563311b524c",
    "reshade_api.hpp": "8d83ec8a620c48da7a20d975bd27b3345b24d3f0d5b78ae4c4fe633d61b804eb",
    "reshade_api_device.hpp": "a716c44b6fbb064dbbb0826687728f21aa71ed45e13564e4dc1cdf36da5bdfa0",
    "reshade_api_format.hpp": "68caa17fef712043e810ab88770c15af009aa3c7693e5c115ddc324f2d0809a7",
    "reshade_api_pipeline.hpp": "5bda8e07260c2c60f0fd18a78b11782aed8f69e5d24b5757874614caafdf416f",
    "reshade_api_resource.hpp": "32cdafe6d783813f3ac72ad43e426638d8d0fef56bcb558fad218a14cfb75ee3",
    "reshade_events.hpp": "2717f56e2bd89af6d708c9c316353d6581c5a41d4526629fadba51d13be57a89",
    "reshade_overlay.hpp": "ed914b12fbc41ed038287b0163c0bc934772afcff2c22392044c6008adc5ae79",
}


def download(url):
    # GitHub's file server is busy at times.
    for wait in (2, 5, 10, 20, None):
        try:
            with urllib.request.urlopen(url, timeout=30) as response:
                return response.read()
        except OSError as error:
            if wait is None:
                raise SystemExit(f"{url}: {error}")
            time.sleep(wait)


def fetch_headers():
    os.makedirs(INCLUDE, exist_ok=True)
    for name, digest in HEADERS.items():
        path = os.path.join(INCLUDE, name)
        if not os.path.exists(path):
            data = download(RESHADE + name)
            with open(path, "wb") as f:
                f.write(data)
        with open(path, "rb") as f:
            if hashlib.sha256(f.read()).hexdigest() != digest:
                raise SystemExit(f"{path}: checksum doesn't match; delete it to download it again")


def main():
    if len(sys.argv) > 1:
        version = sys.argv[1]
    else:
        project = open(os.path.join(HERE, "../DriftPhysicsV/DriftPhysicsV.csproj"), encoding="utf-8").read()
        version = re.search(r"<Version>(.*?)</Version>", project).group(1)
    fetch_headers()
    found = subprocess.run([VSWHERE, "-products", "*", "-version", "[17,18)", "-requires",
                            "Microsoft.VisualStudio.Component.VC.Tools.x86.x64", "-property", "installationPath"],
                           capture_output=True, text=True).stdout.split("\n")[0].strip()
    if not found:
        raise SystemExit("Visual Studio 2022 C++ tools not found")
    numbers = ",".join((re.findall(r"\d+", version.split("-")[0]) + ["0"] * 4)[:4])
    with open(os.path.join(OUT, "version.rc"), "w", newline="\r\n") as f:
        f.write(f"""1 VERSIONINFO
FILEVERSION {numbers}
PRODUCTVERSION {numbers}
FILETYPE 0x2
BEGIN
  BLOCK "StringFileInfo"
  BEGIN
    BLOCK "040904b0"
    BEGIN
      VALUE "FileDescription", "DriftPhysicsV ReShade add-on"
      VALUE "FileVersion", "{version}"
      VALUE "ProductName", "DriftPhysicsV"
      VALUE "ProductVersion", "{version}"
    END
  END
  BLOCK "VarFileInfo"
  BEGIN
    VALUE "Translation", 0x409, 1200
  END
END
""")
    script = os.path.join(OUT, "build.cmd")
    with open(script, "w", newline="\r\n") as f:
        f.write(f"""@echo off
call "{found}/VC/Auxiliary/Build/vcvars64.bat" >nul || exit /b 1
rc /nologo /fo "{OUT}/version.res" "{OUT}/version.rc" || exit /b 1
cl /nologo /std:c++17 /O2 /MT /EHsc /W4 /WX /external:W0 /external:I "{INCLUDE}" /DWIN32_LEAN_AND_MEAN /DNOMINMAX ^
 /Fo"{OUT}/" /LD "{HERE}/DriftPhysicsV.cpp" "{OUT}/version.res" /link /OUT:"{OUT}/DriftPhysicsV.addon64" /IMPLIB:"{OUT}/DriftPhysicsV.lib"
""")
    sys.exit(subprocess.run(["cmd", "/c", script]).returncode)


if __name__ == "__main__":
    main()
