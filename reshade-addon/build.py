"""Builds the ReShade add-on, reshade-addon/bin/DriftPhysicsV.addon64.

usage: build.py [ReShade include folder]

Needs Visual Studio 2022 or its build tools with C++. Default include folder is references/reshade-include/, with
ReShade 6.8.0's include/ files.
"""
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
VSWHERE = os.path.expandvars("%ProgramFiles(x86)%/Microsoft Visual Studio/Installer/vswhere.exe")

include = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, "../references/reshade-include"))
out = os.path.join(HERE, "bin")
os.makedirs(out, exist_ok=True)
found = subprocess.run([VSWHERE, "-products", "*", "-version", "[17,18)", "-requires",
                        "Microsoft.VisualStudio.Component.VC.Tools.x86.x64", "-property", "installationPath"],
                       capture_output=True, text=True).stdout.split("\n")[0].strip()
if not found:
    raise SystemExit("Visual Studio 2022 C++ tools not found")
script = os.path.join(out, "build.cmd")
with open(script, "w", newline="\r\n") as f:
    f.write(f'''@echo off
call "{found}/VC/Auxiliary/Build/vcvars64.bat" >nul || exit /b 1
cl /nologo /std:c++17 /O2 /MT /EHsc /W4 /WX /external:W0 /external:I "{include}" /DWIN32_LEAN_AND_MEAN /DNOMINMAX ^
 /Fo"{out}/" /LD "{HERE}/DriftPhysicsV.cpp" /link /OUT:"{out}/DriftPhysicsV.addon64" /IMPLIB:"{out}/DriftPhysicsV.lib"
''')
sys.exit(subprocess.run(["cmd", "/c", script]).returncode)
