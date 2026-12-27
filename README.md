# GTAV-Mods

Mods for Grand Theft Auto V.

### Requirements (Legacy)

- GTA V Legacy, build 3725 or later
- ScriptHookV, with ASI loader
- ScriptHookVDotNet 3.7.0 nightly 206 or later; 3.6.0 won't work
- OpenIV with `OpenIV.asi`, for DriftPhysicsV's optional add-ons
- ReShade DX10/11/12 full, for Realistic Dashcam, custom shaders, and rain on screen

### Requirements (Enhanced)

- GTA V Enhanced, build 1.0.1158.13 or later
- ScriptHookV, with ASI loader
- ScriptHookVDotNet Enhanced 1.1.0.6 or later
- OpenRPF, and an RPF editor for Enhanced such as OpenIV Fix or CodeWalker v30_dev48, for DriftPhysicsV's optional add-ons
- ReShade DX10/11/12 full, for Realistic Dashcam, custom shaders, and rain on screen

## Installation

### From prebuilt package

Install the requirements, then download the latest [Release](https://github.com/KawaiiFiveO/GTAV-Mods/releases/latest) and follow the instructions in `readme.txt`.

### Build from source

Required: .NET SDK, .NET Framework 4.8 Developer Pack, ScriptHookVDotNet 3.7.0 nightly 206

To build, copy `GameDir.props.example` to `GameDir.props`, set `GameDir` to the folder with `ScriptHookVDotNet3.dll`, then run:

```
dotnet build DriftPhysicsV -c Release
```

To build and deploy to the game's `scripts/` folder, run `deploy.ps1`.

## Mods

### DriftPhysicsV

DriftPhysicsV overhauls the driving physics of GTA V and adds Need for Speed-style drifting.

The improvements apply to both vanilla and add-on vehicles. Per-vehicle profiles are fully customizable. See [DriftPhysicsV/README.md](DriftPhysicsV/README.md) for detailed info.

Optional features:

- Nitro system
- Manual transmission
- NFS Heat-style gauge
- DriftFX: cartoon-style car effects, inspired by NFS Unbound, Initial D, and Screamer
- Light trails for tail lights
- Car Camera: a custom camera that replaces the cinematic camera
- ReShade: Custom shaders and raindrops on the screen, Realistic Dashcam view with night shaders and wipers
- Replay system

**Not compatible:** Drive V, InversePower, RealisticNitro, other mods that change handling.

## Licenses

DriftPhysicsV - 0BSD  
LemonUI - MIT  
ReShade add-on API - BSD-3-Clause
