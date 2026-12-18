using System.Numerics;
using System.Runtime.InteropServices;

namespace BlitzCS.NativeInterop;

/// <summary>The active legacy device backed by the managed engine on its graphics thread.</summary>
public abstract class LegacyDirect3DDevice
{
    [ThreadStatic] private static LegacyDirect3DDevice? current;
    private const int FirstToken = -0x40000001;
    private static int nextToken = FirstToken + 1;
    private NativeDirect3DDevice7? nativeDevice;

    static LegacyDirect3DDevice() => AppContext.SetData("__BlitzCS.LegacyDevicePointerResolver",
        (Func<int, (bool Handled, nint Address)>)ResolvePointer);

    private static (bool Handled, nint Address) ResolvePointer(int token)
    {
        if (token > FirstToken || token < Volatile.Read(ref nextToken)) return (false, 0);
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64 || current is not { } device || device.Token != token)
            return (true, 0);
        return (true, (device.nativeDevice ??= new NativeDirect3DDevice7(device)).Address);
    }

    public static LegacyDirect3DDevice? Current => current;
    public int Token { get; } = Interlocked.Decrement(ref nextToken);
    public bool IsActive => ReferenceEquals(current, this);

    protected void Activate() => current = this;
    protected static void Deactivate()
    {
        var device = current;
        current = null;
        device?.nativeDevice?.Release();
        if (device is not null) device.nativeDevice = null;
    }

    public abstract int Width { get; }
    public abstract int Height { get; }
    public abstract void Clear(Vector3 color, bool clearColor, bool clearDepth);
    public abstract void SetViewport(int x, int y, int width, int height);
    public abstract void DrawTriangles(ReadOnlySpan<LegacyDirect3DVertex> vertices, ReadOnlySpan<uint> indices,
        Matrix4x4 transform, LegacyDirect3DRenderState state);
    public abstract void EndScene();
}

public readonly record struct LegacyDirect3DVertex(Vector3 Position, Vector3 Normal, Vector4 Color);
public readonly record struct LegacyDirect3DRenderState(bool Wireframe, bool DepthTest, bool DepthWrite, bool AlphaBlend, bool DoubleSided);
