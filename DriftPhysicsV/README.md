# DriftPhysicsV

DriftPhysicsV overhauls the driving physics of GTA V and adds NFS-style drifting. Vehicle handling is based on NFSU2, adapted for modern GTA.

The information here is for developers or those building from source. If you downloaded a release package, refer to the instructions and paths in its `readme.txt`.

## Installation

Legacy: Requires ScriptHookVDotNet 3.7.0 nightly (3.7.0.206) or later; 3.6.0 doesn't work. Tested with GTA V Legacy build 3725.

Enhanced: Requires ScriptHookVDotNet Enhanced 1.1.0.6 or later. Tested with GTA V Enhanced build 1.0.1158.13.

**Not compatible:** Drive V, InversePower, RealisticNitro, other mods that change handling. Uninstall them first.

To install DriftPhysicsV, download the latest [Release](https://github.com/KawaiiFiveO/GTAV-Mods/releases/latest) and copy to the game's `scripts/` folder:

```
DriftPhysicsV.dll
DriftPhysicsV.ini
LemonUI.SHVDN3.dll
DriftPhysics/sounds/
```

To build and install from source, run in this folder:

```
dotnet build -c Release -t:Deploy
```

An existing `scripts/DriftPhysicsV.ini` is kept, with new keys merged. To load a new build while the game runs, enter `Reload()` in the ScriptHookVDotNet console (**F4**).

### Surface grip

Optional `materials.dat`: road surfaces, painted lines, potholes, and rumble strips get equal tire grip. Rain lowers it by 5%. Off-road surfaces keep the game's values. This allows for more consistent drifting.

**Warning:** The install overwrites the game's `materials.dat` and other mods' changes to it. Back up the file first.

To install, in OpenIV, replace `mods/update/update.rpf/common/data/materials/materials.dat` with `materials/materials.dat`.

### NFS Heat Gauge

Optional `driftgauge.ytd`: a speedometer in the style of Need for Speed: Heat. Nitro level shows with Nitro enabled.

Legacy: To install, in OpenIV, add `gauge/driftgauge.ytd` to `mods/update/update.rpf/x64/textures/script_txds.rpf`.

Enhanced: To install, in your RPF editor, add `gauge/enhanced/driftgauge.ytd` to `mods/update/update.rpf/x64/textures/script_txds.rpf`.

Enable it in the DriftPhysicsV menu, under `Overlay`. Gauge movement and rev beep can be set there too.

`Drift lamp`, in the same menu: shows blue while drifting, and gold during drift boost.

To rebuild the textures, run `gauge/build_gauge_textures.py`; usage is in its docstring.

### Nitro

For nitro, enable it in the `Nitro` submenu.

You can also enable charges, toggle the screen effect, or hide the nitro bar.

### DriftFX

Optional `driftfx.ytd`: cartoon effects inspired by Need for Speed: Unbound. Includes tire smoke, wings on jumps, and drawn accents around the car.

Legacy: To install, in OpenIV, add `driftfx/driftfx.ytd` to `mods/update/update.rpf/x64/textures/script_txds.rpf`.

Enhanced: To install, in your RPF editor, add `driftfx/enhanced/driftfx.ytd` to `mods/update/update.rpf/x64/textures/script_txds.rpf`.

Enable effects in the DriftPhysicsV menu, under `Drift effects`. Colors and effects are set there.

To rebuild the textures, run `driftfx/build_driftfx_textures.py`; usage is in its docstring.

### Lights

Red light trails behind the taillights while braking, and faint ones at speed when lights are on.

Enable them in the DriftPhysicsV menu, under `Lights`. No extra files are needed.

`Keep headlights`, in the same menu, keeps your headlight setting day and night, in every car.

### Car Camera

Custom camera views for car shots, in place of the game's cinematic camera. Enable it in the DriftPhysicsV menu, under `Car Camera`.

| Key | Gamepad | Action |
|---|---|---|
| R | B | Camera on or off |
| C | Right stick click | Next shot |
| V, Insert | Select | Previous shot |
| 1 to 9, 0 | | First ten shots |
| Mouse | Right stick | Move the camera around the car |
| Mouse wheel, PageUp, PageDown | D-pad up, down | Closer, farther; d-pad needs `D-pad distance` in the menu |
| Home | | Reset the shot |
| End | | Fix the camera in place, turning to follow the car |
| Delete | LB | Next car, in a replay with replay cars |

Select your desired camera shots in `DriftPhysicsV.ini`, for example:

```ini
[CarCamera]
Shots = Locked, Chase, Front, Side, Orbit, Drone, FrontDrone, DashCam
```

### ReShade

Optional ReShade shaders to change the appearance of the game, by the hour and the weather, and add rain on the screen in third-person views.

**Realistic Dashcam:** An upgrade for Car Camera's dashcam view that makes it look like a real dashcam. Fisheye lens, overexposed taillights and glare at night, raindrops on the glass, and wipers.

To install both:

1. Install ReShade with full add-on support.
2. Copy `Optional/ReShade/DriftPhysicsV.fx` to `reshade-shaders/Shaders/`, next to the game exe.
3. Copy `Optional/ReShade/DriftPhysicsV.addon64` next to the game exe.
4. Add `driftgauge.ytd`, as in NFS Heat Gauge above.
5. In game, press Home (optionally, rebind the key to prevent conflicts) to open ReShade. Enable `DriftPhysicsV`, and move it to the top of the list.

If ReShade doesn't open, rename `dxgi.dll` to `dxgi.asi`.

Turn on ReShade effects in the DriftPhysicsV menu, under `ReShade`. Then select a `Look`, and `Rain on screen`, there. Lens, rain on the glass, and wipers are set under `Dash cam`.

When updating, replace `DriftPhysicsV.fx` and `DriftPhysicsV.addon64` along with `DriftPhysicsV.dll`. When updating from 1.9.0 or earlier, delete `DashCam.fx` from `reshade-shaders/Shaders/`, and repeat step 5.

To build the add-on from source, run `reshade-addon/build.py`; usage is in its docstring. `Deploy` then copies it to the game.

**Night look:** darker nights with lights kept bright, and an option to hide the glow around lights (coronas).

To install, copy the `Optional/Dlcpack/driftphysicsv/` folder to `mods/update/x64/dlcpacks/`. Then, in OpenIV, edit `mods/update/update.rpf/common/data/dlclist.xml` and add this line above `</Paths>`:

```xml
<Item>dlcpacks:/driftphysicsv/</Item>
```

Select a Night look in the DriftPhysicsV menu, under `Car Camera > Shot settings`. Coronas are set there too.

**Brake lights:** brighter brake lights on every car, in every view, so braking is visible with coronas off.

**Warning:** The install overwrites the game's `visualsettings.dat` and other mods' changes to it. Back up the file first.

To install, in OpenIV, replace `mods/update/update.rpf/common/data/visualsettings.dat` with `Optional/Brake lights/visualsettings.dat`.

To turn off the game's motion blur too, use `Optional/Brake lights, no motion blur/visualsettings.dat` instead.

**Stamp:** speed, label, and date and time along the bottom of the picture.

To install, add `driftgauge.ytd`, as in NFS Heat Gauge above. Replace the file from 1.7.0 or earlier; it has no stamp.

Turn on Stamp in the DriftPhysicsV menu, under `Car Camera > Shot settings`.

### Replay

Records driving and plays it back under the game's physics, with Car Camera shots. Replay files are saved in `scripts/DriftPhysics/replays/`. Takes and files selected under `Replay cars` in the menu play alongside the car.

| Key | Action |
|---|---|
| F9 | Instant replay of the last 15 s; needs `Buffer` on, in the `Replay` submenu |
| Ctrl+F9 | Record a take, or stop recording |
| F11 | Play the active take, or stop a replay |

During a replay:

| Key | Gamepad | Action |
|---|---|---|
| Space | RB | Pause |
| W, S | RT, LT | Fast-forward, rewind |
| Left, Right | D-pad left, right | Skip 5 s |
| A, D | Left stick | Move the camera |

## Configuration

Settings are described in [DriftPhysicsV.ini](DriftPhysicsV.ini). **F7** (default) opens the menu.

Settings are saved automatically when set in the menu. To disable saving, set:

```ini
[Menu]
SaveChanges = false
```

## Modes

| Mode | Behavior |
|---|---|
| Grip | Stability assist, grip balance, and edge of grip |
| Drift | Drift assist and drift set, and less downforce while sideways |
| Adaptive | Grip settings until a drift starts, by handbrake, braking, feint, throttle, or a large slide, then drift settings; default |
| Vanilla | Game's physics with every assist off |

## Assists

| Assist | Mode | Effect |
|---|---|---|
| Slide power | Both | Extra engine torque while sliding, similar to InversePower |
| Yaw assist | Both | Rotation damping and alignment toward the front wheels, as NFSU2 |
| Steering assist | Both | Countersteer lock, as NFSU2; front tire slip limit in grip driving |
| Stability assist | Grip | Rear grip rises after hitting another car, as NFSU2 |
| Grip balance | Grip | Front grip rises at the cornering limit |
| Edge of grip | Grip | Rear steps out at the cornering limit; slides held under 14° |
| Drift assist | Drift | Rear grip and yaw damping of NFSU2's drift events |
| Drift set | Drift | RWD cars send 15% of drive to the front, FWD cars to the rear |
| Air control limit | Both | Limits rotating the car in the air |
| Drift boost | Drift | Extra torque for a moment after a drift, and a quicker exit; off by default |

Grip, steering lock, and drive bias changes apply to every car with the player's handling (including NPC traffic).

## Handling layer

Edits handling in memory after the game loads, by policy:

| Policy | Effect |
|---|---|
| Rules | Steering, grip curve, inertia, and brake fields adjusted, per class and drivetrain; default for vanilla road cars, SUVs, and emergency vehicles |
| Profile | Values from the car's .ini section; example provided for Vsoreny's RX-7 FD |
| None | Unchanged; default for add-on cars and Rockstar's drift tunes |

The full overlay (Debug enabled) shows the class used for the current car, and for add-ons, invalid values and values unusual for vanilla cars.

## Debug tools

With Debug `Enabled = true`, the `Debug` submenu holds:

- **Start log:** writes the car's telemetry info to a CSV file in `scripts/DriftPhysics/logs/`, one row per frame
- **Mark maneuver:** adds a tag to the active log, with a label
- **Dump handling:** writes the current car's handling memory to `scripts/DriftPhysics/dumps/`, for `tools/handling_dump.py`
- **Survey vanilla handling:** writes every vanilla vehicle's class, size, and handling values to a CSV file in the same folder
- **Edit handling:** changes the current car's handling until `reset`
- **Fill nitro:** refills the tank
- **Drift effects test:** holds debug options for DriftFX, such as viewing effects on demand
- **Start light trail trace:** writes each car's light trails and the replay's moves to `scripts/DriftPhysics/logs/`, one line per frame

Handling editor input, statements separated by `;`:

| Input | Change |
|---|---|
| `DriveBiasFront=0.3` | ScriptHookVDotNet `HandlingData` property, in memory units |
| `0x48=0.15`, `0x48:i=5`, `0x128:x=440010` | Float, integer, or hex at a `CHandlingData` offset |
| `v0x8A0=0.785` | Float at a vehicle offset |
| `wSteeringLimitMultiplier=1.25`, `w0x1C0=0.785` | Property or float of each steered wheel |
| `reset` | Restores every changed field |
| `respawn` | Replaces the car with a new one of the same model, mods, and colors |
