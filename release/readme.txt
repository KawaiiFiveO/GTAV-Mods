DriftPhysicsV {version}
========================

A driving physics overhaul for Grand Theft Auto V (Legacy). Handling is based on NFSU2, adapted for modern GTA.
Provides extra torque while sliding, grip and drift assists, and handling changes for vanilla cars.


Requirements
------------

- GTA V Legacy, build 3725 or later
- ScriptHookV
- ScriptHookVDotNet 3.7.0 nightly 206 or later; 3.6.0 won't work
- OpenIV (optional, for NFS Heat Gauge/surface grip)

Not compatible: Drive V, InversePower, RealisticNitro, other mods that change handling. Uninstall them first.


Installation
------------

To install, copy the following files into the scripts/ folder, next to GTA5.exe:

    scripts/DriftPhysicsV.dll
    scripts/DriftPhysicsV.ini
    scripts/LemonUI.SHVDN3.dll
    scripts/DriftPhysics/sounds/


Usage
-----

F7 opens the menu: driving mode, overlay, and a switch for each assist.

    Adaptive   Transitions smoothly between grip and drift based on your inputs and vehicle movement; default
    Grip       Stability assists for grip driving
    Drift      Drift assists
    Vanilla    The game's physics, with every assist off

Settings are in scripts/DriftPhysicsV.ini; Reload settings to read it again.

Handling rules apply to vanilla road cars, SUVs, and emergency vehicles. Add-on cars keep their own handling unless the INI
has an override section for it; Vsoreny's RX-7 FD add-on (fd) has one as an example.


Optional: surface grip
----------------------

With this file, road surfaces get equal tire grip (painted lines, potholes, and rumble strips included). Rain lowers it by 5%.
Off-road surfaces keep the game's values. Applies to every vehicle. This allows for more consistent drifting.

WARNING: The install replaces the game's materials.dat and other mods' changes to it. Back up the file first.

To install, in OpenIV, replace:

mods/update/update.rpf/common/data/materials/materials.dat

with Optional/Surface grip/materials.dat.


Optional: NFS Heat Gauge
------------------------

A speedometer in the style of Need for Speed: Heat. Shows the nitro level with nitro on. Enable it at startup in the .ini.

To install, in OpenIV, add Optional/Gauge/driftgauge.ytd to:

mods/update/update.rpf/x64/textures/script_txds.rpf/

Enable it in the DriftPhysicsV menu, under Overlay. Gauge movement moves the gauge slightly with the car's g-force.


Optional: Nitro
---------------

Nitro defaults: +50% torque and 6 s of nitro, recharged passively and by drifting, air time, and near misses with traffic.
Off by default; turn it on in the DriftPhysicsV menu, under Nitro. Enable it at startup in the .ini.

Shift fires nitro; on a gamepad, hold RT and A. Its sounds are in scripts/DriftPhysics/sounds/. The level shows on the
gauge, or in a small bar when the gauge is off.

DriftPhysicsV's nitro replaces RealisticNitro. Remove RealisticNitro first.


Uninstallation
--------------

To uninstall, delete the files listed above. To remove surface grip, restore the backed-up materials.dat file.
To remove the gauge, delete driftgauge.ytd from script_txds.rpf.

RealisticNitro from earlier versions is removed by deleting scripts/RealisticNitro.dll and scripts/RealisticNitro.ini.


Licenses
--------

Licenses are in the Licenses folder.
