// DriftPhysicsV's shader, run by ReShade on the finished frame, or before the HUD by reshade-addon/: reads the bridge that DriftPhysicsV draws along the
// screen's top edge, paints over it, and draws the dash cam's effects: the fisheye, rain on the glass, taillight centers
// overexposed to white, and glare around bright lights; and, in any view, the looks and rain on the screen; with Debug >
// Render test's tests. The bridge's layout matches DriftPhysicsV/BridgeData.cs.

#include "ReShade.fxh"

namespace DriftPhysicsV
{
    // Width and height of a bridge block, px; and the bridge's version.
    static const int Block = 4;
    static const int Version = 5;
    static const int FlagTestBridge = 2;
    static const int FlagTestDrop = 4;
    static const int FlagFisheye = 8;
    static const int FlagEffects = 16;
    static const int FlagRain = 32;
    static const int FlagPlainGlass = 64;
    static const int FlagWipersMirrored = 128;
    // After the magic block: version, flags, and the drops' softness, then two-byte fields, high byte first.
    static const int ByteVersion = 0;
    static const int ByteFlags = 1;
    static const int ByteDropFocus = 2;
    static const int FieldRenderFov = 0;
    static const int FieldFisheyeFov = 1;
    static const int FieldDarkness = 2;
    static const int FieldLampClip = 3;
    static const int FieldGlare = 4;
    static const int FieldSpeed = 5;
    static const int FieldSideSpeed = 6;
    static const int FieldAccelForward = 7;
    static const int FieldAccelSide = 8;
    static const int FieldRain = 9;
    static const int FieldWiperPhase = 10;
    // Wiper mode running, as DriftPhysicsV's WiperSetting; 1 is Off.
    static const int FieldWiperMode = 11;
    static const int WiperModeOff = 1;
    static const int FieldFrameTime = 12;
    static const int FieldStampX = 13;
    static const int FieldCameraPitch = 17;
    // Night look's strength, 0 to 1; 0 with it off.
    static const int FieldNightLook = 18;
    // Looks' strengths, 0 to 1, and rain clouds' share of the night sky.
    static const int FieldClearDay = 19;
    static const int FieldRainyDay = 20;
    static const int FieldNight = 21;
    static const int FieldNightClouds = 22;
    // Rain on the screen, in ten-thousandths of a rain level.
    static const int FieldScreenRain = 23;
    static const int FieldLookFlags = 24;
    static const int LookFadedBlacks = 1;
    static const int LookTestHudMask = 2;
    static const int LookHudHidden = 4;
    // HUD's areas, 4 fields each, as shares of the screen: left, top, width, and height, of its solid panels, then of the
    // gauge.
    static const int FieldAreas = 25;
    static const int Panels = 4;
    static const int Fields = 45;
    static const int ByteRamp = 3 + 2 * Fields;
    static const int RampBytes = 256;

    // Glare: brightest channel where a pixel starts to glare, near clipping, so light sources glare and lit paint and
    // plates don't; star arms' length, in quarter-size texels, and their taps.
    static const float GlareFrom = 0.97;
    static const float StarLength = 24.0;
    static const int StarTaps = 12;
    // Overexposed lamp center's color, yellow-white as a camera's clipped red.
    static const float3 LampWhite = float3(1.0, 0.93, 0.82);
    // Rain: a grid of cells, each with at most one large drop, and a map of small water. Sizes are in shares of the
    // screen's height; speeds in screen shares per second.
    static const int CellsX = 64;
    static const int CellsY = 36;
    static const int SpecksX = 256;
    static const int SpecksY = 144;
    static const int FilmX = 512;
    static const int FilmY = 288;
    static const float Aspect = BUFFER_WIDTH * BUFFER_RCP_HEIGHT;
    // Drops landing per cell per second at full rain, and their radius; at a light rain level, new drops and specks are
    // smaller, down to LightSize times at none.
    static const float LandRate = 0.6;
    static const float LandMin = 0.002;
    static const float LandMax = 0.008;
    static const float LightSize = 0.45;
    // Radius above which a drop runs down, times its stickiness, 0.6 to 1.4, and its speed there; radius above which
    // braking, accelerating, and turning move it, also times its stickiness, and its speed per g. Each eases in up to
    // 1.5 and 2 times its radius.
    static const float RunRadius = 0.007;
    // Largest radius a drop holds before it breaks up; radius a running drop sheds per screen share it runs, and the
    // chance of a droplet left behind in each speck cell it passes.
    static const float MaxRadius = 0.02;
    static const float ShedRate = 0.012;
    static const float ShedChance = 0.35;
    // Streak behind a moving drop or speck: its length, as the distance moved in this time, s, and the most, in shares
    // of the screen's height.
    static const float TailTime = 0.04;
    static const float TailMost = 0.008;
    static const float RunSpeed = 0.15;
    // Rate the glass's wetter and drier stretches, which make a running drop surge and stall, drift past a drop,
    // rad/s; so a drop held by the airflow doesn't stay in a stall.
    static const float SurgeDrift = 2.0;
    // Running drop's side-to-side meander, at most, as a share of RunSpeed; each drop's share of it is its own, most
    // drops nearly straight.
    static const float Meander = 0.45;
    static const float InertiaRadius = 0.007;
    static const float InertiaSpeed = 0.3;
    // Airflow: speed it starts at and is full at, km/h; drops' speed up the glass at full; and the radius it starts to
    // move a drop at and moves it fully.
    static const float AirFrom = 20.0;
    static const float AirFull = 120.0;
    static const float AirSpeed = 0.6;
    static const float AirHold = 0.003;
    static const float AirRadius = 0.006;
    // Plain glass: the airflow's push on drops and specks, and specks landing, times Repellent's.
    static const float PlainAir = 0.3;
    static const float PlainSpecks = 2.0;
    // Wipers: two blades side by side on the glass, each turning about a pivot near its base, in the glass model's
    // place: pivots, m, across and up the glass from the point straight ahead of the camera; angles parked and at the top
    // of the sweep, deg, counterclockwise from pointing right; the blade's reach from its pivot, from and to, m; and the
    // blade's and the arm's half-widths, m.
    static const float2 WiperPivotA = float2(-0.6, -1.0);
    static const float2 WiperPivotB = float2(0.35, -1.1);
    static const float WiperParked = -10.0;
    static const float WiperTop = 105.0;
    static const float BladeFrom = 0.4;
    static const float BladeTo = 1.35;
    static const float BladeHalf = 0.015;
    static const float ArmHalf = 0.011;
    // Blade's and arm's height off the glass, m, which shows as width where the glass is seen at a low angle; and the
    // lens's aperture, m, for the blur of the blade out of focus, at DropFocus 0 and 1.
    static const float BladeHeight = 0.03;
    static const float ArmHeight = 0.022;
    static const float BladeApertureSharp = 0.0005;
    static const float BladeApertureSoft = 0.003;
    // Exposure's share of the frame by day and at night, for the blade's motion blur.
    static const float ShutterDay = 0.3;
    static const float ShutterNight = 1.0;
    static const float3 BladeColor = float3(0.02, 0.02, 0.022);
    static const float BladeShade = 0.92;
    // Smear the blades leave on wet glass: its thickness, 0 to 1; streaks from nicks in the rubber, at fixed distances
    // from the pivot, per m; its drying time, s, parked and at full airflow, longer where thicker; and how much it shows.
    static const float SmearAmount = 0.6;
    static const float SmearLines = 120.0;
    static const float SmearDry = 0.4;
    static const float SmearDryAir = 0.2;
    static const float SmearShow = 0.5;
    // Water a blade gathers, per second the glass went unwiped, at full rain, counting at most GatherMost s; the bead it
    // pushes ahead at most BeadWidth wide, m; and the water left at the top of the stroke, DepositGap past the blade's
    // edge, m, as a drop in DepositChance of the cells along it.
    static const float GatherRate = 0.25;
    static const float GatherMost = 6.0;
    static const float BeadWidth = 0.008;
    static const float DepositGap = 0.01;
    static const float DepositChance = 0.7;
    // Largest drop left at the top of the stroke, as a radius; LandMin with little water.
    static const float DepositMost = 0.006;
    // Gusts: speed they start at and are full at, km/h; the airflow's strength varied by up to this share, and pushed
    // sideways by up to this share of its speed.
    static const float GustFrom = 50.0;
    static const float GustFull = 100.0;
    static const float GustStrength = 0.25;
    static const float GustSide = 0.15;
    // Drops' joined field: how far a drop reaches, in its radii, and the field's value at a lone drop's edge. Drops
    // join into one within JoinReach times their radii's sum, on the glass, where two equal drops' fields first meet
    // past the edge value, at 1.17.
    static const float BlobReach = 1.5;
    static const float BlobEdge = (1.0 - 1.0 / (BlobReach * BlobReach)) * (1.0 - 1.0 / (BlobReach * BlobReach));
    static const float JoinReach = 1.2;
    // Speed, km/h, that doubles the rain landing on the glass, as it sweeps into the rain; most it multiplies by.
    static const float ImpactSpeed = 35.0;
    static const float ImpactMost = 3.0;
    // Drying: a drop's radius lost per second without rain; small water's drying time, s, parked and at full airflow.
    static const float DryRate = 0.0004;
    static const float FilmDry = 25.0;
    static const float FilmDryAir = 6.0;
    // Specks: landing per cell per second at full rain, their radius, the radius lost per second drying, and their
    // speed in airflow as a share of the drops', from none at SpeckMin's radius to full at SpeckMax's.
    static const float SpeckRate = 0.05;
    static const float SpeckMin = 0.0007;
    static const float SpeckMax = 0.0035;
    static const float SpeckDry = 0.00008;
    static const float SpeckAir = 0.6;
    // A drop is a strong lens: it shows a wide view of the scene, flipped, bent more toward its edge. Distance from its
    // middle that it shows, per unit of surface slope, and the most, in shares of the screen's height; how far above
    // its middle the view is centered.
    static const float DropSpan = 0.12;
    static const float DropSpanMost = 0.45;
    static const float DropLift = 0.06;
    // Brightness at a drop's edge, where the steep surface bends in light from the dark car; its share of the radius.
    static const float DropRim = 0.3;
    static const float DropRimWidth = 0.35;
    // Sky's reflection on a drop's upper side, as a share of the sky's brightness; its sharpness, sharp and soft.
    static const float DropShine = 0.9;
    static const float ShineSharp = 40.0;
    static const float ShineSoft = 10.0;
    // Drop just landed: spread flat to this many times its radius, easing to round with this time constant, s.
    static const float SplashSpread = 0.6;
    static const float SplashTime = 0.05;
    // Glass in front of the dash cam, with the camera level: rake from vertical, deg; distance ahead of the camera, m;
    // and curve across, as depth per m squared to the side, as it wraps toward the pillars. A drop's size and softness
    // follow its distance, and its shape the angle the glass is seen at through the lens, relative to the screen's
    // middle: size and softness from GlassMin to GlassMax times, and at most GlassSquash times as long as wide.
    static const float GlassRake = 60.0;
    static const float GlassDistance = 0.1;
    static const float GlassWrap = 0.3;
    static const float GlassMin = 0.3;
    static const float GlassMax = 1.5;
    static const float GlassSquash = 3.0;
    // Stamp's text, found by its contrast: reach to the picture around a stroke, as a share of the area's height; its
    // color; contrast left out as the picture's grain; and the least contrast counted as full.
    static const float StampReach = 0.15;
    static const float StampWhite = 0.94;
    static const float StampGrain = 0.06;
    static const float StampContrast = 0.2;
    // Stars: radius of the circle around a pixel, as a share of the screen's height, and how much brighter than all of it
    // a star is, from and whole from. Lights on far hills: brightness kept from, and whole from.
    static const float StarRing = 0.007;
    static const float StarFrom = 0.06;
    static const float StarTo = 0.16;
    static const float FarKeepFrom = 0.3;
    static const float FarKeepTo = 0.7;
    // Rain on the screen: a grid of cells, each with one drop at a time, at a new place each time it comes
    // back, every ScreenLandMin to ScreenLandMax s; the share of cells in use at rain level 1, and the least in any rain
    // from level ScreenLightRain, as Clearing's is 0.15; a drop's radius, as a share of the screen's height, and time on
    // the screen, s, from the smallest to the largest; the share of that time it fades over; and how far it slides down
    // before it stops, and how fast, 1/s, less at speed.
    static const int ScreenCellsX = 16;
    static const int ScreenCellsY = 9;
    static const float ScreenLandMin = 0.9;
    static const float ScreenLandMax = 1.7;
    static const float ScreenShare = 0.6;
    static const float ScreenShareLeast = 0.24;
    static const float ScreenLightRain = 0.1;
    static const float2 ScreenRadius = float2(0.004, 0.013);
    static const float2 ScreenLife = float2(0.35, 0.9);
    static const float ScreenFade = 0.3;
    static const float ScreenSlide = 0.010;
    static const float ScreenSlideRate = 4.0;
    // Speed toward the view, km/h, that quickens the drops, from and most; and how much sooner they're replaced then.
    static const float ScreenPaceFrom = 30.0;
    static const float ScreenPaceFull = 200.0;
    static const float ScreenPaceMost = 2.6;
    // Airflow over the lens, which carries the drops: outward from ScreenAhead, the place the car is headed, by this many
    // times their distance from it a second at ScreenFlowSpeed, km/h, toward the view, eased in from ScreenCalm to
    // ScreenWindy of the screen's height away; and sideways, in heights a second, for each km/h across the view. In a
    // corner, sideways too, for each g toward its inside.
    static const float2 ScreenAhead = float2(0.5, 0.45);
    static const float ScreenFlow = 0.75;
    static const float ScreenFlowSpeed = 315.0;
    static const float ScreenCalm = 0.05;
    static const float ScreenWindy = 0.35;
    static const float ScreenAcross = 0.005;
    static const float ScreenCorner = 0.08;
    // Sky's shine on a drop on the screen, as a multiple of DropShine.
    static const float ScreenShine = 0.35;
    // Looks: number of each, for Curves. Tone curves, 9 points each: brightness, the look's, and the curve's slope there.
    static const int LookClearDay = 0;
    static const int LookRainyDay = 1;
    static const int LookNight = 2;
    static const int CurvePoints = 9;
    static const float3 Curves[27] = {
        float3(0.000, 0.0000, 0.353), float3(0.157, 0.0554, 0.559), float3(0.247, 0.1534, 1.048),
        float3(0.447, 0.3534, 1.138), float3(0.540, 0.4720, 1.042), float3(0.643, 0.5625, 0.784),
        float3(0.745, 0.6450, 0.887), float3(0.920, 0.8080, 1.249), float3(1.000, 0.9440, 1.700),
        float3(0.000, 0.0000, 0.491), float3(0.110, 0.0540, 0.668), float3(0.160, 0.1005, 1.022),
        float3(0.230, 0.1810, 1.338), float3(0.290, 0.2760, 1.186), float3(0.415, 0.3876, 0.729),
        float3(0.540, 0.4910, 1.056), float3(0.760, 0.7880, 1.071), float3(1.000, 1.0000, 0.883),
        float3(0.000, 0.0000, 0.468), float3(0.055, 0.0258, 0.590), float3(0.080, 0.0442, 0.856),
        float3(0.130, 0.0975, 1.266), float3(0.176, 0.1689, 1.682), float3(0.224, 0.2571, 1.691),
        float3(0.360, 0.4640, 1.363), float3(0.570, 0.7195, 0.880), float3(1.000, 1.0000, 0.652)
    };
    // Rainy day: the frame's average brightness it aims at, how far a brighter frame is darkened toward it, and the time
    // the average is smoothed over, s.
    static const float MeterTarget = 0.38;
    static const float MeterShare = 0.55;
    static const float MeterMost = 1.8;
    static const float MeterTime = 2.0;
    // Black and white with faded blacks, as a recording's with video levels shown as full.
    static const float3 FadedBlack = float3(0.059, 0.057, 0.064);
    static const float3 FadedWhite = float3(0.915, 0.910, 0.925);
    // HUD, found by the frame's alpha: 1 in the scene, and lower where something drawn over it is see-through, by up to a
    // quarter for each layer. Solid parts are 1 too, and are found between see-through edges up to HudReach apart, in
    // shares of the screen's height. How much the drop from 1 counts for; alpha below HudLeast, in a game that leaves it
    // unset, isn't the HUD's. The mod's effects around the car, such as the aura, are marked too: none is looked for in
    // the screen's middle, HudClear's left, top, right, and bottom, eased over HudClearEdge, aside from the gauge's area.
    // Solid panels have no marks inside, and are known by their areas; PanelCorner is their corners' radius, as a share of
    // their height.
    static const float HudReach = 0.005;
    static const int HudTaps = 6;
    static const float HudGain = 6.0;
    static const float HudLeast = 0.3;
    static const float4 HudClear = float4(0.22, 0.21, 0.77, 0.84);
    static const float HudClearEdge = 0.02;
    static const float PanelCorner = 0.09;
    // 9-tap Gaussian's weights, middle first.
    static const float BlurWeights[5] = { 0.2270270, 0.1945946, 0.1216216, 0.0540541, 0.0162162 };

    texture CleanTex { Width = BUFFER_WIDTH; Height = BUFFER_HEIGHT; Format = RGBA8; };
    sampler Clean { Texture = CleanTex; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; };
    texture LensTex { Width = BUFFER_WIDTH; Height = BUFFER_HEIGHT; Format = RGBA8; };
    sampler Lens { Texture = LensTex; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; };
    // Quarter size: glare's light in RGB and clipped red in A; blurred across, then down, as the halo; and the stars.
    texture BrightTex { Width = BUFFER_WIDTH / 4; Height = BUFFER_HEIGHT / 4; Format = RGBA16F; };
    sampler Bright { Texture = BrightTex; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; };
    texture AcrossTex { Width = BUFFER_WIDTH / 4; Height = BUFFER_HEIGHT / 4; Format = RGBA16F; };
    sampler Across { Texture = AcrossTex; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; };
    texture HaloTex { Width = BUFFER_WIDTH / 4; Height = BUFFER_HEIGHT / 4; Format = RGBA16F; };
    sampler Halo { Texture = HaloTex; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; };
    texture StarTex { Width = BUFFER_WIDTH / 4; Height = BUFFER_HEIGHT / 4; Format = RGBA16F; };
    sampler Star { Texture = StarTex; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; };
    // Rain's state, kept from frame to frame, each with last frame's copy: drops, as position, radius, and stickiness;
    // their motion, as velocity and position before the last move; their flatness from landing, 1 to 0; specks, as
    // position, radius, and seed; and the thickness of the water left in trails and in the blades' smear.
    texture DropsTex { Width = CellsX; Height = CellsY; Format = RGBA32F; };
    sampler Drops { Texture = DropsTex; MagFilter = POINT; MinFilter = POINT; };
    texture MotionTex { Width = CellsX; Height = CellsY; Format = RGBA32F; };
    sampler Motion { Texture = MotionTex; MagFilter = POINT; MinFilter = POINT; };
    texture DropsLastTex { Width = CellsX; Height = CellsY; Format = RGBA32F; };
    sampler DropsLast { Texture = DropsLastTex; MagFilter = POINT; MinFilter = POINT; };
    texture MotionLastTex { Width = CellsX; Height = CellsY; Format = RGBA32F; };
    sampler MotionLast { Texture = MotionLastTex; MagFilter = POINT; MinFilter = POINT; };
    texture SplashTex { Width = CellsX; Height = CellsY; Format = R16F; };
    sampler Splash { Texture = SplashTex; MagFilter = POINT; MinFilter = POINT; };
    texture SplashLastTex { Width = CellsX; Height = CellsY; Format = R16F; };
    sampler SplashLast { Texture = SplashLastTex; MagFilter = POINT; MinFilter = POINT; };
    texture SpecksTex { Width = SpecksX; Height = SpecksY; Format = RGBA32F; };
    sampler Specks { Texture = SpecksTex; MagFilter = POINT; MinFilter = POINT; };
    texture SpecksLastTex { Width = SpecksX; Height = SpecksY; Format = RGBA32F; };
    sampler SpecksLast { Texture = SpecksLastTex; MagFilter = POINT; MinFilter = POINT; };
    // Game time, s, for the gusts; the wipers' place in their sweep, 0 parked to 1 at the top; their direction, 1 up and
    // -1 down; and the time they were parked before this stroke, s.
    texture ClockTex { Width = 1; Height = 1; Format = RGBA32F; };
    sampler Clock { Texture = ClockTex; MagFilter = POINT; MinFilter = POINT; };
    texture ClockLastTex { Width = 1; Height = 1; Format = RGBA32F; };
    sampler ClockLast { Texture = ClockLastTex; MagFilter = POINT; MinFilter = POINT; };
    texture FilmTex { Width = FilmX; Height = FilmY; Format = RG16F; };
    sampler Film { Texture = FilmTex; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; };
    texture FilmLastTex { Width = FilmX; Height = FilmY; Format = RG16F; };
    sampler FilmLast { Texture = FilmLastTex; MagFilter = POINT; MinFilter = POINT; };
    // Quarter size: the frame blurred, seen through drops and haze.
    texture SceneAcrossTex { Width = BUFFER_WIDTH / 4; Height = BUFFER_HEIGHT / 4; Format = RGBA16F; };
    sampler SceneAcross { Texture = SceneAcrossTex; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; };
    texture SceneBlurTex { Width = BUFFER_WIDTH / 4; Height = BUFFER_HEIGHT / 4; Format = RGBA16F; };
    sampler SceneBlur { Texture = SceneBlurTex; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; };
    // Frame with the water on the glass.
    texture WetTex { Width = BUFFER_WIDTH; Height = BUFFER_HEIGHT; Format = RGBA8; };
    sampler Wet { Texture = WetTex; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; };

    // Rain on the screen's time, s, which runs faster at speed.
    texture ScreenClockTex { Width = 1; Height = 1; Format = R32F; };
    sampler ScreenClock { Texture = ScreenClockTex; MagFilter = POINT; MinFilter = POINT; };
    texture ScreenClockLastTex { Width = 1; Height = 1; Format = R32F; };
    sampler ScreenClockLast { Texture = ScreenClockLastTex; MagFilter = POINT; MinFilter = POINT; };
    // Rain on the screen: each cell's drop's place, in shares of the screen, and its turn.
    texture ScreenPlacesTex { Width = ScreenCellsX; Height = ScreenCellsY; Format = RGBA32F; };
    sampler ScreenPlaces { Texture = ScreenPlacesTex; MagFilter = POINT; MinFilter = POINT; };
    texture ScreenPlacesLastTex { Width = ScreenCellsX; Height = ScreenCellsY; Format = RGBA32F; };
    sampler ScreenPlacesLast { Texture = ScreenPlacesLastTex; MagFilter = POINT; MinFilter = POINT; };
    // Rainy day look's meter: the frame's average brightness, smoothed; 0 with the look off.
    texture MeterTex { Width = 1; Height = 1; Format = R32F; };
    sampler Meter { Texture = MeterTex; MagFilter = POINT; MinFilter = POINT; };
    texture MeterLastTex { Width = 1; Height = 1; Format = R32F; };
    sampler MeterLast { Texture = MeterLastTex; MagFilter = POINT; MinFilter = POINT; };

    // Flash debug's counts and last values; see PS_Flash.
    texture FlashTex { Width = 3; Height = 1; Format = RGBA32F; };
    sampler Flash { Texture = FlashTex; MagFilter = POINT; MinFilter = POINT; };
    texture FlashLastTex { Width = 3; Height = 1; Format = RGBA32F; };
    sampler FlashLast { Texture = FlashLastTex; MagFilter = POINT; MinFilter = POINT; };

    // HUD's areas, a texel each, read from the bridge once a frame.
    texture AreasTex { Width = 5; Height = 1; Format = RGBA32F; };
    sampler Areas { Texture = AreasTex; MagFilter = POINT; MinFilter = POINT; };
    // Half size: what's drawn over the scene, 0 to 1.
    texture HudAcrossTex { Width = BUFFER_WIDTH / 2; Height = BUFFER_HEIGHT / 2; Format = R8; };
    sampler HudAcross { Texture = HudAcrossTex; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; };
    texture HudTex { Width = BUFFER_WIDTH / 2; Height = BUFFER_HEIGHT / 2; Format = R8; };
    sampler Hud { Texture = HudTex; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; };

    uniform int FrameCount < source = "framecount"; >;
    // Time since the last frame, ms.
    uniform float FrameTime < source = "frametime"; >;
    // In ReShade's settings for the effect: specks tinted red, large drops green, places where a drop past the search
    // around a pixel would reach magenta, and the drops' grid cyan; each drop's middle from yellow when small to red at
    // MaxRadius, with a blue line to where it moves in a quarter second; the left wiper red and the right blue, by
    // cover, each arm darker; and the blades' smear yellow.
    uniform bool DebugWater < ui_category = "Debug"; ui_label = "Water debug"; > = false;
    // Night sky: darkened by SkyDarken with the night look at full strength, aside from the moon, from MoonFrom's
    // brightness and whole from MoonTo's, and stars; and what's far away by FarDarken, from FarFrom to FarTo in ReShade's
    // linearized depth, as unlit hills, aside from their lights. Sky debug tints the sky magenta and the far darkening
    // blue, or the whole frame red where the depth buffer reads as sky at the screen's bottom edge and the darkening is
    // off.
    uniform float SkyDarken < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_category = "Dash cam night look"; ui_label = "Night sky darkening"; > = 0.85;
    uniform float FarDarken < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_category = "Dash cam night look"; ui_label = "Night far darkening"; > = 0.8;
    uniform float FarFrom < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_category = "Dash cam night look"; ui_label = "Night far darkening from depth"; > = 0.6;
    uniform float FarTo < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_category = "Dash cam night look"; ui_label = "Night far darkening full at depth"; > = 0.85;
    uniform float MoonFrom < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_category = "Moon"; ui_label = "Moon: brighter than"; ui_tooltip = "Lower if the moon looks dim, higher if moonlit clouds stand out."; > = 0.56;
    uniform float MoonTo < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_category = "Moon"; ui_label = "Moon: whole from"; > = 0.72;
    // Counts what can make the picture flash; and looks as if there were no depth.
    uniform bool DebugFlash < ui_category = "Debug"; ui_label = "Flash debug"; ui_tooltip = "1: frames. 2: without the mod's values. 3: without depth. 4: the look jumped. 5: the sky's size jumped. 6: the picture's brightness jumped."; > = false;
    uniform bool DebugNoDepth < ui_category = "Debug"; ui_label = "Without depth"; > = false;
    uniform bool DebugSky < ui_category = "Debug"; ui_label = "Sky debug"; > = false;
    // In the looks, what's far away takes the sky's change by its distance, whole from HazeTo in ReShade's linearized depth, so
    // haze over the sea and hills has no edge at the horizon. Sky debug tints it yellow.
    uniform float HazeFrom < ui_type = "slider"; ui_min = 0.8; ui_max = 1.0; ui_step = 0.001; ui_category = "Horizon"; ui_label = "Haze as the sky from depth"; > = 0.95;
    uniform float HazeTo < ui_type = "slider"; ui_min = 0.8; ui_max = 1.0; ui_step = 0.001; ui_category = "Horizon"; ui_label = "Haze as the sky whole at depth"; > = 0.985;
#if __RENDERER__ >= 0xc000 && __RENDERER__ < 0x10000
    // Direct3D 12, Enhanced: its picture is about a third darker than Legacy's, which the looks are made on.
    uniform float EnhancedMatch < ui_type = "slider"; ui_min = 0.0; ui_max = 1.5; ui_category = "Enhanced"; ui_label = "Brighter before the looks"; ui_tooltip = "Higher for brighter shadows in the Palm City looks."; > = 1.0;
#else
    static const float EnhancedMatch = 0.0;
#endif
    // The game's lens stretches the picture and not the depth buffer; measured with Sky debug, in the driving camera.
    uniform float LensStretch < ui_type = "slider"; ui_min = -0.1; ui_max = 0.1; ui_step = 0.001; ui_category = "Horizon"; ui_label = "Lens"; ui_tooltip = "Lines the depth up with the picture, for no outlines around trees at the sides of the screen."; > = -0.05;
    uniform float ScreenDriftScale < ui_type = "slider"; ui_min = 0.0; ui_max = 2.0; ui_category = "Rain on screen"; ui_label = "Drift at speed"; ui_tooltip = "How fast drops move outward as you drive fast."; > = 1.0;
    uniform float ScreenPushScale < ui_type = "slider"; ui_min = 0.0; ui_max = 2.0; ui_category = "Rain on screen"; ui_label = "Push in corners and slides"; ui_tooltip = "How fast drops move sideways."; > = 1.0;
    uniform float HudKeep < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_category = "HUD"; ui_label = "Keep the HUD's colors"; ui_tooltip = "The HUD's text, lines, and solid panels are left out of the looks."; > = 1.0;
    // Looks: brightness; contrast, as a share of the tone curve; saturation; tint, as a multiple of the color added; the
    // sky's change; and darker corners. Night also has how far orange light goes to white, and how much a clear night's
    // sky, and hills in front of it, are darkened.
    uniform float ClearBrightness < ui_type = "slider"; ui_min = 0.5; ui_max = 1.5; ui_category = "Palm City (Clear day)"; ui_label = "Brightness"; > = 1.0;
    uniform float ClearContrast < ui_type = "slider"; ui_min = 0.0; ui_max = 1.5; ui_category = "Palm City (Clear day)"; ui_label = "Contrast"; > = 1.0;
    uniform float ClearSaturation < ui_type = "slider"; ui_min = 0.0; ui_max = 2.0; ui_category = "Palm City (Clear day)"; ui_label = "Saturation"; > = 1.12;
    uniform float ClearTint < ui_type = "slider"; ui_min = 0.0; ui_max = 2.0; ui_category = "Palm City (Clear day)"; ui_label = "Tint"; > = 1.0;
    uniform float ClearSky < ui_type = "slider"; ui_min = 0.0; ui_max = 2.0; ui_category = "Palm City (Clear day)"; ui_label = "Blue sky"; > = 1.0;
    uniform float ClearCorners < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_category = "Palm City (Clear day)"; ui_label = "Darker corners"; > = 0.38;
    uniform float RainyBrightness < ui_type = "slider"; ui_min = 0.5; ui_max = 1.5; ui_category = "Palm City (Rainy day)"; ui_label = "Brightness"; > = 1.0;
    uniform float RainyContrast < ui_type = "slider"; ui_min = 0.0; ui_max = 1.5; ui_category = "Palm City (Rainy day)"; ui_label = "Contrast"; > = 1.0;
    uniform float RainySaturation < ui_type = "slider"; ui_min = 0.0; ui_max = 2.0; ui_category = "Palm City (Rainy day)"; ui_label = "Saturation"; > = 0.85;
    uniform float RainyTint < ui_type = "slider"; ui_min = 0.0; ui_max = 2.0; ui_category = "Palm City (Rainy day)"; ui_label = "Tint"; > = 1.0;
    uniform float RainySky < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_category = "Palm City (Rainy day)"; ui_label = "Sky tint"; > = 0.8;
    uniform float RainyCorners < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_category = "Palm City (Rainy day)"; ui_label = "Darker corners"; > = 0.3;
    uniform float NightBrightness < ui_type = "slider"; ui_min = 0.5; ui_max = 1.5; ui_category = "Palm City (Night)"; ui_label = "Brightness"; > = 1.0;
    uniform float NightContrast < ui_type = "slider"; ui_min = 0.0; ui_max = 1.5; ui_category = "Palm City (Night)"; ui_label = "Contrast"; > = 1.0;
    uniform float NightSaturation < ui_type = "slider"; ui_min = 0.0; ui_max = 2.0; ui_category = "Palm City (Night)"; ui_label = "Saturation"; > = 0.95;
    uniform float NightTint < ui_type = "slider"; ui_min = 0.0; ui_max = 2.0; ui_category = "Palm City (Night)"; ui_label = "Tint"; > = 1.0;
    uniform float NightLamps < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_category = "Palm City (Night)"; ui_label = "Orange light to white"; > = 0.9;
    uniform float NightSky < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_category = "Palm City (Night)"; ui_label = "Sky tint"; > = 0.85;
    uniform float NightSkyDark < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_category = "Palm City (Night)"; ui_label = "Clear sky darkening"; > = 0.72;
    uniform float NightHillsDark < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_category = "Palm City (Night)"; ui_label = "Clear night far darkening"; > = 0.35;
    uniform float NightCorners < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_category = "Palm City (Night)"; ui_label = "Darker corners"; > = 0.3;

    float3 BlockColor(int i)
    {
        return tex2Dfetch(ReShade::BackBuffer, int2(i * Block + Block / 2, Block / 2)).rgb;
    }

    bool Present()
    {
        int3 magic = int3(round(BlockColor(0) * 255.0));
        return all(magic == int3(0xE3, 0x3B, 0x94));
    }

    // Byte k after the magic block.
    int Byte(int k)
    {
        float3 c = BlockColor(1 + k / 3);
        int channel = k % 3;
        return int(round((channel == 0 ? c.r : channel == 1 ? c.g : c.b) * 255.0));
    }

    int Field(int i)
    {
        return Byte(3 + 2 * i) * 256 + Byte(4 + 2 * i);
    }

    float Hundredths(int i)
    {
        return Field(i) / 100.0;
    }

    float Share(int i)
    {
        return Field(i) / 65535.0;
    }

    // Signed field, from 32768 for 0, over scale.
    float Signed(int i, float scale)
    {
        return (Field(i) - 32768) / scale;
    }

    // Stamp's area: left, top, width, and height in shares of the screen; width 0 for none, 1 for a strip, and less for
    // text over the picture.
    float4 StampArea()
    {
        return float4(Share(FieldStampX), Share(FieldStampX + 1), Share(FieldStampX + 2), Share(FieldStampX + 3));
    }

    bool InStamp(float2 uv, float4 stamp)
    {
        return stamp.z > 0.0 && all(uv >= stamp.xy) && all(uv <= stamp.xy + stamp.zw);
    }

    bool InStrip(float2 uv, float4 stamp)
    {
        return stamp.z >= 1.0 && InStamp(uv, stamp);
    }

    // Whether there's a bridge of this version.
    bool Ready()
    {
        return Present() && Byte(ByteVersion) == Version;
    }

    int Flags()
    {
        return Ready() ? Byte(ByteFlags) : 0;
    }

    // Blocks the bridge covers, the magic block included.
    int Blocks(int flags)
    {
        int bytes = ByteRamp + ((flags & FlagTestBridge) != 0 ? RampBytes : 0);
        return 1 + (bytes + 2) / 3;
    }

    float4 PS_Areas(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        int i = FieldAreas + 4 * int(pos.x);
        return Ready() ? float4(Share(i), Share(i + 1), Share(i + 2), Share(i + 3)) : float4(0.0, 0.0, 0.0, 0.0);
    }

    // Cover of the HUD's solid panels at a place on the screen, 0 to 1, with their edges blended over a pixel.
    float PanelAt(float2 uv)
    {
        float cover = 0.0;
        [unroll]
        for (int i = 0; i < Panels; i++)
        {
            float4 area = tex2Dfetch(Areas, int2(i, 0));
            float radius = PanelCorner * area.w;
            float2 past = abs(uv - area.xy - 0.5 * area.zw) * float2(Aspect, 1.0) - 0.5 * area.zw * float2(Aspect, 1.0) + radius;
            float outside = length(max(past, 0.0)) + min(max(past.x, past.y), 0.0) - radius;
            cover = max(cover, area.z > 0.0 ? saturate(0.5 - outside * BUFFER_HEIGHT) : 0.0);
        }
        return cover;
    }

    // Frame with the bridge painted over by the row below it.
    // Linearized depth at a place in the picture.
    float SceneDepth(float2 uv)
    {
        float2 p = (uv - 0.5) * float2(1.0 / Aspect, 1.0);
        return ReShade::GetLinearizedDepth(0.5 + (uv - 0.5) * (1.0 + LensStretch * dot(p, p)));
    }

    // The sky is the only thing at the depth buffer's far end; terrain 10 km away still reads below it.
    bool IsSky(float2 uv)
    {
        return SceneDepth(uv) > 0.9999;
    }

    // Sky's cover at a pixel, 0 to 1: its share over 5x5 pixels, sampled 2 px apart, doubled, so pixels next to the sky,
    // which anti-aliasing blends with it, are darkened with it.
    float SkyCover(float2 uv)
    {
        float cover = 0.0;
        [unroll]
        for (int y = -1; y <= 1; y++)
        {
            [unroll]
            for (int x = -1; x <= 1; x++)
            {
                cover += IsSky(uv + float2(x, y) * 2.0 * BUFFER_PIXEL_SIZE) ? 1.0 : 0.0;
            }
        }
        return saturate(cover / 9.0 * 2.0);
    }

    // Whether the depth buffer works: the bottom edge, the car or the road, isn't sky.
    bool DepthWorks()
    {
        return !DebugNoDepth && !IsSky(float2(0.2, 0.97)) && !IsSky(float2(0.5, 0.97)) && !IsSky(float2(0.8, 0.97));
    }

    float Luma(float3 c)
    {
        return dot(c, float3(0.2126, 0.7152, 0.0722));
    }

    // Brightness at Legacy's level, from Enhanced's; black stays black.
    float Matched(float x)
    {
        float lifted = 1.0 - pow(saturate(1.0 - x), 1.28) + 0.02 * (1.0 - x) * smoothstep(0.0, 0.05, x);
        return EnhancedMatch > 0.0 ? lerp(x, lifted, EnhancedMatch) : x;
    }

    float3 Matched(float3 c)
    {
        // Vivid colors go by their brightest channel, so the drift effects, as bright as on Legacy, keep theirs.
        float top = max(c.r, max(c.g, c.b));
        float vivid = smoothstep(0.45, 0.8, (top - min(c.r, min(c.g, c.b))) / max(top, 0.001));
        float bright = lerp(Luma(c), top, vivid);
        return EnhancedMatch > 0.0 ? saturate(c * (Matched(bright) / max(bright, 0.001))) : c;
    }

    // Whether a pixel of the sky, of this luma, is the moon or a star, 0 to 1. Moonlit clouds are dimmer than the moon,
    // and next to a pixel of cloud is another as bright; only a star is brighter than the whole circle around it. The
    // circle is all sky, as sky in a gap between leaves is brighter than them too. at is the pixel's place for its depth.
    float SkyLight(sampler s, float2 uv, float2 at, float luma)
    {
        float around = 0.0;
        [unroll]
        for (int k = 0; k < 8; k++)
        {
            float2 offset = float2(cos(k * 0.785398), sin(k * 0.785398)) * StarRing / float2(Aspect, 1.0);
            around = max(around, IsSky(at + offset) ? Matched(Luma(tex2Dlod(s, float4(uv + offset, 0.0, 0.0)).rgb)) : 1.0);
        }
        luma = Matched(luma);
        return max(smoothstep(MoonFrom, max(MoonTo, MoonFrom + 0.01), luma), smoothstep(StarFrom, StarTo, luma - around));
    }

    // The night sky and what's far away darkened, in the night look's views, with their lights and the HUD's panels kept.
    float3 DarkSky(float2 uv, float3 color)
    {
        if (!Present() || (Flags() & FlagEffects) == 0)
        {
            return color;
        }
        if (!DepthWorks())
        {
            return DebugSky ? lerp(color, float3(1.0, 0.0, 0.0), 0.3) : color;
        }
        float cover = SkyCover(uv);
        float far = smoothstep(FarFrom, max(FarTo, FarFrom + 0.001), SceneDepth(uv)) * (1.0 - cover);
        if (cover <= 0.0 && far <= 0.0)
        {
            return color;
        }
        float luma = Luma(color);
        float sky = SkyDarken * cover * (1.0 - SkyLight(ReShade::BackBuffer, uv, uv, luma));
        float hills = FarDarken * far * (1.0 - smoothstep(FarKeepFrom, FarKeepTo, luma));
        color *= 1.0 - (sky + hills) * Share(FieldNightLook) * (1.0 - PanelAt(uv));
        if (DebugSky)
        {
            color = lerp(color, float3(0.0, 0.3, 1.0), 0.5 * far);
            color = lerp(color, float3(1.0, 0.0, 1.0), 0.5 * cover);
        }
        return color;
    }

    float4 PS_Clean(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        int2 p = int2(pos.xy);
        if (p.y < Block && Present() && p.x < Blocks(Flags()) * Block)
        {
            return tex2Dfetch(ReShade::BackBuffer, int2(p.x, Block));
        }
        float4 color = tex2Dfetch(ReShade::BackBuffer, p);
        return float4(DarkSky(uv, color.rgb), color.a);
    }

    // Place in the rectilinear frame, rendered at renderFov vertically, for a place in an equidistant fisheye of
    // fisheyeFov across the frame's width; false past the frame's edge.
    bool FisheyeSource(float2 uv, float renderFov, float fisheyeFov, out float2 source)
    {
        float2 size = BUFFER_SCREEN_SIZE;
        float2 p = (uv - 0.5) * size;
        float r = length(p);
        float theta = r * radians(fisheyeFov) / size.x;
        float focal = 0.5 * size.y / tan(radians(renderFov) * 0.5);
        float reach = focal * tan(min(theta, radians(89.0)));
        source = (r > 0.0 ? p * (reach / r) : float2(0.0, 0.0)) / size + 0.5;
        return theta < radians(89.0) && all(source >= 0.0) && all(source <= 1.0);
    }

    // Catmull-Rom over 4x4 texels in 9 bilinear taps: sharper than bilinear where the fisheye enlarges the frame's middle.
    float3 SharpClean(float2 uv)
    {
        float2 size = BUFFER_SCREEN_SIZE;
        float2 at = uv * size;
        float2 t1 = floor(at - 0.5) + 0.5;
        float2 f = at - t1;
        float2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f));
        float2 w1 = 1.0 + f * f * (-2.5 + 1.5 * f);
        float2 w2 = f * (0.5 + f * (2.0 - 1.5 * f));
        float2 w3 = f * f * (-0.5 + 0.5 * f);
        float2 w12 = w1 + w2;
        float2 t0 = (t1 - 1.0) / size;
        float2 t3 = (t1 + 2.0) / size;
        float2 t12 = (t1 + w2 / w12) / size;
        float3 c = 0.0;
        c += tex2Dlod(Clean, float4(t0.x, t0.y, 0.0, 0.0)).rgb * w0.x * w0.y;
        c += tex2Dlod(Clean, float4(t12.x, t0.y, 0.0, 0.0)).rgb * w12.x * w0.y;
        c += tex2Dlod(Clean, float4(t3.x, t0.y, 0.0, 0.0)).rgb * w3.x * w0.y;
        c += tex2Dlod(Clean, float4(t0.x, t12.y, 0.0, 0.0)).rgb * w0.x * w12.y;
        c += tex2Dlod(Clean, float4(t12.x, t12.y, 0.0, 0.0)).rgb * w12.x * w12.y;
        c += tex2Dlod(Clean, float4(t3.x, t12.y, 0.0, 0.0)).rgb * w3.x * w12.y;
        c += tex2Dlod(Clean, float4(t0.x, t3.y, 0.0, 0.0)).rgb * w0.x * w3.y;
        c += tex2Dlod(Clean, float4(t12.x, t3.y, 0.0, 0.0)).rgb * w12.x * w3.y;
        c += tex2Dlod(Clean, float4(t3.x, t3.y, 0.0, 0.0)).rgb * w3.x * w3.y;
        return saturate(c);
    }

    // Frame through the lens: curved with the fisheye on, as it is with it off.
    float4 PS_Lens(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float renderFov = Hundredths(FieldRenderFov);
        float fisheyeFov = Hundredths(FieldFisheyeFov);
        if ((Flags() & FlagFisheye) != 0 && renderFov > 1.0 && fisheyeFov > 1.0)
        {
            // The stamp's strip, kept flat.
            if (InStrip(uv, StampArea()))
            {
                return tex2Dfetch(Clean, int2(pos.xy));
            }
            float2 source;
            return FisheyeSource(uv, renderFov, fisheyeFov, source) ? float4(SharpClean(source), 1.0) : float4(0.0, 0.0, 0.0, 1.0);
        }
        return tex2Dfetch(Clean, int2(pos.xy));
    }

    // Stamp text's cover at a pixel in its area, 0 to 1: how far the pixel is from the darkest around it toward the text's
    // color. Strokes are thin and near white, so larger bright parts of the picture are left out.
    float StampText(int2 p, float4 stamp)
    {
        float3 c = tex2Dfetch(Lens, p).rgb;
        float own = min(c.r, min(c.g, c.b));
        float dark = own;
        float reach = stamp.w * BUFFER_HEIGHT * StampReach;
        [unroll]
        for (int ring = 1; ring <= 2; ring++)
        {
            int d = max(1, int(round(reach * 0.5 * ring)));
            [unroll]
            for (int y = -1; y <= 1; y++)
            {
                [unroll]
                for (int x = -1; x <= 1; x++)
                {
                    int2 at = clamp(p + int2(x, y) * d, int2(0, 0), int2(BUFFER_WIDTH - 1, BUFFER_HEIGHT - 1));
                    c = tex2Dfetch(Lens, at).rgb;
                    dark = min(dark, min(c.r, min(c.g, c.b)));
                }
            }
        }
        return saturate((own - dark - StampGrain) / max(StampWhite - dark - StampGrain, StampContrast));
    }

    // Clipped red: 1 where red is at the top and well above green and blue.
    float ClippedRed(float3 c)
    {
        return saturate((c.r - 0.95) / 0.04) * saturate((c.r - max(c.g, c.b) - 0.25) / 0.25);
    }

    // Share of clipped red within about 7x7 pixels, at full size: 1 inside a lamp, falling off over its rim.
    float ClippedShare(float2 uv)
    {
        float2 px = BUFFER_PIXEL_SIZE * 1.5;
        float sum = 0.0;
        for (int y = -2; y <= 2; y++)
        {
            for (int x = -2; x <= 2; x++)
            {
                sum += ClippedRed(tex2Dlod(Wet, float4(uv + px * float2(x, y), 0.0, 0.0)).rgb);
            }
        }
        return sum / 25.0;
    }

    // Glare's light and clipped red, averaged over 4x4 pixels by four linear taps.
    float4 PS_Bright(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if ((Flags() & FlagEffects) == 0)
        {
            return float4(0.0, 0.0, 0.0, 0.0);
        }
        float2 px = BUFFER_PIXEL_SIZE;
        float4 sum = float4(0.0, 0.0, 0.0, 0.0);
        for (int i = 0; i < 4; i++)
        {
            float2 offset = float2(i % 2 == 0 ? -px.x : px.x, i < 2 ? -px.y : px.y);
            float3 c = tex2D(Wet, uv + offset).rgb;
            float peak = max(c.r, max(c.g, c.b));
            float glare = saturate((peak - GlareFrom) / (1.0 - GlareFrom));
            sum += float4(c * glare, ClippedRed(c));
        }
        return sum / 4.0;
    }

    // 9-tap Gaussian along one axis, 1.5 texels apart.
    float4 Blur(sampler s, float2 uv, float2 axis)
    {
        float2 stride = axis * 1.5 * BUFFER_PIXEL_SIZE * 4.0;
        float4 sum = tex2D(s, uv) * BlurWeights[0];
        for (int i = 1; i < 5; i++)
        {
            sum += (tex2D(s, uv + stride * i) + tex2D(s, uv - stride * i)) * BlurWeights[i];
        }
        return sum;
    }

    float4 PS_Across(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if ((Flags() & FlagEffects) == 0)
        {
            return float4(0.0, 0.0, 0.0, 0.0);
        }
        return Blur(Bright, uv, float2(1.0, 0.0));
    }

    float4 PS_Halo(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if ((Flags() & FlagEffects) == 0)
        {
            return float4(0.0, 0.0, 0.0, 0.0);
        }
        return Blur(Across, uv, float2(0.0, 1.0));
    }

    // Starburst: six arms, as from a six-bladed aperture, fading along their length.
    float4 PS_Star(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if ((Flags() & FlagEffects) == 0)
        {
            return float4(0.0, 0.0, 0.0, 0.0);
        }
        float2 texel = BUFFER_PIXEL_SIZE * 4.0;
        float3 sum = float3(0.0, 0.0, 0.0);
        for (int arm = 0; arm < 3; arm++)
        {
            float angle = radians(15.0 + 60.0 * arm);
            float2 dir = float2(cos(angle), sin(angle)) * texel * (StarLength / StarTaps);
            for (int t = 1; t <= StarTaps; t++)
            {
                float fade = 1.0 - float(t) / float(StarTaps + 1);
                fade *= fade;
                sum += (tex2D(Bright, uv + dir * t).rgb + tex2D(Bright, uv - dir * t).rgb) * fade;
            }
        }
        return float4(sum / StarTaps, 1.0);
    }

    // Random number from 0 to 1 for a place and a salt, the same each frame.
    float Hash(int2 at, int salt)
    {
        uint x = uint(at.x + 4096) * 1973u + uint(at.y + 4096) * 9277u + uint(salt) * 104729u;
        x ^= x >> 16;
        x *= 2146121005u;
        x ^= x >> 15;
        x *= 2221713035u;
        x ^= x >> 16;
        return float(x) / 4294967295.0;
    }

    // Smooth noise from 0 to 1, about one feature per unit of p.
    float Patches(float2 p)
    {
        int2 i = int2(floor(p));
        float2 f = frac(p);
        f = f * f * (3.0 - 2.0 * f);
        float a = lerp(Hash(i, 20), Hash(i + int2(1, 0), 20), f.x);
        float b = lerp(Hash(i + int2(0, 1), 20), Hash(i + int2(1, 1), 20), f.x);
        return lerp(a, b, f.y);
    }

    // Rain landing on the glass, as a multiple of parked: more with speed. Patches make it uneven over the glass.
    float Impact(float2 uv)
    {
        float speed = length(float2(Hundredths(FieldSpeed), Signed(FieldSideSpeed, 100.0)));
        float drift = FrameCount * 0.0003;
        float patch = 0.65 * Patches(uv * 3.0 + float2(drift, 0.0)) + 0.35 * Patches(uv * 9.0 - float2(0.0, drift * 2.0));
        return min(1.0 + speed / ImpactSpeed, ImpactMost) * (0.05 + 2.0 * smoothstep(0.25, 0.75, patch));
    }

    // Sideways airflow, screen shares per second: the car moving right blows water left.
    float SideAir()
    {
        return -Signed(FieldSideSpeed, 100.0) / AirFull * AirSpeed;
    }

    // Distance from a drop's outline in its radii, where 1 is its edge: a wobbly circle by its seed, 0 to 1, drawn out
    // along tail, the way back along its motion, and tapering there into a streak.
    float Shape(float2 offset, float radius, float seed, float2 tail)
    {
        float length2 = dot(tail, tail);
        float t = length2 > 1e-10 ? saturate(dot(offset, tail) / length2) : 0.0;
        float2 rel = offset - tail * t;
        // Narrowing to 0.6 of the radius at the streak's end, in proportion up to a streak of two radii; faster
        // narrowing cuts a step into a slow drop's sides.
        float size = radius * (1.0 - 0.4 * saturate(sqrt(length2) / (2.0 * radius)) * t);
        // Past the widest wobble's reach: outside, without the trigonometry.
        if (length(rel) > size * 1.9)
        {
            return 2.0;
        }
        float angle = atan2(rel.y, rel.x);
        float phase = seed * 61.7;
        // Low harmonics only, small enough that the outline never bends inward.
        float wobble = 1.0 + 0.10 * sin(2.0 * angle + phase) + 0.04 * sin(3.0 * angle + phase * 2.3);
        return length(rel) / (size * wobble);
    }

    // Streak behind something moving at velocity, in shares of the screen's height, with the screen's aspect.
    float2 Tail(float2 velocity)
    {
        float2 tail = -velocity * float2(Aspect, 1.0) * TailTime;
        float most = length(tail);
        return most > TailMost ? tail * (TailMost / most) : tail;
    }

    bool Plain()
    {
        return (Flags() & FlagPlainGlass) != 0;
    }

    // Stick and slip: 0.15 to 2 times the speed by place on the glass, as a small drop catches and lets go. On plain
    // glass, held in most places and moving in short bursts.
    float Jerk(float2 place, float seed)
    {
        float wave = 0.5 + 0.5 * sin(place.x * 53.0 + place.y * 71.0 + seed * 40.0);
        return Plain() ? 2.5 * smoothstep(0.55, 0.62, wave) : 0.15 + 1.85 * smoothstep(0.35, 0.75, wave);
    }

    // Random number from -1 to 1 for a whole number.
    float Hash1(float n)
    {
        uint x = uint(int(n) + 100000) * 2654435761u;
        x ^= x >> 15;
        x *= 2246822519u;
        x ^= x >> 13;
        return float(x) / 4294967295.0 * 2.0 - 1.0;
    }

    // Smooth noise from -1 to 1, changing about once per unit of t.
    float Noise1(float t)
    {
        float i = floor(t);
        float f = t - i;
        return lerp(Hash1(i), Hash1(i + 1.0), f * f * (3.0 - 2.0 * f));
    }

    // Gust at a place on the glass: the airflow's strength change, as a share, and its sideways push, as a share of its
    // speed. Mostly the same over the glass, with fronts sweeping across it.
    float2 Gust(float2 place)
    {
        float t = tex2Dfetch(Clock, int2(0, 0)).x;
        float share = smoothstep(GustFrom, GustFull, Hundredths(FieldSpeed));
        float whole = (Noise1(t * 0.6) + 0.5 * Noise1(t * 1.7 + 31.0)) / 1.5;
        float front = Noise1(t * 0.9 + place.x * 3.0 + place.y * 2.0 + 77.0);
        float across = (Noise1(t * 0.45 + 13.0) + 0.5 * Noise1(t * 1.3 + 59.0)) / 1.5;
        return share * float2(GustStrength * (0.7 * whole + 0.3 * front), GustSide * across);
    }

    // Airflow's velocity at a place on the glass, at full share, with its gust: up the glass and out from the middle.
    float2 AirAt(float2 place)
    {
        float2 gust = Gust(place);
        return AirSpeed * ((1.0 + gust.x) * float2(place.x - 0.5, -1.0) + float2(gust.y, 0.0));
    }

    // A speck's velocity in airflow.
    float2 SpeckVelocity(float4 speck, float air, float side)
    {
        float2 v = (air * AirAt(speck.xy) + float2(side, 0.0)) * (Plain() ? PlainAir : 1.0);
        return v * SpeckAir * (0.7 + 0.6 * speck.w) * Jerk(speck.xy, speck.w) * smoothstep(SpeckMin, SpeckMax, speck.z);
    }

    // Random number from 0 to 1 for a cell or texel, this frame, and a salt.
    float Random(int2 at, int salt)
    {
        uint x = uint(at.x) * 1973u + uint(at.y) * 9277u + uint(FrameCount) * 26699u + uint(salt) * 104729u;
        x ^= x >> 16;
        x *= 2146121005u;
        x ^= x >> 15;
        x *= 2221713035u;
        x ^= x >> 16;
        return float(x) / 4294967295.0;
    }

    // Frame's length in game time, s, so slow motion slows the water.
    float GameDt()
    {
        return clamp(Hundredths(FieldFrameTime) / 1000.0, 0.0, 0.1);
    }

    // Airflow's share, 0 parked to 1 at speed.
    float Airflow()
    {
        return saturate((Hundredths(FieldSpeed) - AirFrom) / (AirFull - AirFrom));
    }

    bool InGrid(int2 cell)
    {
        return all(cell >= int2(0, 0)) && all(cell < int2(CellsX, CellsY));
    }

    float4 PS_KeepClock(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        return tex2Dfetch(Clock, int2(0, 0));
    }

    // Wraps every 10000 s, where the gusts jump once. The direction holds while the blade is still; the time parked
    // restarts as the blade parks and holds through the stroke.
    float4 PS_Clock(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float4 last = tex2Dfetch(ClockLast, int2(0, 0));
        float t = last.x + GameDt();
        float wiper = (Flags() & FlagRain) != 0 ? saturate(Share(FieldWiperPhase)) : 0.0;
        float dir = wiper > last.y ? 1.0 : wiper < last.y ? -1.0 : last.z;
        float parked = wiper > 0.0 ? last.w : last.y > 0.0 ? 0.0 : min(last.w + GameDt(), GatherMost);
        return float4(t >= 10000.0 ? t - 10000.0 : t, wiper, dir, parked);
    }

    // Water a blade gathers over a whole stroke, about 0 to 1: rain landed since the glass was last wiped, the time
    // parked and about a stroke's time, more with speed.
    float Landed()
    {
        float parked = tex2Dfetch(Clock, int2(0, 0)).w;
        float impact = min(1.0 + Hundredths(FieldSpeed) / ImpactSpeed, ImpactMost);
        return Share(FieldRain) * impact * GatherRate * (parked + 0.5);
    }

    // Copies this frame's rain state to last frame's.
    void PS_KeepDrops(float4 pos : SV_Position, float2 uv : TEXCOORD, out float4 drops : SV_Target0, out float4 motion : SV_Target1,
        out float4 splash : SV_Target2)
    {
        drops = tex2Dfetch(Drops, int2(pos.xy));
        motion = tex2Dfetch(Motion, int2(pos.xy));
        splash = tex2Dfetch(Splash, int2(pos.xy));
    }

    float4 PS_KeepFilm(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        return tex2Dfetch(Film, int2(pos.xy));
    }

    // Ray through the lens for a place on the screen, in screen heights from the middle, right and down; x right, y up,
    // and z ahead.
    float3 LensRay(float2 p, bool fisheye, float renderFov, float fisheyeFov)
    {
        if (fisheye)
        {
            float r = length(p);
            float theta = r * BUFFER_HEIGHT * radians(fisheyeFov) / BUFFER_WIDTH;
            float2 across = r > 0.0 ? p / r : float2(0.0, 0.0);
            return float3(across.x * sin(theta), -across.y * sin(theta), cos(theta));
        }
        return float3(p.x, -p.y, 0.5 / tan(radians(renderFov) * 0.5));
    }

    // Place on the screen for a ray through the lens; LensRay's inverse.
    float2 LensPlace(float3 ray, bool fisheye, float renderFov, float fisheyeFov)
    {
        float2 across = float2(ray.x, -ray.y);
        if (fisheye)
        {
            float theta = acos(clamp(ray.z / length(ray), -1.0, 1.0));
            float l = length(across);
            return l > 0.0 ? across / l * theta * BUFFER_WIDTH / (BUFFER_HEIGHT * radians(fisheyeFov)) : float2(0.0, 0.0);
        }
        return across / max(ray.z, 0.001) * (0.5 / tan(radians(renderFov) * 0.5));
    }

    // Camera's view to the car's, with the camera tilted up by tilt, rad; and back.
    float3 ToCar(float3 v, float tilt)
    {
        return float3(v.x, v.y * cos(tilt) + v.z * sin(tilt), v.z * cos(tilt) - v.y * sin(tilt));
    }

    float3 ToCamera(float3 v, float tilt)
    {
        return float3(v.x, v.y * cos(tilt) - v.z * sin(tilt), v.z * cos(tilt) + v.y * sin(tilt));
    }

    // Glass seen at a place on the screen: its distance, m; and the screen's change, in screen heights, along the glass
    // across and up it, per m.
    void GlassSpan(float2 p, bool fisheye, float renderFov, float fisheyeFov, float tilt, out float dist, out float2 across,
        out float2 up)
    {
        // Glass is z = GlassDistance - y tan(rake) - GlassWrap x^2; rays looking down past it reach it far away.
        float rake = tan(radians(GlassRake));
        float3 ray = ToCar(normalize(LensRay(p, fisheye, renderFov, fisheyeFov)), tilt);
        float a = GlassWrap * ray.x * ray.x;
        float b = ray.z + ray.y * rake;
        float t = 2.0 * GlassDistance / max(b + sqrt(max(b * b + 4.0 * a * GlassDistance, 0.0)), 0.002);
        float3 hit = ray * t;
        float step = 0.002;
        float2 here = LensPlace(ToCamera(hit, tilt), fisheye, renderFov, fisheyeFov);
        float3 side = normalize(float3(1.0, 0.0, -2.0 * GlassWrap * hit.x));
        float3 rise = normalize(float3(0.0, 1.0, -rake));
        across = (LensPlace(ToCamera(hit + side * step, tilt), fisheye, renderFov, fisheyeFov) - here) / step;
        up = (LensPlace(ToCamera(hit + rise * step, tilt), fisheye, renderFov, fisheyeFov) - here) / step;
        dist = t;
    }

    // How a round drop on the glass shows at a place on the screen: an ellipse along axis, its half-lengths size times a
    // drop's at the screen's middle; and its softness, soft times the middle's.
    struct Glass
    {
        float2 axis;
        float2 size;
        float soft;
    };

    Glass GlassAt(float2 uv)
    {
        float renderFov = Hundredths(FieldRenderFov);
        float fisheyeFov = Hundredths(FieldFisheyeFov);
        bool fisheye = (Flags() & FlagFisheye) != 0 && fisheyeFov > 1.0;
        float tilt = radians(Signed(FieldCameraPitch, 100.0));
        float dist, middleDist;
        float2 across, up, middleAcross, middleUp;
        GlassSpan((uv - 0.5) * float2(Aspect, 1.0), fisheye, renderFov, fisheyeFov, tilt, dist, across, up);
        GlassSpan(float2(0.0, 0.0), fisheye, renderFov, fisheyeFov, tilt, middleDist, middleAcross, middleUp);
        across /= max(length(middleAcross), 0.0001);
        up /= max(length(middleUp), 0.0001);
        // Ellipse from the two spans: its axes are the square roots of the eigenvalues of the spans' sum of outer products.
        float xx = across.x * across.x + up.x * up.x;
        float xy = across.x * across.y + up.x * up.y;
        float yy = across.y * across.y + up.y * up.y;
        float mid = (xx + yy) * 0.5;
        float dev = sqrt((xx - yy) * (xx - yy) * 0.25 + xy * xy);
        float angle = 0.5 * atan2(2.0 * xy, xx - yy);
        Glass g;
        g.axis = float2(cos(angle), sin(angle));
        float2 axes = float2(sqrt(mid + dev), sqrt(max(mid - dev, 0.0)));
        float scale = clamp(sqrt(axes.x * axes.y), GlassMin, GlassMax);
        float squash = sqrt(min(axes.x / max(axes.y, 0.0001), GlassSquash));
        g.size = float2(min(scale * squash, GlassMax), scale / squash);
        g.soft = clamp(middleDist / max(dist, 0.0001), GlassMin, GlassMax);
        return g;
    }

    // Offset on the screen, in screen heights, to the same on the glass, in a drop's size at the screen's middle.
    float2 OnGlass(Glass g, float2 v)
    {
        return float2(dot(v, g.axis) / g.size.x, dot(v, float2(-g.axis.y, g.axis.x)) / g.size.y);
    }

    // Place on the glass seen at a place on the screen, m, across and up the glass from the point straight ahead of the
    // camera, and the cosine of the angle the view meets the glass at; false where the view passes below the glass.
    bool GlassPoint(float2 uv, out float2 q, out float facing)
    {
        float renderFov = Hundredths(FieldRenderFov);
        float fisheyeFov = Hundredths(FieldFisheyeFov);
        bool fisheye = (Flags() & FlagFisheye) != 0 && fisheyeFov > 1.0;
        float tilt = radians(Signed(FieldCameraPitch, 100.0));
        float rake = radians(GlassRake);
        float3 ray = ToCar(normalize(LensRay((uv - 0.5) * float2(Aspect, 1.0), fisheye, renderFov, fisheyeFov)), tilt);
        float a = GlassWrap * ray.x * ray.x;
        float b = ray.z + ray.y * tan(rake);
        float reach = b + sqrt(max(b * b + 4.0 * a * GlassDistance, 0.0));
        float3 hit = ray * (2.0 * GlassDistance / max(reach, 0.002));
        q = float2(hit.x, hit.y / cos(rake));
        facing = max(abs(dot(ray, float3(0.0, sin(rake), cos(rake)))), 0.02);
        return reach > 0.002;
    }

    // Place on the glass for the wipers, as GlassPoint's, mirrored left to right for a car with them the other way.
    bool WiperPoint(float2 uv, out float2 q, out float facing)
    {
        bool hit = GlassPoint(uv, q, facing);
        q.x = (Flags() & FlagWipersMirrored) != 0 ? -q.x : q.x;
        return hit;
    }

    // Wiper blade's angle, rad, at a place in its sweep.
    float WiperAngle(float position)
    {
        return radians(lerp(WiperParked, WiperTop, position));
    }

    // Whether a blade turning about pivot from angle a to b, rad, passed over q on the glass, m, with a margin, m.
    bool SweptBy(float2 q, float2 pivot, float a, float b, float margin)
    {
        if (abs(b - a) < 1e-5)
        {
            return false;
        }
        float2 d = q - pivot;
        float r = length(d);
        if (r < BladeFrom - margin || r > BladeTo + margin)
        {
            return false;
        }
        float angle = atan2(d.y, d.x);
        float slack = (BladeHalf + margin) / r;
        return angle >= min(a, b) - slack && angle <= max(a, b) + slack;
    }

    // Whether either blade passed over a place on the screen since last frame; with the place on the glass, m, and the
    // pivot of the blade that passed.
    bool WipedBy(float2 uv, out float2 q, out float2 pivot)
    {
        float facing;
        pivot = WiperPivotA;
        if (!WiperPoint(uv, q, facing))
        {
            return false;
        }
        float a = WiperAngle(tex2Dfetch(ClockLast, int2(0, 0)).y);
        float b = WiperAngle(tex2Dfetch(Clock, int2(0, 0)).y);
        if (SweptBy(q, WiperPivotA, a, b, 0.005))
        {
            return true;
        }
        pivot = WiperPivotB;
        return SweptBy(q, WiperPivotB, a, b, 0.005);
    }

    bool Wiped(float2 uv)
    {
        float2 q, pivot;
        return WipedBy(uv, q, pivot);
    }

    // Where a cell of the drops' grid meets the line DepositGap past a blade's edge at angle top, rad, from samples
    // across the cell: the sample nearest the line; false where the line doesn't cross it.
    bool DepositIn(int2 cell, float top, out float2 at)
    {
        at = float2(0.0, 0.0);
        float best = 1e9;
        bool crossed = false;
        [unroll]
        for (int i = 0; i < 2; i++)
        {
            float2 pivot = i == 0 ? WiperPivotA : WiperPivotB;
            float lo = 1e9, hi = -1e9, nearest = 1e9;
            float2 closest = float2(0.0, 0.0);
            [loop]
            for (int s = 0; s < 16; s++)
            {
                float2 uv = (float2(cell) + (float2(s % 4, s / 4) + 0.5) / 4.0) / float2(CellsX, CellsY);
                float2 q;
                float facing;
                if (!WiperPoint(uv, q, facing))
                {
                    continue;
                }
                float2 d = q - pivot;
                float r = length(d);
                if (r < BladeFrom || r > BladeTo)
                {
                    continue;
                }
                float past = (atan2(d.y, d.x) - top) * r - BladeHalf - DepositGap;
                lo = min(lo, past);
                hi = max(hi, past);
                if (abs(past) < nearest)
                {
                    nearest = abs(past);
                    closest = uv;
                }
            }
            if (lo <= 0.0 && hi >= 0.0 && nearest < best)
            {
                best = nearest;
                at = closest;
                crossed = true;
            }
        }
        return crossed;
    }

    // A blade's cover at q on the glass, m, seen at facing, turning from angle a to b, rad, over the exposure: the share
    // of it the blade spends over q, with its edge, m, out of focus.
    float BladeCover(float2 q, float facing, float2 pivot, float a, float b, float edge)
    {
        float2 d = q - pivot;
        float r = length(d);
        if (r > BladeTo + edge || r < 0.01)
        {
            return 0.0;
        }
        // Height off the glass hides the glass behind it, farther along the line of sight, which runs out across the
        // glass from the point nearest the camera; most where the glass is seen at a low angle.
        float mid = 0.5 * (a + b);
        float2 sight = normalize(q - float2(0.0, GlassDistance * sin(radians(GlassRake))) + 1e-5);
        float toward = dot(float2(-sin(mid), cos(mid)), sight);
        float shadow = min(sqrt(1.0 - facing * facing) / facing * abs(toward), 3.0) * (r > BladeFrom ? BladeHeight : ArmHeight);
        float spread = ((r > BladeFrom ? BladeHalf : ArmHalf) + 0.5 * shadow) / r;
        float angle = atan2(d.y, d.x) - sign(toward) * 0.5 * shadow / r;
        // The share of the exposure the blade spends over q; its motion taken as at least its edge out of focus, so a
        // still blade has a soft edge and a moving one a blur, with one formula.
        float reach = max(abs(b - a), edge / r);
        float lo = mid - 0.5 * reach, hi = mid + 0.5 * reach;
        float cover = (clamp(angle + spread, lo, hi) - clamp(angle - spread, lo, hi)) / reach;
        return cover * saturate((BladeTo + edge - r) / edge);
    }

    // Bead of water a blade at angle, rad, pushes ahead of its edge, moving in dir, 1 or -1, as wide as the water it
    // carries: its height at q on the glass, m, 0 to 1; and the offset across it, -1 at the blade to 1 ahead, as a
    // direction on the screen.
    float Bead(float2 q, float2 pivot, float angle, float dir, float water, out float2 across)
    {
        across = float2(0.0, 0.0);
        float2 d = q - pivot;
        float r = length(d);
        float width = BeadWidth * saturate(water);
        if (r < BladeFrom || r > BladeTo || width < 1e-4)
        {
            return 0.0;
        }
        float ahead = (atan2(d.y, d.x) - angle) * dir * r - BladeHalf;
        if (ahead <= 0.0 || ahead >= width)
        {
            return 0.0;
        }
        float x = ahead / width;
        // Up the glass is up the screen.
        float2 normal = dir * float2(-sin(angle), cos(angle));
        across = float2(normal.x, -normal.y) * (2.0 * x - 1.0);
        return sin(3.14159265 * x);
    }

    // A drop's velocity this frame: running down once heavy, pushed up and out by airflow, against the car's
    // acceleration once big enough, and still otherwise.
    float2 DropVelocity(float4 drop, float4 motion, float air, float side, float2 inertia, float dt)
    {
        float r = drop.z;
        float sticky = RunRadius * clamp(drop.w, 0.6, 1.4);
        float run = smoothstep(sticky, sticky * 1.5, r);
        // A running drop is faster the bigger it is, surges and stalls as the glass ahead is wetter or drier, and
        // meanders side to side, by an amount from its stickiness.
        float phase = drop.w * 57.3;
        float drift = tex2Dfetch(Clock, int2(0, 0)).x * SurgeDrift;
        float surge = 0.3 + 1.7 * smoothstep(0.25, 0.85, 0.5 + 0.5 * sin(drop.y * 90.0 + phase + drift));
        float2 target = float2(0.0, RunSpeed * run * surge * pow(r / RunRadius, 2.0));
        float wander = frac(drop.w * 13.7);
        target.x += RunSpeed * run * Meander * wander * wander * sin(drop.y * 35.0 + phase * 1.7);
        float blown = smoothstep(AirHold, AirRadius, r) * Jerk(drop.xy, drop.w) * (Plain() ? PlainAir : 1.0);
        target += air * blown * AirAt(drop.xy);
        target.x += side * blown;
        float hold = InertiaRadius * clamp(drop.w, 0.6, 1.4);
        target += inertia * smoothstep(hold, hold * 2.0, r);
        float2 v = motion.xy + (target - motion.xy) * (1.0 - exp(-6.0 * dt));
        // At most most of a cell each frame, so it lands in a neighbor.
        float2 most = 0.8 / float2(CellsX, CellsY) / max(dt, 0.001);
        return clamp(v, -most, most);
    }

    // Where a drop goes this frame: into a larger drop it touches, else along its velocity.
    float2 DropTarget(int2 cell, float4 drop, float2 velocity, float dt)
    {
        float2 aspect = float2(Aspect, 1.0);
        float2 target = drop.xy + velocity * dt;
        float biggest = drop.z;
        Glass g = GlassAt(drop.xy);
        for (int y = -1; y <= 1; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                int2 n = cell + int2(x, y);
                if ((x == 0 && y == 0) || !InGrid(n))
                {
                    continue;
                }
                float4 other = tex2Dfetch(DropsLast, n);
                // Ties go to the cell later in the grid.
                bool larger = other.z > biggest || (other.z == biggest && (n.y * CellsX + n.x) > (cell.y * CellsX + cell.x));
                if (other.z > 0.0 && larger && length(OnGlass(g, (other.xy - drop.xy) * aspect)) < (other.z + drop.z) * JoinReach)
                {
                    biggest = other.z;
                    target = other.xy;
                }
            }
        }
        return target;
    }

    // Each cell's drop: the drops of it and its neighbors that land in it, joined; then rain landing, drying, water left
    // by the blades, and drops leaving the screen.
    void PS_Drops(float4 pos : SV_Position, float2 uv : TEXCOORD, out float4 drops : SV_Target0, out float4 motion : SV_Target1,
        out float4 splash : SV_Target2)
    {
        int2 cell = int2(pos.xy);
        if ((Flags() & FlagRain) == 0)
        {
            drops = tex2Dfetch(DropsLast, cell);
            motion = tex2Dfetch(MotionLast, cell);
            splash = tex2Dfetch(SplashLast, cell);
            return;
        }
        float dt = GameDt();
        float rain = Share(FieldRain);
        float air = Airflow();
        float side = SideAir();
        // Braking pushes drops down the glass, speeding up pushes them up, a turn pushes them to its outside.
        float2 inertia = -float2(Signed(FieldAccelSide, 1000.0), Signed(FieldAccelForward, 1000.0)) * InertiaSpeed;
        float volume = 0.0;
        float2 place = float2(0.0, 0.0);
        float2 velocity = float2(0.0, 0.0);
        float2 before = float2(0.0, 0.0);
        float sticky = 0.0;
        float flatness = 0.0;
        for (int y = -1; y <= 1; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                int2 n = cell + int2(x, y);
                if (!InGrid(n))
                {
                    continue;
                }
                float4 drop = tex2Dfetch(DropsLast, n);
                if (!(drop.z > 0.0))
                {
                    continue;
                }
                float2 v = DropVelocity(drop, tex2Dfetch(MotionLast, n), air, side, inertia, dt);
                float2 target = DropTarget(n, drop, v, dt);
                if (all(int2(floor(target * float2(CellsX, CellsY))) == cell))
                {
                    float w = drop.z * drop.z * drop.z;
                    volume += w;
                    place += target * w;
                    velocity += v * w;
                    before += drop.xy * w;
                    sticky += drop.w * w;
                    flatness += tex2Dfetch(SplashLast, n).x * w;
                }
            }
        }
        float r = 0.0;
        if (volume > 0.0)
        {
            r = pow(volume, 1.0 / 3.0);
            place /= volume;
            velocity /= volume;
            before /= volume;
            sticky /= volume;
            flatness /= volume;
        }
        flatness *= exp(-dt / SplashTime);
        // Breaks up past the largest size; sheds water as it runs; dries without rain.
        r = min(r, MaxRadius);
        r = max(0.0, r - ShedRate * length(velocity) * dt);
        r = max(0.0, r - DryRate * (1.0 - rain) * (1.0 + 3.0 * air) * dt);
        // Rain landing: a new drop in an empty cell, or more water for the drop it lands on.
        if (Random(cell, 2) < LandRate * rain * Impact((float2(cell) + 0.5) / float2(CellsX, CellsY)) * dt)
        {
            float2 at = (float2(cell) + float2(Random(cell, 3), Random(cell, 4))) / float2(CellsX, CellsY);
            float size = lerp(LandMin, LandMax, Random(cell, 5) * Random(cell, 6)) * lerp(LightSize, 1.0, sqrt(rain));
            if (r <= 0.0)
            {
                r = size;
                place = at;
                before = at;
                velocity = float2(0.0, 0.0);
                sticky = lerp(0.6, 1.4, Random(cell, 9));
                flatness = 1.0;
            }
            else if (length((at - place) * float2(Aspect, 1.0)) < r + size)
            {
                r = min(pow(r * r * r + size * size * size, 1.0 / 3.0), MaxRadius);
            }
        }
        // Water the blades gathered, left in a broken line at the top of the stroke as they turn back.
        if (tex2Dfetch(ClockLast, int2(0, 0)).z > 0.0 && tex2Dfetch(Clock, int2(0, 0)).z < 0.0)
        {
            float water = Landed();
            float2 at;
            if (water > 0.02 && Random(cell, 11) < DepositChance
                && DepositIn(cell, WiperAngle(tex2Dfetch(ClockLast, int2(0, 0)).y), at))
            {
                float size = lerp(LandMin, DepositMost, saturate(water)) * lerp(0.6, 1.0, Random(cell, 12));
                if (r <= 0.0)
                {
                    r = size;
                    place = at;
                    before = at;
                    velocity = float2(0.0, 0.0);
                    sticky = lerp(0.6, 1.4, Random(cell, 13));
                    flatness = 0.0;
                }
                else
                {
                    r = min(pow(r * r * r + size * size * size, 1.0 / 3.0), MaxRadius);
                }
            }
        }
        if (any(place < -0.05) || any(place > 1.05) || (r > 0.0 && Wiped(place)))
        {
            r = 0.0;
        }
        drops = r > 0.0 ? float4(place, r, sticky) : float4(0.0, 0.0, 0.0, 0.0);
        motion = r > 0.0 ? float4(velocity, before) : float4(0.0, 0.0, 0.0, 0.0);
        splash = float4(r > 0.0 ? flatness : 0.0, 0.0, 0.0, 0.0);
    }

    float4 PS_KeepSpecks(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        return tex2Dfetch(Specks, int2(pos.xy));
    }

    bool InSpecks(int2 cell)
    {
        return all(cell >= int2(0, 0)) && all(cell < int2(SpecksX, SpecksY));
    }

    // Each cell's speck: those of it and its neighbors that land in it, joined; pushed by airflow at speed, swept up by
    // a running drop, drying, and landing with the rain.
    float4 PS_Specks(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        int2 cell = int2(pos.xy);
        if ((Flags() & FlagRain) == 0)
        {
            return tex2Dfetch(SpecksLast, cell);
        }
        float dt = GameDt();
        float rain = Share(FieldRain);
        float air = Airflow();
        float side = SideAir();
        float2 grid = float2(SpecksX, SpecksY);
        float2 most = 0.8 / grid;
        float volume = 0.0;
        float2 place = float2(0.0, 0.0);
        float seed = 0.0;
        for (int y = -1; y <= 1; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                int2 n = cell + int2(x, y);
                if (!InSpecks(n))
                {
                    continue;
                }
                float4 speck = tex2Dfetch(SpecksLast, n);
                if (!(speck.z > 0.0))
                {
                    continue;
                }
                float2 v = SpeckVelocity(speck, air, side);
                float2 target = speck.xy + clamp(v * dt, -most, most);
                if (all(int2(floor(target * grid)) == cell))
                {
                    float w = speck.z * speck.z * speck.z;
                    volume += w;
                    place += target * w;
                    seed += speck.w * w;
                }
            }
        }
        float r = 0.0;
        if (volume > 0.0)
        {
            r = pow(volume, 1.0 / 3.0);
            place /= volume;
            seed /= volume;
        }
        r = max(0.0, r - SpeckDry * (1.0 - rain) * (1.0 + 3.0 * air) * dt);
        // Swept up by a running drop over it, or left behind it as a droplet on its path.
        float2 here = r > 0.0 ? place : (float2(cell) + 0.5) / grid;
        int2 big = int2(here * float2(CellsX, CellsY));
        for (int by = -1; by <= 1; by++)
        {
            for (int bx = -1; bx <= 1; bx++)
            {
                int2 n = big + int2(bx, by);
                if (!InGrid(n))
                {
                    continue;
                }
                float4 drop = tex2Dfetch(Drops, n);
                float4 motion = tex2Dfetch(Motion, n);
                if (!(drop.z > 0.0) || length(motion.xy) < 0.03)
                {
                    continue;
                }
                float2 a = (here - motion.zw) * float2(Aspect, 1.0);
                float2 b = (drop.xy - motion.zw) * float2(Aspect, 1.0);
                float along = saturate(dot(a, b) / max(dot(b, b), 1e-8));
                if (length((here - drop.xy) * float2(Aspect, 1.0)) < drop.z)
                {
                    r = 0.0;
                }
                else if (r <= 0.0 && length(a - b * along) < drop.z * 0.4 && Random(cell, 17) < ShedChance)
                {
                    r = drop.z * lerp(0.1, 0.2, Random(cell, 18));
                    place = here;
                    seed = Random(cell, 19);
                }
            }
        }
        if (Random(cell, 11) < SpeckRate * (Plain() ? PlainSpecks : 1.0) * rain * Impact(uv) * dt)
        {
            float2 at = (float2(cell) + float2(Random(cell, 12), Random(cell, 13))) / grid;
            float size = lerp(SpeckMin, SpeckMax, Random(cell, 14) * Random(cell, 15)) * lerp(LightSize, 1.0, sqrt(rain));
            if (r <= 0.0)
            {
                r = size;
                place = at;
                seed = Random(cell, 16);
            }
            else
            {
                r = pow(r * r * r + size * size * size, 1.0 / 3.0);
            }
        }
        if (any(place < -0.05) || any(place > 1.05) || (r > 0.0 && Wiped(place)))
        {
            r = 0.0;
        }
        return r > 0.0 ? float4(place, r, seed) : float4(0.0, 0.0, 0.0, 0.0);
    }

    // Water left in thin trails behind running drops, and in a smear behind the blades, streaked, drying, faster in
    // airflow. A blade wipes the trails away.
    float4 PS_Film(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        int2 texel = int2(pos.xy);
        float2 kept = tex2Dfetch(FilmLast, texel).rg;
        float trail = kept.r > 0.0 ? min(kept.r, 1.0) : 0.0;
        float smear = kept.g > 0.0 ? min(kept.g, 1.0) : 0.0;
        if ((Flags() & FlagRain) == 0)
        {
            return float4(trail, smear, 0.0, 0.0);
        }
        float dt = GameDt();
        float air = Airflow();
        trail *= exp(-dt / lerp(FilmDry, FilmDryAir, air));
        smear *= exp(-dt / (lerp(SmearDry, SmearDryAir, air) * (0.5 + 2.0 * smear)));
        float2 q, pivot;
        if (WipedBy(uv, q, pivot))
        {
            trail = 0.0;
            float nick = pow(saturate(0.5 + 0.5 * Noise1(length(q - pivot) * SmearLines)), 4.0);
            smear = saturate(SmearAmount * sqrt(Share(FieldRain)) * (Plain() ? 1.5 : 1.0) * (0.3 + 0.7 * nick));
        }
        float2 aspect = float2(Aspect, 1.0);
        int2 cell = int2(uv * float2(CellsX, CellsY));
        for (int y = -1; y <= 1; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                int2 n = cell + int2(x, y);
                if (!InGrid(n))
                {
                    continue;
                }
                float4 drop = tex2Dfetch(Drops, n);
                float4 motion = tex2Dfetch(Motion, n);
                if (!(drop.z > 0.0) || length(motion.xy) < 0.03)
                {
                    continue;
                }
                // Distance to the path from where the drop was to where it is.
                float2 a = (uv - motion.zw) * aspect;
                float2 b = (drop.xy - motion.zw) * aspect;
                float along = saturate(dot(a, b) / max(dot(b, b), 1e-8));
                float d = length(a - b * along);
                trail = max(trail, 0.5 * saturate(1.0 - d / (drop.z * 0.4)));
            }
        }
        return float4(trail, smear, 0.0, 0.0);
    }

    // Rain on the screen, in rain levels.
    float ScreenRain()
    {
        return Ready() ? Field(FieldScreenRain) / 10000.0 : 0.0;
    }

    float4 PS_SceneAcross(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if ((Flags() & (FlagRain | FlagTestDrop)) == 0 && ScreenRain() <= 0.0)
        {
            return float4(0.0, 0.0, 0.0, 0.0);
        }
        return Blur(Lens, uv, float2(1.0, 0.0));
    }

    float4 PS_SceneBlur(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if ((Flags() & (FlagRain | FlagTestDrop)) == 0 && ScreenRain() <= 0.0)
        {
            return float4(0.0, 0.0, 0.0, 0.0);
        }
        return Blur(SceneAcross, uv, float2(0.0, 1.0));
    }

    // Sky's color, from the top of the blurred frame.
    float3 Sky()
    {
        return (tex2D(SceneBlur, float2(0.2, 0.05)).rgb + tex2D(SceneBlur, float2(0.5, 0.05)).rgb
            + tex2D(SceneBlur, float2(0.8, 0.05)).rgb) / 3.0;
    }

    // What a drop shows at a point: dir is the point's offset from its middle in radii, h the water's height there, 0 at
    // the edge to 1 in the middle, flatness 1 just after landing to 0 once round, and shiny a multiple of the sky's shine.
    float3 DropSeen(float2 center, float2 dir, float h, float flatness, float soft, float shiny)
    {
        float slope = sqrt(saturate(1.0 - h * h)) * (1.0 - flatness);
        h = sqrt(1.0 - slope * slope);
        float2 away = dir / max(length(dir), 0.0001);
        float bend = min(slope / max(h, 0.05) * DropSpan, DropSpanMost);
        float2 look = center - float2(away.x / Aspect, away.y) * bend - float2(0.0, DropLift);
        float3 seen = lerp(tex2D(Lens, look).rgb, tex2D(SceneBlur, look).rgb, lerp(0.35, 1.0, soft));
        seen *= lerp(1.0, DropRim, smoothstep(1.0 - DropRimWidth, 1.0, slope));
        float3 normal = float3(away * slope, h);
        float shine = pow(saturate(dot(normal, normalize(float3(-0.25, -0.6, 0.75)))), lerp(ShineSharp, ShineSoft, soft));
        return seen + Sky() * shine * DropShine * shiny * lerp(1.0, 0.5, soft);
    }

    float3 DropSeen(float2 center, float2 dir, float h, float flatness, float soft)
    {
        return DropSeen(center, dir, h, flatness, soft, 1.0);
    }

    // The HUD's text and lines at a place on the screen, 0 to 1.
    float HudAt(float2 uv)
    {
        float2 inside = smoothstep(HudClear.xy - HudClearEdge, HudClear.xy, uv) * (1.0 - smoothstep(HudClear.zw, HudClear.zw + HudClearEdge, uv));
        float middle = inside.x * inside.y;
        float4 gauge = tex2Dfetch(Areas, int2(Panels, 0));
        if (gauge.z > 0.0)
        {
            middle *= smoothstep(0.97, 1.03, length((uv - gauge.xy - 0.5 * gauge.zw) / (0.5 * gauge.zw)));
        }
        return tex2Dlod(Hud, float4(uv, 0.0, 0.0)).x * (1.0 - middle);
    }

    // How far the car's speed quickens rain on the screen, 0 to 1.
    float ScreenPace()
    {
        return saturate((Hundredths(FieldSpeed) - ScreenPaceFrom) / (ScreenPaceFull - ScreenPaceFrom));
    }

    float4 PS_KeepScreenClock(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        return tex2Dfetch(ScreenClock, int2(0, 0));
    }

    // Wraps every 10000 s, where every drop is replaced once.
    float4 PS_ScreenClock(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float t = tex2Dfetch(ScreenClockLast, int2(0, 0)).x;
        if (ScreenRain() > 0.0)
        {
            t += GameDt() * lerp(1.0, ScreenPaceMost, ScreenPace());
        }
        return float4(t >= 10000.0 ? t - 10000.0 : t, 0.0, 0.0, 0.0);
    }

    // A cell's drop at this time: its turn, a number for each drop the cell has had; its age and life, s of ScreenClock;
    // and its size, 0 to 1.
    struct ScreenDrop
    {
        int turn;
        float age;
        float life;
        float size;
    };

    ScreenDrop DropOf(int2 cell)
    {
        float period = lerp(ScreenLandMin, ScreenLandMax, Hash(cell, 41));
        float turns = tex2Dfetch(ScreenClock, int2(0, 0)).x / period + Hash(cell, 42);
        ScreenDrop drop;
        drop.turn = int(floor(turns)) * 8 + 1000;
        drop.age = frac(turns) * period;
        drop.size = Hash(cell, drop.turn + 1) * Hash(cell, drop.turn + 2);
        drop.life = lerp(ScreenLife.x, ScreenLife.y, sqrt(drop.size));
        return drop;
    }

    float4 PS_KeepScreenDrops(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        return tex2Dfetch(ScreenPlaces, int2(pos.xy));
    }

    // Each cell's drop: its place on the screen, and its turn. A new one starts at a random place in its cell, then slides
    // down a little and goes with the airflow, larger ones faster.
    float4 PS_ScreenPlaces(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        int2 cell = int2(pos.xy);
        float4 last = tex2Dfetch(ScreenPlacesLast, cell);
        if (ScreenRain() <= 0.0)
        {
            return last;
        }
        ScreenDrop drop = DropOf(cell);
        if (int(round(last.z)) != drop.turn)
        {
            float2 start = float2(Hash(cell, drop.turn + 3), Hash(cell, drop.turn + 4));
            return float4((float2(cell) + start) / float2(ScreenCellsX, ScreenCellsY), drop.turn, 0.0);
        }
        float2 aspect = float2(Aspect, 1.0);
        float2 away = (last.xy - ScreenAhead) * aspect;
        float ahead = Hundredths(FieldSpeed) / ScreenFlowSpeed;
        float2 flow = away * ScreenFlow * ahead * sqrt(ahead) * smoothstep(ScreenCalm, ScreenWindy, length(away)) * ScreenDriftScale;
        flow.x -= (Signed(FieldSideSpeed, 100.0) * ScreenAcross + Signed(FieldAccelSide, 1000.0) * ScreenCorner) * ScreenPushScale;
        flow *= lerp(0.7, 1.2, sqrt(drop.size));
        flow.y += ScreenSlide * ScreenSlideRate * exp(-ScreenSlideRate * drop.age) * Hash(cell, drop.turn + 5) * (1.0 - ScreenPace());
        return float4(last.xy + flow * GameDt() / aspect, drop.turn, 0.0);
    }

    // A square around each drop, 6 vertices each: dir is the place in it from the drop's middle, in radii, and drop the
    // middle, its opacity, and its radius.
    void VS_ScreenDrops(in uint id : SV_VertexID, out float4 position : SV_Position, out float2 dir : TEXCOORD0, out nointerpolation float4 drop : TEXCOORD1)
    {
        position = float4(-2.0, -2.0, 0.0, 1.0);
        dir = float2(0.0, 0.0);
        drop = float4(0.0, 0.0, 0.0, 0.0);
        float rain = ScreenRain();
        // The dash cam's glass has its own rain.
        if (rain <= 0.0 || (Flags() & FlagRain) != 0)
        {
            return;
        }
        int i = int(id / 6u);
        int2 cell = int2(i % ScreenCellsX, i / ScreenCellsX);
        ScreenDrop now = DropOf(cell);
        // Cells drop out one by one as rain lets up, each fading.
        float share = max(rain * ScreenShare, saturate(rain / ScreenLightRain) * ScreenShareLeast);
        float used = saturate((share - Hash(cell, now.turn)) * 10.0);
        if (used <= 0.0 || now.age >= now.life)
        {
            return;
        }
        float radius = lerp(ScreenRadius.x, ScreenRadius.y, now.size) * lerp(LightSize, 1.0, sqrt(saturate(rain)));
        uint corner = id % 6u;
        dir = float2(corner == 1u || corner == 2u || corner == 4u ? 1.0 : -1.0, corner == 2u || corner == 4u || corner == 5u ? 1.0 : -1.0);
        drop = float4(tex2Dfetch(ScreenPlaces, cell).xy, used * (1.0 - smoothstep(1.0 - ScreenFade, 1.0, now.age / now.life)), radius);
        float2 place = drop.xy + dir * radius / float2(Aspect, 1.0);
        position = float4(place * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
    }

    // Rain on the screen: round, sharp drops, behind the HUD and the stamp.
    float4 PS_ScreenDrops(float4 pos : SV_Position, float2 dir : TEXCOORD0, nointerpolation float4 drop : TEXCOORD1) : SV_Target
    {
        float2 uv = pos.xy * BUFFER_PIXEL_SIZE;
        float4 stamp = StampArea();
        float r = length(dir);
        // Edge blended over 1.5 px.
        float cover = saturate((1.0 - r) * drop.w * BUFFER_HEIGHT / 1.5) * drop.z;
        cover *= InStrip(uv, stamp) ? 0.0 : InStamp(uv, stamp) ? 1.0 - StampText(int2(pos.xy), stamp) : 1.0;
        cover *= (1.0 - HudAt(uv)) * ((Flags() & FlagFisheye) != 0 ? 1.0 : 1.0 - PanelAt(uv));
        return float4(saturate(DropSeen(drop.xy, dir, sqrt(saturate(1.0 - r * r)), 0.0, 0.0, ScreenShine)), cover);
    }

    // Frame with water on the glass, flat on the screen after the fisheye: specks and large drops, joined into blobs,
    // show a wide view of the scene flipped, with a dark rim and the sky's shine, and large drops a bright crescent at
    // the bottom; trails a faint smear. The stamp's strip stays clear; its text without one is drawn over the water and
    // the wipers.
    float4 PS_Wet(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float3 color = tex2Dfetch(Lens, int2(pos.xy)).rgb;
        float4 stamp = StampArea();
        if ((Flags() & FlagRain) == 0 || InStrip(uv, stamp))
        {
            return float4(color, 1.0);
        }
        float3 dry = color;
        Glass g = GlassAt(uv);
        float scale = sqrt(g.size.x * g.size.y);
        float soft = saturate(Byte(ByteDropFocus) / 255.0 * g.soft);
        float2 aspect = float2(Aspect, 1.0);
        // Specks, streaked while they move, searched along the streak, back toward where they are; the one covering the
        // pixel most is drawn.
        float air = Airflow();
        float side = SideAir();
        float2 search = -Tail(air * AirAt(uv) + float2(side, 0.0)) / float2(Aspect, 1.0);
        float speck = 0.0;
        float2 speckAt = float2(0.0, 0.0);
        float speckE = 1.0;
        for (int k = 0; k < 3; k++)
        {
            int2 small = int2((uv + search * (k * 0.5)) * float2(SpecksX, SpecksY));
            for (int sy = -1; sy <= 1; sy++)
            {
                for (int sx = -1; sx <= 1; sx++)
                {
                    int2 n = small + int2(sx, sy);
                    if (!InSpecks(n))
                    {
                        continue;
                    }
                    float4 d = tex2Dfetch(Specks, n);
                    if (d.z > 0.0)
                    {
                        float edge = lerp(BUFFER_RCP_HEIGHT / scale, d.z * 0.6, soft);
                        float e = Shape(OnGlass(g, (uv - d.xy) * aspect), d.z, d.w, OnGlass(g, Tail(SpeckVelocity(d, air, side))));
                        float c = saturate((1.0 - e) * d.z / edge) * lerp(0.55, 1.0, d.w);
                        if (c > speck)
                        {
                            speck = c;
                            speckAt = d.xy;
                            speckE = e;
                        }
                    }
                }
            }
        }
        if (speck > 0.0)
        {
            float3 seen = DropSeen(speckAt, (uv - speckAt) * aspect, sqrt(saturate(1.0 - speckE * speckE)), 0.0, soft);
            color = lerp(color, saturate(seen), speck * lerp(1.0, 0.8, soft));
        }
        // Large drops, joined where they're close: each adds to a field, and water is where the field passes a lone
        // drop's edge value, so neighbors run together into one irregular blob.
        int2 cell = int2(uv * float2(CellsX, CellsY));
        float field = 0.0;
        float2 center = float2(0.0, 0.0);
        float radius = 0.0;
        float flatness = 0.0;
        float cover = 0.0;
        // Drops shown larger than at the middle reach past the next cell.
        int reach = g.size.x > 1.05 ? 2 : 1;
        [loop]
        for (int y = -reach; y <= reach; y++)
        {
            [loop]
            for (int x = -reach; x <= reach; x++)
            {
                int2 n = cell + int2(x, y);
                if (!InGrid(n))
                {
                    continue;
                }
                float4 d = tex2Dfetch(Drops, n);
                if (!(d.z > 0.0))
                {
                    continue;
                }
                // Spread wider just after landing, up to the largest drop's size.
                float f = tex2Dfetch(Splash, n).x;
                float spread = min(d.z * (1.0 + SplashSpread * f), max(d.z, MaxRadius));
                float e = Shape(OnGlass(g, (uv - d.xy) * aspect), spread, d.w, OnGlass(g, Tail(tex2Dfetch(Motion, n).xy)));
                if (e < BlobReach)
                {
                    float falloff = 1.0 - e * e / (BlobReach * BlobReach);
                    float w = falloff * falloff;
                    field += w;
                    center += d.xy * w;
                    radius += spread * w;
                    flatness += f * w;
                }
            }
        }
        if (field > BlobEdge)
        {
            center /= field;
            radius /= field;
            flatness /= field;
            float h = sqrt(saturate((field - BlobEdge) / (1.0 - BlobEdge)));
            // Edge from 1.5 px when sharp to a third of the radius when soft; the field changes about 0.95 per radius there.
            float shown = radius * scale;
            float edge = lerp(1.5, shown * BUFFER_HEIGHT * 0.35, soft);
            cover = saturate((field - BlobEdge) * shown * BUFFER_HEIGHT / (0.95 * edge));
            float2 offset = (uv - center) * aspect;
            float3 seen = DropSeen(center, offset / shown, h, flatness, soft);
            seen += (1.0 - h) * (1.0 - flatness) * saturate(offset.y / shown) * 0.15;
            color = lerp(color, saturate(seen), cover * lerp(1.0, 0.8, soft));
        }
        // Trails and the blades' smear: a faint smear of the blurred scene, the blades' with a little of the sky's sheen.
        float2 film = tex2D(Film, uv).rg;
        if (film.r > 0.01)
        {
            color = lerp(color, tex2D(SceneBlur, uv).rgb * 1.05, saturate(film.r) * 0.35);
        }
        if (film.g > 0.01)
        {
            color = lerp(color, tex2D(SceneBlur, uv).rgb * 1.05 + Sky() * 0.04, saturate(film.g) * SmearShow);
        }
        // Wiper blades on the glass, blurred over their motion in the exposure, longer at night, each pushing a bead of
        // the water it gathers ahead of it, growing over the stroke up and small on the way down; none once off and
        // parked.
        float2 q;
        float facing;
        float4 clock = tex2Dfetch(Clock, int2(0, 0));
        bool wipersOff = Field(FieldWiperMode) == WiperModeOff && clock.y <= 0.0 && tex2Dfetch(ClockLast, int2(0, 0)).y <= 0.0;
        if (!wipersOff && WiperPoint(uv, q, facing))
        {
            float sweepTo = WiperAngle(clock.y);
            float last = WiperAngle(tex2Dfetch(ClockLast, int2(0, 0)).y);
            if (abs(sweepTo - last) > 1e-4)
            {
                float water = Landed() * (clock.z > 0.0 ? clock.y : 0.2 * (1.0 - clock.y));
                float dir = sign(sweepTo - last);
                float2 acrossA, acrossB;
                float beadA = Bead(q, WiperPivotA, sweepTo, dir, water, acrossA);
                float beadB = Bead(q, WiperPivotB, sweepTo, dir, water, acrossB);
                float h = max(beadA, beadB);
                if (h > 0.0)
                {
                    float2 across = beadA >= beadB ? acrossA : acrossB;
                    across.x = (Flags() & FlagWipersMirrored) != 0 ? -across.x : across.x;
                    float3 seen = DropSeen(uv, across, h, 0.0, soft);
                    color = lerp(color, saturate(seen), saturate(h * 4.0) * saturate(water * 3.0) * lerp(1.0, 0.8, soft));
                }
            }
            float sweepFrom = lerp(sweepTo, last, lerp(ShutterDay, ShutterNight, Share(FieldDarkness)));
            float bladeEdge = lerp(BladeApertureSharp, BladeApertureSoft, soft) / facing;
            float bladeA = BladeCover(q, facing, WiperPivotA, sweepFrom, sweepTo, bladeEdge);
            float bladeB = BladeCover(q, facing, WiperPivotB, sweepFrom, sweepTo, bladeEdge);
            color = lerp(color, BladeColor, max(bladeA, bladeB) * BladeShade);
            if (DebugWater)
            {
                // Left blade red, right blade blue, each by its cover; the arm, inside BladeFrom, darker.
                float armA = length(q - WiperPivotA) < BladeFrom ? 0.5 : 1.0;
                float armB = length(q - WiperPivotB) < BladeFrom ? 0.5 : 1.0;
                color = lerp(color, float3(armA, 0.0, 0.0), bladeA * 0.8);
                color = lerp(color, float3(0.0, 0.2 * armB, armB), bladeB * 0.8);
            }
        }
        if (InStamp(uv, stamp))
        {
            color = lerp(color, dry, StampText(int2(pos.xy), stamp));
        }
        if (DebugWater)
        {
            bool cut = false;
            [loop]
            for (int ry = -reach - 1; ry <= reach + 1; ry++)
            {
                [loop]
                for (int rx = -reach - 1; rx <= reach + 1; rx++)
                {
                    int2 n = cell + int2(rx, ry);
                    if (max(abs(rx), abs(ry)) <= reach || !InGrid(n))
                    {
                        continue;
                    }
                    float4 d = tex2Dfetch(Drops, n);
                    if (d.z > 0.0)
                    {
                        float spread = min(d.z * (1.0 + SplashSpread * tex2Dfetch(Splash, n).x), max(d.z, MaxRadius));
                        cut = cut || Shape(OnGlass(g, (uv - d.xy) * aspect), spread, d.w, OnGlass(g, Tail(tex2Dfetch(Motion, n).xy))) < BlobReach;
                    }
                }
            }
            color = lerp(color, float3(1.0, 0.8, 0.0), saturate(film.g) * 0.6);
            color = lerp(color, float3(1.0, 0.1, 0.1), speck * 0.7);
            color = lerp(color, float3(0.1, 0.9, 0.2), cover * 0.5);
            color = cut ? float3(1.0, 0.0, 1.0) : color;
            float2 inCell = frac(uv * float2(CellsX, CellsY)) * BUFFER_SCREEN_SIZE / float2(CellsX, CellsY);
            color = any(inCell < 1.0) ? lerp(color, float3(0.0, 0.9, 0.9), 0.6) : color;
            float4 own = tex2Dfetch(Drops, cell);
            if (own.z > 0.0)
            {
                float2 at = (uv - own.xy) * BUFFER_SCREEN_SIZE;
                float2 path = tex2Dfetch(Motion, cell).xy * 0.25 * BUFFER_SCREEN_SIZE;
                float along = saturate(dot(at, path) / max(dot(path, path), 0.0001));
                if (length(at - path * along) < 1.0)
                {
                    color = float3(0.2, 0.4, 1.0);
                }
                if (length(at) < 3.0)
                {
                    color = lerp(float3(1.0, 1.0, 0.0), float3(1.0, 0.0, 0.0), saturate(own.z / MaxRadius * 2.0 - 1.0));
                }
            }
        }
        return float4(saturate(color), 1.0);
    }

    // One large drop on the glass in the middle of the screen, drawn as rain's drops are.
    float3 Drop(float2 uv, float3 color)
    {
        float2 size = BUFFER_SCREEN_SIZE;
        float radius = 0.16 * size.y;
        float2 d = (uv - 0.5) * size / radius;
        float r = length(d);
        if (r >= 1.0)
        {
            return color;
        }
        float3 seen = DropSeen(float2(0.5, 0.5), d, sqrt(1.0 - r * r), 0.0, Byte(ByteDropFocus) / 255.0);
        // Edge blended over 1.5 px.
        return lerp(color, saturate(seen), saturate((1.0 - r) * radius / 1.5));
    }

    // Bridge check: a bar for each ramp byte, its height the value read, green when exact and red when not; on the left,
    // a square green when every byte is exact.
    float3 Bars(float2 pos, float3 color)
    {
        float2 size = BUFFER_SCREEN_SIZE;
        float2 lo = size * float2(0.1, 0.72);
        float2 hi = size * float2(0.9, 0.86);
        if (any(pos < lo) || any(pos >= hi))
        {
            return color;
        }
        float2 t = (pos - lo) / (hi - lo);
        if (t.x < 0.04)
        {
            int wrong = 0;
            [loop]
            for (int i = 0; i < RampBytes; i++)
            {
                wrong += Byte(ByteRamp + i) != i ? 1 : 0;
            }
            return wrong == 0 ? float3(0.1, 0.85, 0.2) : float3(0.95, 0.1, 0.1);
        }
        if (t.x < 0.05)
        {
            return float3(0.08, 0.08, 0.08);
        }
        int k = min(int((t.x - 0.05) / 0.95 * RampBytes), RampBytes - 1);
        int value = Byte(ByteRamp + k);
        float3 bar = value == k ? float3(0.1, 0.85, 0.2) : float3(0.95, 0.1, 0.1);
        return 1.0 - t.y <= value / 255.0 ? bar : float3(0.08, 0.08, 0.08);
    }

    // Whether the HUD is looked for: with a look, rain on the screen, or the test, where it isn't hidden, as by the fisheye.
    bool HudWanted()
    {
        return Ready() && (Flags() & FlagFisheye) == 0 && (Field(FieldLookFlags) & LookHudHidden) == 0 && (Field(FieldClearDay) + Field(FieldRainyDay) + Field(FieldNight) + Field(FieldScreenRain) > 0
            || (Field(FieldLookFlags) & LookTestHudMask) != 0);
    }

    // Most, or least, of the values along an axis within HudReach. The most across and down, then the least across and
    // down, fill gaps narrower than twice that and leave the outline where it was.
    float4 PS_HudMark(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (!HudWanted())
        {
            return float4(0.0, 0.0, 0.0, 0.0);
        }
        float most = 0.0;
        [unroll]
        for (int i = -HudTaps; i <= HudTaps; i++)
        {
            float alpha = tex2Dlod(ReShade::BackBuffer, float4(uv.x + i * HudReach / HudTaps / Aspect, uv.y, 0.0, 0.0)).a;
            most = max(most, alpha < HudLeast ? 0.0 : saturate((1.0 - alpha) * HudGain));
        }
        return float4(most, 0.0, 0.0, 0.0);
    }

    float4 PS_HudWiden(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float most = 0.0;
        if (HudWanted())
        {
            [unroll]
            for (int i = -HudTaps; i <= HudTaps; i++)
            {
                most = max(most, tex2Dlod(HudAcross, float4(uv.x, uv.y + i * HudReach / HudTaps, 0.0, 0.0)).x);
            }
        }
        return float4(most, 0.0, 0.0, 0.0);
    }

    float4 PS_HudNarrowAcross(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (!HudWanted())
        {
            return float4(0.0, 0.0, 0.0, 0.0);
        }
        float least = 1.0;
        [unroll]
        for (int i = -HudTaps; i <= HudTaps; i++)
        {
            least = min(least, tex2Dlod(Hud, float4(uv.x + i * HudReach / HudTaps / Aspect, uv.y, 0.0, 0.0)).x);
        }
        return float4(least, 0.0, 0.0, 0.0);
    }

    float4 PS_HudNarrow(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (!HudWanted())
        {
            return float4(0.0, 0.0, 0.0, 0.0);
        }
        float least = 1.0;
        [unroll]
        for (int i = -HudTaps; i <= HudTaps; i++)
        {
            least = min(least, tex2Dlod(HudAcross, float4(uv.x, uv.y + i * HudReach / HudTaps, 0.0, 0.0)).x);
        }
        return float4(least, 0.0, 0.0, 0.0);
    }

    float4 PS_KeepFlash(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        return tex2Dfetch(Flash, int2(pos.xy));
    }

    // Counts from Flash debug's turning on: frames, those without a bridge, and those without depth; then jumps of the look's
    // strength, the sky's share, and the brightness; then their last values.
    float4 PS_Flash(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (!DebugFlash)
        {
            return float4(0.0, 0.0, 0.0, 0.0);
        }
        int k = int(pos.x);
        float4 counts = tex2Dfetch(FlashLast, int2(0, 0));
        float4 jumps = tex2Dfetch(FlashLast, int2(1, 0));
        float4 last = tex2Dfetch(FlashLast, int2(2, 0));
        bool ready = Ready();
        bool depth = DepthWorks();
        if (k == 0)
        {
            return counts + float4(1.0, ready ? 0.0 : 1.0, depth ? 0.0 : 1.0, 0.0);
        }
        float look = ready ? Share(FieldClearDay) + Share(FieldRainyDay) + Share(FieldNight) : 0.0;
        float sky = 0.0;
        float light = 0.0;
        [loop]
        for (int i = 0; i < 144; i++)
        {
            float2 at = (float2(i % 16, i / 16) + 0.5) / float2(16.0, 9.0);
            sky += IsSky(at) ? 1.0 / 144.0 : 0.0;
            light += Luma(tex2Dlod(ReShade::BackBuffer, float4(at, 0.0, 0.0)).rgb) / 144.0;
        }
        if (k == 1)
        {
            bool first = counts.x < 1.0;
            return first ? jumps : jumps + float4(abs(look - last.x) > 0.1 ? 1.0 : 0.0, abs(sky - last.y) > 0.15 ? 1.0 : 0.0, abs(light - last.z) > 0.08 ? 1.0 : 0.0, 0.0);
        }
        return float4(look, sky, light, 0.0);
    }

    // A digit's cover at a place in its cell, 3 dots by 5.
    bool Digit(int digit, int2 dot)
    {
        static const int Dots[10] = { 31599, 11415, 29671, 29647, 23497, 31183, 31215, 29257, 31727, 31695 };
        return all(dot >= 0) && dot.x < 3 && dot.y < 5 && ((Dots[digit] >> (14 - dot.x - 3 * dot.y)) & 1) != 0;
    }

    // Six rows of a number each, with the row's own in front, in the screen's top middle.
    float3 FlashRows(int2 p, float3 color)
    {
        int size = max(2, BUFFER_HEIGHT / 360);
        int2 cell = int2(4 * size, 7 * size);
        int2 at = p - int2(BUFFER_WIDTH / 2 - 5 * cell.x, 8 * size);
        if (any(at < 0) || at.x >= 10 * cell.x || at.y >= 6 * cell.y)
        {
            return color;
        }
        int row = at.y / cell.y;
        int column = at.x / cell.x;
        int2 dot = int2((at.x % cell.x) / size, (at.y % cell.y) / size - 1);
        float4 values = tex2Dfetch(Flash, int2(row / 3, 0));
        int value = int(row % 3 == 0 ? values.x : row % 3 == 1 ? values.y : values.z);
        int digit = row + 1;
        if (column > 0)
        {
            [unroll]
            for (int i = 9; i > 1; i--)
            {
                if (column == i)
                {
                    digit = value % 10;
                }
                value /= 10;
            }
        }
        bool lit = column != 1 && Digit(digit, dot);
        return lit ? (column == 0 ? float3(1.0, 0.8, 0.2) : float3(1.0, 1.0, 1.0)) : color * 0.2;
    }

    float4 PS_KeepMeter(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        return tex2Dfetch(Meter, int2(0, 0));
    }

    // Average of 16x9 places in the frame; at once when the look turns on.
    float4 PS_Meter(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (!Ready() || Field(FieldRainyDay) == 0)
        {
            return float4(0.0, 0.0, 0.0, 0.0);
        }
        float sum = 0.0;
        [loop]
        for (int i = 0; i < 144; i++)
        {
            sum += Matched(Luma(tex2Dlod(Lens, float4((float2(i % 16, i / 16) + 0.5) / float2(16.0, 9.0), 0.0, 0.0)).rgb));
        }
        float now = max(sum / 144.0, 0.001);
        float last = tex2Dfetch(MeterLast, int2(0, 0)).x;
        return float4(last > 0.0 ? lerp(last, now, 1.0 - exp(-FrameTime / 1000.0 / MeterTime)) : now, 0.0, 0.0, 0.0);
    }

    // A look's tone curve: a smooth line through its points, with their slopes.
    float Curve(int look, float x)
    {
        x = saturate(x);
        int i = look * CurvePoints;
        [unroll]
        for (int k = 1; k < CurvePoints - 1; k++)
        {
            i += x >= Curves[look * CurvePoints + k].x ? 1 : 0;
        }
        float3 a = Curves[i];
        float3 b = Curves[i + 1];
        float width = b.x - a.x;
        float t = saturate((x - a.x) / width);
        float t2 = t * t;
        float t3 = t2 * t;
        return (2.0 * t3 - 3.0 * t2 + 1.0) * a.y + (t3 - 2.0 * t2 + t) * width * a.z + (3.0 * t2 - 2.0 * t3) * b.y + (t3 - t2) * width * b.z;
    }

    // Hue, deg, 0 for red, and saturation, 0 to 1.
    float2 HueSaturation(float3 c)
    {
        float top = max(c.r, max(c.g, c.b));
        float range = top - min(c.r, min(c.g, c.b));
        float hue = 0.0;
        if (range > 0.00001)
        {
            hue = top == c.r ? (c.g - c.b) / range : top == c.g ? (c.b - c.r) / range + 2.0 : (c.r - c.g) / range + 4.0;
            hue = 60.0 * (hue < 0.0 ? hue + 6.0 : hue);
        }
        return float2(hue, top > 0.0 ? range / max(top, 0.0001) : 0.0);
    }

    // One look's settings: orange and green are the saturation left in them, vivid orange from keepFrom to keepTo's
    // saturation left as it is; shadow, mid, and high are the colors added by brightness.
    struct Style
    {
        int look;
        float brightness;
        float contrast;
        float saturation;
        float orange;
        float keepFrom;
        float keepTo;
        float green;
        float tint;
        float3 shadow;
        float3 mid;
        float3 high;
        float corners;
    };

    // The frame's colors in a look, aside from the sky's.
    float3 Toned(Style st, float3 c)
    {
        float2 hs = HueSaturation(c);
        float luma = Luma(c);
        // Vivid colors go by their brightest channel, so red paint and lamps, low in luma, aren't darkened.
        float bright = lerp(luma, max(c.r, max(c.g, c.b)), smoothstep(0.45, 0.8, hs.y));
        // Enhanced's street lights are a stronger orange; yellower colors, such as the drift effects', aren't.
        float keep = EnhancedMatch > 0.0 && st.look == LookNight ? 0.16 * (1.0 - smoothstep(34.0, 42.0, hs.x)) : 0.0;
        float orange = smoothstep(14.0, 26.0, hs.x) * (1.0 - smoothstep(62.0, 80.0, hs.x)) * (1.0 - smoothstep(st.keepFrom + keep, st.keepTo + keep, hs.y));
        float green = smoothstep(62.0, 85.0, hs.x) * (1.0 - smoothstep(150.0, 175.0, hs.x));
        c = lerp(luma, c, st.saturation * lerp(1.0, st.orange, orange) * lerp(1.0, st.green, green));
        float x = bright * st.brightness;
        if (st.look == LookRainyDay)
        {
            float meter = tex2Dfetch(Meter, int2(0, 0)).x;
            x = pow(saturate(x), clamp(1.0 + MeterShare * (log(MeterTarget) / log(clamp(meter, 0.01, 0.95)) - 1.0), 1.0, MeterMost));
        }
        c *= lerp(x, Curve(st.look, x), st.contrast) / max(bright, 0.001);
        // Added colors fade out toward black, so black bars and fades stay black, and in vivid colors.
        c = saturate(c);
        float y = Luma(c);
        float low = 1.0 - smoothstep(0.08, 0.30, y);
        float high = smoothstep(0.45, 0.85, y);
        float3 added = low * st.shadow + high * st.high + (1.0 - low) * (1.0 - high) * st.mid;
        return c + added * st.tint * saturate(y / 0.02) * (1.0 - 0.7 * smoothstep(0.35, 0.8, HueSaturation(c).y));
    }

    // A color at a brightness, in the sky's tint.
    float3 Tinted(float3 tint, float luma)
    {
        return tint * (luma / Luma(tint));
    }

    float3 Finished(float3 c, float2 uv, float corners)
    {
        float r = length((uv - 0.5) * float2(1.25, 1.0)) / 0.8;
        return saturate(c) * (1.0 - corners * smoothstep(0.35, 1.0, r));
    }

    // Clear day: shadows and mids deeper, clouds cream, and the sky's blue deepened, by how blue it is and toward the top.
    float3 ClearDay(float3 color, float2 uv, float sky)
    {
        Style st;
        st.look = LookClearDay;
        st.brightness = ClearBrightness;
        st.contrast = ClearContrast;
        st.saturation = ClearSaturation;
        st.orange = 1.0;
        st.keepFrom = 0.0;
        st.keepTo = 0.01;
        st.green = 0.95;
        st.tint = ClearTint;
        st.shadow = float3(0.004, 0.0, 0.004);
        st.mid = float3(0.0, 0.0, 0.0);
        st.high = float3(0.012, 0.004, -0.022);
        float3 c = Toned(st, color);
        float excess = color.b - color.r;
        float blue = saturate(excess * 3.2 + 0.3 * saturate(1.0 - uv.y / 0.45)) * smoothstep(-0.01, 0.03, excess);
        blue = saturate(blue * ClearSky) * sky;
        c = lerp(c, Tinted(float3(0.70, 1.06, 1.25), Luma(saturate(c)) * (1.0 - 0.38 * blue)), blue);
        return Finished(c, uv, ClearCorners);
    }

    // Rainy day: darker, dull, and grey-violet, with a blue-violet sky.
    float3 RainyDay(float3 color, float2 uv, float sky)
    {
        Style st;
        st.look = LookRainyDay;
        st.brightness = RainyBrightness;
        st.contrast = RainyContrast;
        st.saturation = RainySaturation;
        st.orange = 0.45;
        st.keepFrom = 0.42;
        st.keepTo = 0.60;
        st.green = 0.6;
        st.tint = RainyTint;
        st.shadow = float3(0.011, -0.006, 0.018);
        st.mid = float3(0.012, -0.008, 0.024);
        st.high = float3(-0.004, -0.005, 0.050);
        float3 c = Toned(st, color);
        float luma = Luma(saturate(c));
        c = lerp(c, Tinted(float3(0.94, 0.985, 1.26), luma), sky * RainySky * (1.0 - 0.3 * smoothstep(0.75, 0.98, luma)));
        return Finished(c * (1.0 - 0.08 * sky), uv, RainyCorners);
    }

    // The frame's mean color in the sky beside a pixel that isn't sky, in the places SkyCover looks at, and 1; or 0 with none.
    // at is the pixel's place for its depth.
    float4 SkyBeside(float2 uv, float2 at)
    {
        float4 sum = 0.0;
        if (IsSky(at))
        {
            return sum;
        }
        [unroll]
        for (int y = -1; y <= 1; y++)
        {
            [unroll]
            for (int x = -1; x <= 1; x++)
            {
                float2 offset = float2(x, y) * 2.0 * BUFFER_PIXEL_SIZE;
                sum += IsSky(at + offset) ? float4(tex2Dlod(Lens, float4(uv + offset, 0.0, 0.0)).rgb, 1.0) : 0.0;
            }
        }
        return sum.a > 0.0 ? sum / sum.a : sum;
    }

    // Night's color with the sky's tint, by how much of the pixel is sky.
    float3 NightTinted(Style st, float3 color, float sky, float clouds)
    {
        float3 c = Toned(st, color);
        float luma = Luma(saturate(c));
        return lerp(c, Tinted(lerp(float3(0.50, 1.08, 1.70), float3(0.65, 1.08, 1.25), clouds), luma), sky * NightSky * (1.0 - smoothstep(0.75, 0.98, luma)));
    }

    // Night: orange light white, shadows blue-violet, and lit roads cyan-white. The sky is teal under rain clouds and near
    // black without, aside from the moon and stars; far hills are darkened with it, aside from their lights. own is the
    // frame's own brightness there, at its place for its depth, and beside is SkyBeside's.
    float3 NightTime(float3 color, float own, float2 uv, float2 at, float sky, float far, float4 beside)
    {
        float clouds = Share(FieldNightClouds);
        Style st;
        st.look = LookNight;
        st.brightness = NightBrightness;
        st.contrast = NightContrast;
        st.saturation = NightSaturation;
        st.orange = 1.0 - NightLamps;
        st.keepFrom = 0.62;
        st.keepTo = 0.80;
        st.green = 0.6;
        st.tint = NightTint;
        st.shadow = lerp(float3(0.004, -0.005, 0.042), float3(0.007, -0.005, 0.030), clouds);
        st.mid = lerp(float3(-0.034, 0.004, 0.062), float3(-0.030, 0.004, 0.046), clouds);
        st.high = lerp(float3(-0.052, 0.009, 0.070), float3(-0.050, 0.011, 0.045), clouds);
        float3 c = NightTinted(st, color, sky, clouds);
        float before = Luma(color);
        float dark = 0.0;
        if (sky > 0.0 && clouds < 1.0)
        {
            dark = NightSkyDark * sky * (1.0 - SkyLight(Lens, uv, at, own));
        }
        dark += NightHillsDark * far * (1.0 - smoothstep(FarKeepFrom, FarKeepTo, before));
        float left = 1.0 - dark * (1.0 - clouds);
        if (beside.a > 0.0)
        {
            // Darkened only down to the sky beside it: a leaf's edge is dark already, and would be a line around the tree.
            float level = Luma(saturate(NightTinted(st, Matched(beside.rgb), 1.0, clouds))) * (1.0 - NightSkyDark * (1.0 - clouds));
            left = max(left, min(1.0, level / max(Luma(saturate(c)), 0.0001)));
        }
        return Finished(c * left, uv, NightCorners);
    }

    // The frame in the looks showing, each by its strength.
    float3 Look(int2 p, float2 uv, float3 color)
    {
        if (!Ready())
        {
            return color;
        }
        float3 share = float3(Share(FieldClearDay), Share(FieldRainyDay), Share(FieldNight));
        float whole = saturate(share.x + share.y + share.z);
        if (whole <= 0.0)
        {
            return color;
        }
        // The place in the frame as rendered, for its depth. An if, as || would call FisheyeSource, which sets at, always.
        float2 at = uv;
        bool inside = true;
        if ((Flags() & FlagFisheye) != 0)
        {
            inside = FisheyeSource(uv, Hundredths(FieldRenderFov), Hundredths(FieldFisheyeFov), at);
        }
        float sky = 0.0;
        float far = 0.0;
        if (inside && DepthWorks())
        {
            // Vivid parts over the sky, such as the HUD's bars and neon, are left out.
            float plain = 1.0 - smoothstep(0.55, 0.75, HueSaturation(color).y) * smoothstep(0.18, 0.32, max(color.r, max(color.g, color.b)));
            float cover = SkyCover(at);
            float depth = SceneDepth(at);
            float haze = smoothstep(HazeFrom, max(HazeTo, HazeFrom + 0.001), depth);
            sky = max(cover, haze) * plain;
            far = smoothstep(FarFrom, max(FarTo, FarFrom + 0.001), depth) * (1.0 - max(cover, haze)) * plain;
            if (DebugSky)
            {
                return lerp(color, cover > 0.0 ? float3(1.0, 0.0, 1.0) : float3(1.0, 1.0, 0.0), 0.5 * max(cover, haze));
            }
        }
        // The HUD's bright parts, and its solid panels, keep their colors. Its shadows take the look, and so does orange
        // light seen through it. By day, sky between letters is bright too, up to about 0.95, so over it only what is
        // brighter is kept.
        float2 hs = HueSaturation(color);
        float orange = smoothstep(14.0, 26.0, hs.x) * (1.0 - smoothstep(62.0, 80.0, hs.x)) * (1.0 - smoothstep(0.62, 0.80, hs.y));
        float daySky = sky * saturate(share.x + share.y);
        float bright = smoothstep(lerp(0.50, 0.955, daySky), lerp(0.85, 0.995, daySky), max(color.r, max(color.g, color.b)));
        float hud = HudAt(uv) * bright * (1.0 - orange);
        hud = HudKeep * max(hud, inside ? PanelAt(at) : 0.0);
        float3 looked = color * (1.0 - whole);
        float3 matched = Matched(color);
        if (share.x > 0.0)
        {
            looked += ClearDay(matched, uv, sky) * share.x;
        }
        if (share.y > 0.0)
        {
            looked += RainyDay(matched, uv, sky) * share.y;
        }
        if (share.z > 0.0)
        {
            float4 beside = 0.0;
            if (sky > 0.0)
            {
                beside = SkyBeside(uv, at);
            }
            looked += NightTime(matched, Luma(color), uv, at, sky, far, beside) * share.z;
        }
        if ((Field(FieldLookFlags) & LookFadedBlacks) != 0)
        {
            looked = lerp(looked, lerp(FadedBlack, FadedWhite, looked), whole);
        }
        // Noise of up to one step of 8 bits, against bands where the curves stretch the frame's steps; none in black.
        float noise = Random(p, 31) + Random(p, 32) - 1.0;
        return lerp(saturate(looked + noise / 255.0 * whole * saturate(Luma(looked) * 64.0)), color, hud);
    }

    float4 PS_Final(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        int flags = Flags();
        float3 color = tex2Dfetch(Wet, int2(pos.xy)).rgb;
        if ((flags & FlagEffects) != 0)
        {
            float night = Share(FieldDarkness);
            // Clipped red whitens where it fills the pixels around it: a lamp's middle, with a red rim; thin and distant
            // lights stay red. Measured at full size, as quarter-size blocks show as steps.
            if (color.r >= 0.9)
            {
                float lamp = smoothstep(0.6, 1.0, ClippedShare(uv)) * Share(FieldLampClip) * night;
                color = lerp(color, LampWhite, lamp);
            }
            color += (tex2D(Halo, uv).rgb * 0.6 + tex2D(Star, uv).rgb * 0.35) * Share(FieldGlare) * night;
            color = saturate(color);
        }
        color = Look(int2(pos.xy), uv, color);
        if (Ready() && (Field(FieldLookFlags) & LookTestHudMask) != 0)
        {
            color = max(HudAt(uv), PanelAt(uv));
        }
        if ((flags & FlagTestDrop) != 0)
        {
            color = Drop(uv, color);
        }
        if ((flags & FlagTestBridge) != 0)
        {
            color = Bars(pos.xy, color);
        }
        if (DebugFlash)
        {
            color = FlashRows(int2(pos.xy), color);
        }
        return float4(color, 1.0);
    }

    technique DriftPhysicsV < ui_label = "DriftPhysicsV"; ui_tooltip = "DriftPhysicsV's looks, rain on the screen, and dash cam effects, with ReShade effects on in its ReShade menu. First in the list."; >
    {
        pass Areas
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_Areas;
            RenderTarget = AreasTex;
        }
        pass Clean
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_Clean;
            RenderTarget = CleanTex;
        }
        pass Lens
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_Lens;
            RenderTarget = LensTex;
        }
        pass HudMark
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_HudMark;
            RenderTarget = HudAcrossTex;
        }
        pass HudWiden
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_HudWiden;
            RenderTarget = HudTex;
        }
        pass HudNarrowAcross
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_HudNarrowAcross;
            RenderTarget = HudAcrossTex;
        }
        pass HudNarrow
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_HudNarrow;
            RenderTarget = HudTex;
        }
        pass KeepFlash
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_KeepFlash;
            RenderTarget = FlashLastTex;
        }
        pass Flash
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_Flash;
            RenderTarget = FlashTex;
        }
        pass KeepMeter
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_KeepMeter;
            RenderTarget = MeterLastTex;
        }
        pass Meter
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_Meter;
            RenderTarget = MeterTex;
        }
        pass KeepClock
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_KeepClock;
            RenderTarget = ClockLastTex;
        }
        pass Clock
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_Clock;
            RenderTarget = ClockTex;
        }
        pass KeepScreenClock
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_KeepScreenClock;
            RenderTarget = ScreenClockLastTex;
        }
        pass ScreenClock
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_ScreenClock;
            RenderTarget = ScreenClockTex;
        }
        pass KeepScreenDrops
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_KeepScreenDrops;
            RenderTarget = ScreenPlacesLastTex;
        }
        pass ScreenPlaces
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_ScreenPlaces;
            RenderTarget = ScreenPlacesTex;
        }
        pass KeepDrops
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_KeepDrops;
            RenderTarget0 = DropsLastTex;
            RenderTarget1 = MotionLastTex;
            RenderTarget2 = SplashLastTex;
        }
        pass Drops
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_Drops;
            RenderTarget0 = DropsTex;
            RenderTarget1 = MotionTex;
            RenderTarget2 = SplashTex;
        }
        pass KeepSpecks
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_KeepSpecks;
            RenderTarget = SpecksLastTex;
        }
        pass Specks
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_Specks;
            RenderTarget = SpecksTex;
        }
        pass KeepFilm
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_KeepFilm;
            RenderTarget = FilmLastTex;
        }
        pass Film
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_Film;
            RenderTarget = FilmTex;
        }
        pass SceneAcross
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_SceneAcross;
            RenderTarget = SceneAcrossTex;
        }
        pass SceneBlur
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_SceneBlur;
            RenderTarget = SceneBlurTex;
        }
        pass Wet
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_Wet;
            RenderTarget = WetTex;
        }
        // 6 vertices for each of ScreenCellsX by ScreenCellsY drops.
        pass ScreenDrops
        {
            VertexCount = 864;
            PrimitiveTopology = TRIANGLELIST;
            VertexShader = VS_ScreenDrops;
            PixelShader = PS_ScreenDrops;
            RenderTarget = WetTex;
            BlendEnable = true;
            SrcBlend = SRCALPHA;
            DestBlend = INVSRCALPHA;
        }
        pass Bright
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_Bright;
            RenderTarget = BrightTex;
        }
        pass Across
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_Across;
            RenderTarget = AcrossTex;
        }
        pass Halo
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_Halo;
            RenderTarget = HaloTex;
        }
        pass Star
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_Star;
            RenderTarget = StarTex;
        }
        pass Final
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_Final;
        }
    }
}
