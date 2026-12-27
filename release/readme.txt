DriftPhysicsV {version}
========================

A driving physics overhaul for Grand Theft Auto V (Legacy). Handling is based on NFSU2, adapted for modern GTA.
Provides extra torque while sliding, grip and drift assists, and handling changes for vanilla cars.


Requirements
------------

- GTA V Legacy, build 3725 or later
- ScriptHookV, with ASI loader
- ScriptHookVDotNet 3.7.0 nightly 206 or later; 3.6.0 won't work
- OpenIV with OpenIV.asi (optional, for NFS Heat Gauge/DriftFX/surface grip/visual settings)
- ReShade DX10/11/12 full (optional, for Realistic Dashcam/custom shaders/rain on screen)

Not compatible: Drive V, InversePower, RealisticNitro, ikt's ManualTransmission, other mods that change handling. Uninstall them first.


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

Red light trails for the tail lights are off by default; turn them on in the DriftPhysicsV menu, under Lights.
Keep headlights, in the same menu, keeps your headlight setting day and night, in every car.

Manual Transmission allows you to shift gears manually; off by default. D-pad up/down to shift up/down.
Rebind the shift buttons in scripts/DriftPhysicsV.ini.

Drift boost gives extra torque for a moment after a drift, with the throttle held; longer drifts give more. Off by default;
turn it on in the DriftPhysicsV menu, under Physics.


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

Enable it in the DriftPhysicsV menu, under Overlay. Gauge movement, which moves the gauge slightly with the car's g-force, and
rev beep are set there too.

Drift lamp, in the same menu: shows blue while drifting, and gold during drift boost.


Optional: DriftFX
-----------------

Cartoon effects inspired by Need for Speed: Unbound: tire smoke, wings on jumps, and drawn accents around the car.
Aura effects inspired by Initial D and Wangan Midnight; exhaust backfire effects (nitro, 2-step, anti-lag) inspired by Screamer.

To install, in OpenIV, add Optional/DriftFX/driftfx.ytd to:

mods/update/update.rpf/x64/textures/script_txds.rpf/

Off by default; turn them on in the DriftPhysicsV menu, under Drift effects. Colors and effects are set there.


Optional: Light trails
----------------------

Red light trails behind the tail lights while braking, and faint ones at speed when lights are on. Off by default; turn them on
in the DriftPhysicsV menu, under Lights.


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


Optional: ReShade
-----------------

Optional ReShade shaders to change the appearance of the game, by the hour and the weather, and add rain on the
screen in third-person views.

Realistic Dashcam: An upgrade for Car Camera's dashcam view that makes it look like a real dashcam.
Fisheye lens, raindrops on the glass, and wipers. Overexposed tail lights, darker sky, and glare at night.

To install both:

1. Run ReShade's installer (full add-on support). Select GTA5.exe, DirectX 10/11/12, and Standard effects.
2. Copy Optional/ReShade/DriftPhysicsV.fx to reshade-shaders/Shaders/, next to GTA5.exe.
3. Copy Optional/ReShade/DriftPhysicsV.addon64 next to GTA5.exe.
4. Add driftgauge.ytd, as in NFS Heat Gauge above.
5. In game, press Home (optionally, rebind the key) to open ReShade. Enable DriftPhysicsV, and move it to the top of the list.
   If ReShade doesn't open, rename dxgi.dll, next to GTA5.exe, to dxgi.asi.

Off by default; turn on ReShade effects in the DriftPhysicsV menu, under ReShade. Then select a Look, and Rain on screen,
there. Lens, rain on the glass, and wipers are set under Dash cam.

When updating, replace DriftPhysicsV.fx and DriftPhysicsV.addon64 along with DriftPhysicsV.dll.
When updating from 1.9.0 or earlier, delete DashCam.fx from reshade-shaders/Shaders/ before proceeding with step 5.

Night look: darker nights with lights kept bright, and an option to hide the glow around lights (coronas).

To install, copy the Optional/Dlcpack/driftphysicsv/ folder to mods/update/x64/dlcpacks/. Then, in OpenIV, edit:

mods/update/update.rpf/common/data/dlclist.xml

and add this line above </Paths>:

    <Item>dlcpacks:/driftphysicsv/</Item>

Off by default; select a Night look in the DriftPhysicsV menu, under Car Camera > Shot settings. Coronas are set there too.

Brake lights: brighter brake lights on every car, in every view, so braking is visible with coronas off.

WARNING: The install replaces the game's visualsettings.dat and other mods' changes to it. Back up the file first.

To install, in OpenIV, replace:

mods/update/update.rpf/common/data/visualsettings.dat

with Optional/Brake lights/visualsettings.dat.

To turn off the game's motion blur too, use Optional/Brake lights, no motion blur/visualsettings.dat instead.

Stamp: speed, label, and date and time along the bottom of the picture.

To install, add driftgauge.ytd, as in NFS Heat Gauge above. Replace the file from 1.7.0 or earlier; it has no stamp.

Off by default; turn on Stamp in the DriftPhysicsV menu, under Car Camera > Shot settings.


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
To remove the ReShade shaders, turn off ReShade effects in the DriftPhysicsV menu, then delete DriftPhysicsV.fx from
reshade-shaders/Shaders/, and DriftPhysicsV.addon64, next to GTA5.exe.
To remove the night look, delete the dlcpacks:/driftphysicsv/ line from dlclist.xml, then the
mods/update/x64/dlcpacks/driftphysicsv/ folder.
To remove the brake lights or no motion blur, restore the backed-up visualsettings.dat file.

RealisticNitro from earlier versions is removed by deleting scripts/RealisticNitro.dll and scripts/RealisticNitro.ini.


Licenses
--------

Licenses are in the Licenses folder.
