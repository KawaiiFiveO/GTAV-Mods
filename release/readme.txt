DriftPhysicsV {version}
========================

A driving physics overhaul for Grand Theft Auto V (Legacy). Handling is based on NFSU2, adapted for modern GTA.
Provides extra torque while sliding, grip and drift assists, and handling changes for vanilla cars.


Requirements
------------

- GTA V Legacy, build 3725 or later
- ScriptHookV, with ASI loader
- ScriptHookVDotNet 3.7.0 nightly 206 or later; 3.6.0 won't work
- OpenIV (optional, for NFS Heat Gauge/DriftFX/surface grip)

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

F7 opens the menu:

    Adaptive   Transitions smoothly between grip and drift based on your inputs and vehicle movement; default
    Grip       Stability assists for grip driving
    Drift      Drift assists
    Vanilla    The game's physics, with every assist off

Settings are in scripts/DriftPhysicsV.ini; Reload settings to read it again. Changes in the menu are saved there, aside from
the driving mode and physics switches.

Handling rules apply to vanilla road cars, SUVs, and emergency vehicles. Add-on cars keep their own handling unless the INI
has an override section for it; Vsoreny's RX-7 FD add-on (fd) has one as an example.

Red light trails for the taillights are off by default; turn them on in the DriftPhysicsV menu, under Light trails.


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

A speedometer in the style of Need for Speed: Heat. Shows the nitro level with nitro on.

To install, in OpenIV, add Optional/Gauge/driftgauge.ytd to:

mods/update/update.rpf/x64/textures/script_txds.rpf/

Enable it in the DriftPhysicsV menu, under Overlay. The Gauge menu has gauge movement, which moves the gauge slightly with the
car's g-force, and a rev beep.


Optional: DriftFX
-----------------

Cartoon effects inspired by Need for Speed: Unbound: tire smoke, wings on jumps, and drawn accents around the car.

To install, in OpenIV, add Optional/DriftFX/driftfx.ytd to:

mods/update/update.rpf/x64/textures/script_txds.rpf/

Off by default; turn them on in the DriftPhysicsV menu, under Drift effects. Colors and effects are set there.


Optional: Light trails
----------------------

Red light trails behind the taillights while braking, and faint ones at speed when lights are on. Off by default; turn them on
in the DriftPhysicsV menu, under Light trails.


Optional: Nitro
---------------

Nitro defaults: +50% torque and 6 s of nitro, recharged passively and by drifting, air time, and near misses with traffic.
Off by default; turn it on in the DriftPhysicsV menu, under Nitro.

Shift fires nitro; on a gamepad, hold RT and A. Its sounds are in scripts/DriftPhysics/sounds/. The level shows on the
gauge, or in a small bar when the gauge is off.

DriftPhysicsV's nitro replaces RealisticNitro. Remove RealisticNitro first.


Optional: Car Camera
--------------------

Replaces the game's cinematic camera with custom camera views for car shots. Select your desired camera shots in
scripts/DriftPhysicsV.ini, Shots under [CarCamera].
Off by default; turn it on in the DriftPhysicsV menu, under Car Camera.

    Key                           Gamepad              Action
    R                             B                    Camera on or off
    C                             Right stick click    Next shot
    V, Insert                     Select               Previous shot
    1 to 9, 0                                          First ten shots
    Mouse                         Right stick          Move the camera around the car
    Mouse wheel, PageUp/PageDown  D-pad up/down        Closer, farther; d-pad needs D-pad distance in the menu
    Home                                               Reset the shot
    End                                                Fix the camera in place, turning to follow the car
    Delete                        LB                   Next car, in a replay with replay cars


Replay
------

Records driving and plays it back under the game's physics, with Car Camera shots. Replay files are saved in
scripts/DriftPhysics/replays/. Takes and files selected under Replay cars in the menu play alongside the car.

    F9         Instant replay of the last 15 s; needs Buffer on, in the DriftPhysicsV menu under Replay
    Ctrl+F9    Record a take, or stop recording
    F11        Play the active take, or stop a replay

During a replay:

    Key            Gamepad              Action
    Space          RB                   Pause
    W, S           RT, LT               Fast-forward, rewind
    Left, Right    D-pad left/right     Skip 5 s
    A, D           Left stick           Move the camera


Uninstallation
--------------

To uninstall, delete the files listed above, and the scripts/DriftPhysics/ folder (contains replays and logs).
To remove surface grip, restore the backed-up materials.dat file.
To remove the gauge or DriftFX, delete driftgauge.ytd or driftfx.ytd from script_txds.rpf.

RealisticNitro from earlier versions is removed by deleting scripts/RealisticNitro.dll and scripts/RealisticNitro.ini.


Licenses
--------

Licenses are in the Licenses folder.
