// DriftPhysicsV's dash cam render test, milestone 1 of the dash cam realism plan: reads the bridge that DriftPhysicsV
// draws along the screen's top edge, paints over it, and draws the tests it turns on. The bridge's layout matches
// DriftPhysicsV/BridgeData.cs.

#include "ReShade.fxh"

namespace DashCamTest
{
    // Width and height of a bridge block, px; and the bridge's version.
    static const int Block = 4;
    static const int Version = 1;
    static const int FlagTestBridge = 2;
    static const int FlagTestDrop = 4;
    static const int FlagTestFisheye = 8;
    // Offsets of the values in the bytes after the magic block.
    static const int ByteVersion = 0;
    static const int ByteFlags = 1;
    static const int ByteRenderFov = 3;
    static const int ByteFisheyeFov = 5;
    static const int ByteRamp = 7;
    static const int RampBytes = 256;

    texture CleanTex { Width = BUFFER_WIDTH; Height = BUFFER_HEIGHT; Format = RGBA8; };
    sampler Clean { Texture = CleanTex; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; };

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

    // Two bytes, high first, in hundredths.
    float Fixed(int k)
    {
        return (Byte(k) * 256 + Byte(k + 1)) / 100.0;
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
        float3 seen = (tex2D(Clean, look).rgb * 2.0 + tex2D(Clean, look + float2(px.x, 0.0)).rgb + tex2D(Clean, look - float2(px.x, 0.0)).rgb
            + tex2D(Clean, look + float2(0.0, px.y)).rgb + tex2D(Clean, look - float2(0.0, px.y)).rgb) / 6.0;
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

    float4 PS_Main(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        int flags = Flags();
        float3 color = tex2Dfetch(Clean, int2(pos.xy)).rgb;
        float renderFov = Fixed(ByteRenderFov);
        float fisheyeFov = Fixed(ByteFisheyeFov);
        if ((flags & FlagTestFisheye) != 0 && renderFov > 1.0 && fisheyeFov > 1.0)
        {
            float2 source;
            color = FisheyeSource(uv, renderFov, fisheyeFov, source) ? tex2D(Clean, source).rgb : float3(0.0, 0.0, 0.0);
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

    technique DashCamTest < ui_label = "DriftPhysicsV dash cam test"; ui_tooltip = "Reads DriftPhysicsV's bridge; tests are turned on in its Debug > Render test menu."; >
    {
        pass Clean
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_Clean;
            RenderTarget = CleanTex;
        }
        pass Main
        {
            VertexShader = PostProcessVS;
            PixelShader = PS_Main;
        }
    }
}
