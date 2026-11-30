DriftPhysicsV {version}
========================

A driving physics overhaul for Grand Theft Auto V (Legacy). Handling is based on NFSU2, adapted for modern GTA.
Provides extra torque while sliding, grip and drift assists, and handling changes for vanilla cars.


Requirements
------------

- GTA V Legacy, build 3725 or later
- ScriptHookV
- ScriptHookVDotNet 3.7.0 nightly 206 or later; 3.6.0 won't work
#no-lemonui-begin
- LemonUI 2.2.0 or later
#no-lemonui-end
- OpenIV (optional, for NFS Heat Gauge/surface grip)

Not compatible: Drive V, InversePower, other mods that change handling. Uninstall them first.


Installation
------------

To install, copy the following files into the scripts/ folder, next to GTA5.exe:

    scripts/DriftPhysicsV.dll
    scripts/DriftPhysicsV.ini
#lemonui-begin
    scripts/LemonUI.SHVDN3.dll
#lemonui-end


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

To install, in OpenIV, replace common/data/materials/materials.dat in mods/update/update.rpf with
Optional/Surface grip/materials.dat.


Optional: NFS Heat Gauge
------------------------

A speedometer in the style of Need for Speed: Heat. Shows RealisticNitro's nitro level.

To install, in OpenIV, add Optional/Gauge/driftgauge.ytd to x64/textures/script_txds.rpf in mods/update/update.rpf.

Enable it in the DriftPhysicsV menu, under Overlay. Gauge movement moves the gauge slightly with the car's g-force.

#extras-begin

Optional: RealisticNitro
------------------------

Eddlm's Realistic Nitro, ported to ScriptHookVDotNet v3, with NFSU2 defaults: +50% torque and 6s of nitro.
The boost adds to DriftPhysicsV's extra torque while sliding.

To install, copy the scripts folder in Optional/RealisticNitro into the game folder:

    scripts/RealisticNitro.dll
    scripts/RealisticNitro.ini

Shift fires nitro, and Shift+N turns the mod on or off. On a gamepad, hold RT and tap A. While the gauge shows,
it replaces the nitro bar.

WARNING: Other nitro mods that set engine torque override DriftPhysicsV's extra torque. Remove them first.

#speedo-begin

Optional: GTAVSpeedo
--------------------

A fixed version of ikt's GTAVSpeedo, a speedometer in Need for Speed: Underground style. Shows
RealisticNitro's nitro level.

To install, copy the contents of Optional/GTAVSpeedo into the game folder:

    iktSpeedo.asi
    iktSpeedo/

F8 opens the menu. Source: {speedo_source}

#speedo-end
#extras-end

Uninstallation
--------------

To uninstall, delete the files listed above. To remove surface grip, restore the backed-up materials.dat file.
To remove the gauge, delete driftgauge.ytd from script_txds.rpf.


Licenses
--------

Licenses are in the Licenses folder.
