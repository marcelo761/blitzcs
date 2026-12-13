using System.Numerics;

namespace Blitz3DCS.Graphics.D3D11;

/// <summary>A source-compatible directional, point, or spot light for one rendered scene.</summary>
public readonly record struct D3D11Light(
    int Type,
    Vector3 Position,
    Vector3 Direction,
    Vector3 Color,
    float Range,
    float LinearAttenuation,
    float InnerConeRadians,
    float OuterConeRadians);

/// <summary>Per-mesh legacy lighting and rasterization settings.</summary>
public readonly record struct D3D11LightingDrawState(int Effects, float Shininess, int Blend = 0, int DepthMode = 0, bool Wireframe = false)
{
    /// <summary>Preserves the renderer's historical vertex-colored, unlit default.</summary>
    public static D3D11LightingDrawState Default => new(Effects: 35, Shininess: 0);
}


/// <summary>Dedicated video memory reported by the Linux graphics driver in bytes.</summary>
public readonly record struct D3D11VideoMemory(ulong Total, ulong Available)
{
    /// <summary>Derives totals from adapter facts: the free amount is the OS budget minus current usage, never negative.</summary>
    public static D3D11VideoMemory FromAdapterValues(ulong dedicatedVideoMemory, ulong budget, ulong currentUsage) =>
        new(dedicatedVideoMemory != 0 ? dedicatedVideoMemory : budget, budget > currentUsage ? budget - currentUsage : 0);

    /// <summary>Converts a byte count to the signed 32-bit value exposed to BASIC, saturating instead of wrapping.</summary>
    public static int ToBasicInteger(ulong bytes) => bytes > int.MaxValue ? int.MaxValue : (int)bytes;
}

public static class D3D11Capabilities { public static bool SupportsWindowed3D => OperatingSystem.IsLinux(); }
