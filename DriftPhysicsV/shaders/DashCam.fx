// DriftPhysicsV's dash cam shader, run by ReShade on the finished frame: reads the bridge that DriftPhysicsV draws along
// the screen's top edge, paints over it, and draws the dash cam's effects: the fisheye, taillight centers overexposed to
// white, and glare around bright lights; with Debug > Render test's tests. The bridge's layout matches
// DriftPhysicsV/BridgeData.cs.

#include "ReShade.fxh"

namespace DashCam
{
    // Width and height of a bridge block, px; and the bridge's version.
    static const int Block = 4;
    static const int Version = 2;
    static const int FlagTestBridge = 2;
    static const int FlagTestDrop = 4;
    static const int FlagFisheye = 8;
    static const int FlagEffects = 16;
    // After the magic block: version, flags, and a spare byte, then two-byte fields, high byte first.
    static const int ByteVersion = 0;
    static const int ByteFlags = 1;
    static const int FieldRenderFov = 0;
    static const int FieldFisheyeFov = 1;
    static const int FieldDarkness = 2;
    static const int FieldLampClip = 3;
    static const int FieldGlare = 4;
    static const int FieldStampX = 13;
    static const int Fields = 17;
    static const int ByteRamp = 3 + 2 * Fields;
    static const int RampBytes = 256;

    // Glare: brightest channel where a pixel starts to glare, near clipping, so light sources glare and lit paint and
    // plates don't; star arms' length, in quarter-size texels, and their taps.
    static const float GlareFrom = 0.97;
    static const float StarLength = 24.0;
    static const int StarTaps = 12;
    // Overexposed lamp center's color, yellow-white as a camera's clipped red.
    static const float3 LampWhite = float3(1.0, 0.93, 0.82);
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

    float3 BlockColor(int i)
    {
        return tex2Dfetch(ReShade::BackBuffer, int2(i * Block + Block / 2, Block / 2)).rgb;
    }

    bool Present()
    {
        int3 magic = int3(round(BlockColor(0) * 255.0));
        return all(magic == int3(0xD1, 0x7E, 0x29));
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

    // 0 with no bridge, or one of another version.
    int Flags()
    {
        return Present() && Byte(ByteVersion) == Version ? Byte(ByteFlags) : 0;
    }

    // Blocks the bridge covers, the magic block included.
    int Blocks(int flags)
    {
        int bytes = ByteRamp + ((flags & FlagTestBridge) != 0 ? RampBytes : 0);
        return 1 + (bytes + 2) / 3;
    }

    // Frame with the bridge painted over by the row below it.
    float4 PS_Clean(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        int2 p = int2(pos.xy);
        if (p.y < Block && Present() && p.x < Blocks(Flags()) * Block)
        {
            return tex2Dfetch(ReShade::BackBuffer, int2(p.x, Block));
        }
        return tex2Dfetch(ReShade::BackBuffer, p);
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
            float4 stamp = float4(Share(FieldStampX), Share(FieldStampX + 1), Share(FieldStampX + 2), Share(FieldStampX + 3));
            if (stamp.z > 0.0 && all(uv >= stamp.xy) && all(uv <= stamp.xy + stamp.zw))
            {
                return tex2Dfetch(Clean, int2(pos.xy));
            }
            float2 source;
            return FisheyeSource(uv, renderFov, fisheyeFov, source) ? float4(SharpClean(source), 1.0) : float4(0.0, 0.0, 0.0, 1.0);
        }
        return tex2Dfetch(Clean, int2(pos.xy));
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
                sum += ClippedRed(tex2Dlod(Lens, float4(uv + px * float2(x, y), 0.0, 0.0)).rgb);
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
            float3 c = tex2D(Lens, uv + offset).rgb;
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

    // One large drop on the glass in the middle of the screen. A drop is a small lens: it shows a shrunk, flipped view
    // of the scene around it.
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
        float h = sqrt(1.0 - r * r);
        float3 normal = normalize(float3(d, h));
        float2 look = 0.5 - d * radius * 2.5 / size;
        float2 px = BUFFER_PIXEL_SIZE * 2.0;
        float3 seen = (tex2D(Lens, look).rgb * 2.0 + tex2D(Lens, look + float2(px.x, 0.0)).rgb + tex2D(Lens, look - float2(px.x, 0.0)).rgb
            + tex2D(Lens, look + float2(0.0, px.y)).rgb + tex2D(Lens, look - float2(0.0, px.y)).rgb) / 6.0;
        // Darker where the surface turns away; a highlight from above left.
        seen *= lerp(0.55, 1.0, smoothstep(0.0, 0.6, h));
        seen += pow(saturate(dot(normal, normalize(float3(-0.4, -0.5, 0.8)))), 60.0) * 0.8;
        // Edge blended over 1.5 px.
        return lerp(color, seen, saturate((1.0 - r) * radius / 1.5));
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

    float4 PS_Final(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        int flags = Flags();
        float3 color = tex2Dfetch(Lens, int2(pos.xy)).rgb;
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
        if ((flags & FlagTestDrop) != 0)
        {
            color = Drop(uv, color);
        }
        if ((flags & FlagTestBridge) != 0)
        {
            color = Bars(pos.xy, color);
        }
        return float4(color, 1.0);
    }

    technique DashCam < ui_label = "DriftPhysicsV dash cam"; ui_tooltip = "Dash cam effects from DriftPhysicsV, with ReShade effects on in its Car Camera menu. First in the list."; >
    {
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
