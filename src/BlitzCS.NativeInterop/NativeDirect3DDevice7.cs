using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;

namespace BlitzCS.NativeInterop;

/// <summary>Native x64 COM face backed by the active managed renderer.</summary>
internal sealed unsafe class NativeDirect3DDevice7
{
    private const uint Ok = 0, NotImpl = 0x80004001, NoInterface = 0x80004002, Pointer = 0x80004003,
        Fail = 0x80004005, InvalidArg = 0x80070057, DeviceLost = 0x887601C2;
    private static readonly Guid UnknownId = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid DeviceId = new("F5049E79-4861-11D2-A407-00A0C90629A8");
    private static readonly nint Vtable = CreateVtable();

    private readonly DeviceState state;
    private int references = 1;
    internal nint Address { get; }

    internal NativeDirect3DDevice7(LegacyDirect3DDevice device)
    {
        state = new DeviceState(device);
        var instance = (nint*)NativeMemory.Alloc(2, (nuint)sizeof(nint));
        try
        {
            instance[1] = GCHandle.ToIntPtr(GCHandle.Alloc(this));
            instance[0] = Vtable;
            Address = (nint)instance;
        }
        catch
        {
            NativeMemory.Free(instance);
            throw;
        }
    }

    internal uint Release()
    {
        var count = Interlocked.Decrement(ref references);
        if (count == 0)
        {
            var instance = (nint*)Address;
            GCHandle.FromIntPtr(instance[1]).Free();
            NativeMemory.Free(instance);
        }
        return (uint)count;
    }

    private static NativeDirect3DDevice7 Resolve(nint self) =>
        (NativeDirect3DDevice7)GCHandle.FromIntPtr(((nint*)self)[1]).Target!;

    private sealed class DeviceState(LegacyDirect3DDevice device)
    {
        public LegacyDirect3DDevice Device { get; } = device;
        public bool InScene;
        public bool Lighting = true;
        public (int X, int Y, int Width, int Height) Viewport = (0, 0, device.Width, device.Height);
        public Matrix4x4 World = Matrix4x4.Identity;
        public Matrix4x4 View = Matrix4x4.Identity;
        public Matrix4x4 Projection = Matrix4x4.Identity;
        public LegacyDirect3DRenderState RenderState = new(false, true, true, false, false);
        public uint SourceBlend = 2; // ONE
        public uint DestinationBlend = 1; // ZERO
    }

    private readonly record struct NativeArguments(nuint A0 = 0, nuint A1 = 0, nuint A2 = 0, nuint A3 = 0,
        nuint A4 = 0, nuint A5 = 0, nuint A6 = 0)
    {
        public nuint Pointer(int index) => index switch
        {
            0 => A0, 1 => A1, 2 => A2, 3 => A3, 4 => A4, 5 => A5, 6 => A6,
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };

        public uint Value(int index) => (uint)Pointer(index);
        public ReadOnlySpan<byte> Read(nuint address, int length) => new((void*)address, length);
        public Span<byte> Write(nuint address, int length) => new((void*)address, length);
    }

    private static nint CreateVtable()
    {
        // IDirect3DDevice7 slots use the Win64 ABI, where all callers own the argument area.
        // Unsupported HRESULT slots share a stub that ignores any additional arguments.
        var table = (nint*)NativeMemory.Alloc(49, (nuint)sizeof(nint));
        new Span<nint>(table, 49).Fill((nint)(delegate* unmanaged<nint, uint>)&Unsupported);
        table[0] = (nint)(delegate* unmanaged<nint, Guid*, nint*, uint>)&QueryInterface;
        table[1] = (nint)(delegate* unmanaged<nint, uint>)&AddRef;
        table[2] = (nint)(delegate* unmanaged<nint, uint>)&ReleaseNative;
        table[5] = (nint)(delegate* unmanaged<nint, uint>)&BeginScene;
        table[6] = (nint)(delegate* unmanaged<nint, uint>)&EndScene;
        table[10] = (nint)(delegate* unmanaged<nint, uint, nuint, uint, uint, float, uint, uint>)&ClearNative;
        table[11] = (nint)(delegate* unmanaged<nint, uint, nuint, uint>)&SetTransform;
        table[12] = (nint)(delegate* unmanaged<nint, uint, nuint, uint>)&ReadTransform;
        table[13] = (nint)(delegate* unmanaged<nint, nuint, uint>)&SetViewportNative;
        table[14] = (nint)(delegate* unmanaged<nint, uint, nuint, uint>)&MultiplyTransform;
        table[15] = (nint)(delegate* unmanaged<nint, nuint, uint>)&GetViewportNative;
        table[20] = (nint)(delegate* unmanaged<nint, uint, uint, uint>)&SetRenderStateNative;
        table[21] = (nint)(delegate* unmanaged<nint, uint, nuint, uint>)&GetRenderStateNative;
        table[25] = (nint)(delegate* unmanaged<nint, uint, uint, nuint, uint, uint, uint>)&DrawPrimitive;
        table[26] = (nint)(delegate* unmanaged<nint, uint, uint, nuint, uint, nuint, uint, uint, uint>)&DrawIndexedPrimitive;
        return (nint)table;
    }

    private static uint Invoke(nint self, Func<NativeArguments, DeviceState, uint> handler, NativeArguments args = default)
    {
        try
        {
            var state = Resolve(self).state;
            return state.Device.IsActive ? handler(args, state) : DeviceLost;
        }
        catch (ArgumentException) { return InvalidArg; }
        catch (NotSupportedException) { return NotImpl; }
        catch (Exception) { return Fail; }
    }

    [UnmanagedCallersOnly]
    private static uint QueryInterface(nint self, Guid* iid, nint* result)
    {
        if (result == null) return Pointer;
        *result = 0;
        if (iid == null) return Pointer;
        if (*iid != UnknownId && *iid != DeviceId) return NoInterface;
        Interlocked.Increment(ref Resolve(self).references);
        *result = self;
        return Ok;
    }

    [UnmanagedCallersOnly] private static uint AddRef(nint self) => (uint)Interlocked.Increment(ref Resolve(self).references);
    [UnmanagedCallersOnly] private static uint ReleaseNative(nint self) => Resolve(self).Release();
    [UnmanagedCallersOnly] private static uint Unsupported(nint self) => NotImpl;

    [UnmanagedCallersOnly]
    private static uint BeginScene(nint self) => Invoke(self, static (_, state) =>
    {
        if (state.InScene) return Fail;
        state.InScene = true;
        return Ok;
    });

    [UnmanagedCallersOnly]
    private static uint EndScene(nint self) => Invoke(self, static (_, state) =>
    {
        if (!state.InScene) return Fail;
        state.Device.EndScene();
        state.InScene = false;
        return Ok;
    });

    [UnmanagedCallersOnly]
    private static uint ClearNative(nint self, uint count, nuint rects, uint flags, uint color, float depth, uint stencil) =>
        Invoke(self, Clear, new(count, rects, flags, color, BitConverter.SingleToUInt32Bits(depth), stencil));

    [UnmanagedCallersOnly]
    private static uint SetTransform(nint self, uint kind, nuint matrix) =>
        Invoke(self, static (args, state) => Transform(args, state, false), new(kind, matrix));

    [UnmanagedCallersOnly]
    private static uint ReadTransform(nint self, uint kind, nuint matrix) => Invoke(self, GetTransform, new(kind, matrix));

    [UnmanagedCallersOnly]
    private static uint MultiplyTransform(nint self, uint kind, nuint matrix) =>
        Invoke(self, static (args, state) => Transform(args, state, true), new(kind, matrix));

    [UnmanagedCallersOnly]
    private static uint SetViewportNative(nint self, nuint viewport) => Invoke(self, SetViewport, new(viewport));

    [UnmanagedCallersOnly]
    private static uint GetViewportNative(nint self, nuint viewport) => Invoke(self, GetViewport, new(viewport));

    [UnmanagedCallersOnly]
    private static uint SetRenderStateNative(nint self, uint name, uint value) => Invoke(self, SetRenderState, new(name, value));

    [UnmanagedCallersOnly]
    private static uint GetRenderStateNative(nint self, uint name, nuint value) => Invoke(self, GetRenderState, new(name, value));

    [UnmanagedCallersOnly]
    private static uint DrawPrimitive(nint self, uint kind, uint fvf, nuint vertices, uint count, uint flags) =>
        Invoke(self, static (args, state) => Draw(args, state, false), new(kind, fvf, vertices, count, flags));

    [UnmanagedCallersOnly]
    private static uint DrawIndexedPrimitive(nint self, uint kind, uint fvf, nuint vertices, uint count,
        nuint indices, uint indexCount, uint flags) =>
        Invoke(self, static (args, state) => Draw(args, state, true), new(kind, fvf, vertices, count, indices, indexCount, flags));

    private static uint Clear(NativeArguments call, DeviceState state)
    {
        var flags = call.Value(2);
        if (call.Value(0) != 0 || (flags & ~3u) != 0 || ((flags & 2) != 0 && call.Value(4) != 0x3f800000))
            return NotImpl;
        if (flags == 0) return InvalidArg;
        var color = DecodeColor(call.Value(3));
        state.Device.Clear(new Vector3(color.X, color.Y, color.Z), (flags & 1) != 0, (flags & 2) != 0);
        return Ok;
    }

    private static ref Matrix4x4 Matrix(DeviceState state, uint kind)
    {
        if (kind == 1) return ref state.World;
        if (kind == 2) return ref state.View;
        if (kind == 3) return ref state.Projection;
        throw new ArgumentOutOfRangeException(nameof(kind));
    }

    private static uint Transform(NativeArguments call, DeviceState state, bool multiply)
    {
        if (call.Pointer(1) == 0) return Pointer;
        ref var target = ref Matrix(state, call.Value(0));
        var matrix = MemoryMarshal.Read<Matrix4x4>(call.Read(call.Pointer(1), 64));
        target = multiply ? Matrix4x4.Multiply(matrix, target) : matrix;
        return Ok;
    }

    private static uint GetTransform(NativeArguments call, DeviceState state)
    {
        if (call.Pointer(1) == 0) return Pointer;
        ref var matrix = ref Matrix(state, call.Value(0));
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref matrix, 1)).CopyTo(call.Write(call.Pointer(1), 64));
        return Ok;
    }

    private static uint SetViewport(NativeArguments call, DeviceState state)
    {
        var address = call.Pointer(0);
        if (address == 0) return Pointer;
        var viewport = MemoryMarshal.Cast<byte, uint>(call.Read(address, 24));
        if (viewport[4] != 0 || viewport[5] != 0x3f800000) return NotImpl;
        var next = (X: (int)viewport[0], Y: (int)viewport[1], Width: (int)viewport[2], Height: (int)viewport[3]);
        state.Device.SetViewport(next.X, next.Y, next.Width, next.Height);
        state.Viewport = next;
        return Ok;
    }

    private static uint GetViewport(NativeArguments call, DeviceState state)
    {
        var address = call.Pointer(0);
        if (address == 0) return Pointer;
        var viewport = state.Viewport;
        Span<int> words = [viewport.X, viewport.Y, viewport.Width, viewport.Height, 0, 0x3f800000];
        MemoryMarshal.AsBytes(words).CopyTo(call.Write(address, 24));
        return Ok;
    }

    private static uint SetRenderState(NativeArguments call, DeviceState state)
    {
        var value = call.Value(1);
        switch (call.Value(0))
        {
            case 7 when value <= 1: state.RenderState = state.RenderState with { DepthTest = value != 0 }; break;
            case 8 when value is 2 or 3: state.RenderState = state.RenderState with { Wireframe = value == 2 }; break;
            case 14 when value <= 1: state.RenderState = state.RenderState with { DepthWrite = value != 0 }; break;
            case 19 when value is 2 or 5: state.SourceBlend = value; break;
            case 20 when value is 1 or 6: state.DestinationBlend = value; break;
            case 22 when value is 1 or 3: state.RenderState = state.RenderState with { DoubleSided = value == 1 }; break;
            case 27 when value <= 1: state.RenderState = state.RenderState with { AlphaBlend = value != 0 }; break;
            case 137 when value == 0: state.Lighting = false; break;
            default: return NotImpl;
        }
        return Ok;
    }

    private static uint GetRenderState(NativeArguments call, DeviceState state)
    {
        if (call.Pointer(1) == 0) return Pointer;
        var value = call.Value(0) switch
        {
            7 => state.RenderState.DepthTest ? 1u : 0u,
            8 => state.RenderState.Wireframe ? 2u : 3u,
            14 => state.RenderState.DepthWrite ? 1u : 0u,
            19 => state.SourceBlend,
            20 => state.DestinationBlend,
            22 => state.RenderState.DoubleSided ? 1u : 3u,
            27 => state.RenderState.AlphaBlend ? 1u : 0u,
            137 => state.Lighting ? 1u : 0u,
            _ => uint.MaxValue
        };
        if (value == uint.MaxValue) return NotImpl;
        BinaryPrimitives.WriteUInt32LittleEndian(call.Write(call.Pointer(1), 4), value);
        return Ok;
    }

    private static uint Draw(NativeArguments call, DeviceState state, bool indexed)
    {
        if (!state.InScene) return Fail;
        const uint xyz = 0x002, normal = 0x010, diffuse = 0x040;
        var fvf = call.Value(1);
        if (state.Lighting || call.Value(0) != 4 || (fvf & ~(normal | diffuse)) != xyz || call.Value(indexed ? 6 : 4) != 0)
            return NotImpl;
        var stride = 12 + ((fvf & normal) != 0 ? 12 : 0) + ((fvf & diffuse) != 0 ? 4 : 0);
        var count = call.Value(3);
        var indexCount = indexed ? call.Value(5) : count;
        if (count > 1 << 20 || indexCount > 1 << 20 || indexCount % 3 != 0) return InvalidArg;
        if (indexCount == 0) return Ok;
        if (call.Pointer(2) == 0 || (indexed && call.Pointer(4) == 0)) return Pointer;
        var data = call.Read(call.Pointer(2), (int)count * stride);
        var vertices = new LegacyDirect3DVertex[(int)count];
        var hasNormal = (fvf & normal) != 0;
        for (var i = 0; i < vertices.Length; i++)
        {
            var vertex = data.Slice(i * stride, stride);
            var position = MemoryMarshal.Read<Vector3>(vertex);
            var n = hasNormal ? MemoryMarshal.Read<Vector3>(vertex[12..]) : Vector3.UnitZ;
            var color = (fvf & diffuse) != 0
                ? DecodeColor(BinaryPrimitives.ReadUInt32LittleEndian(vertex[(hasNormal ? 24 : 12)..]))
                : Vector4.One;
            vertices[i] = new LegacyDirect3DVertex(position, n, color);
        }
        var indices = new uint[(int)indexCount];
        var indexBytes = indexed ? call.Read(call.Pointer(4), indices.Length * 2) : [];
        for (var i = 0; i < indices.Length; i++)
        {
            indices[i] = indexed ? BinaryPrimitives.ReadUInt16LittleEndian(indexBytes[(i * 2)..]) : (uint)i;
            if (indices[i] >= count) return InvalidArg;
        }
        var render = state.RenderState;
        if (render.AlphaBlend)
        {
            if (state.SourceBlend == 2 && state.DestinationBlend == 1) render = render with { AlphaBlend = false };
            else if (state.SourceBlend != 5 || state.DestinationBlend != 6) return NotImpl;
        }
        var viewport = state.Viewport;
        state.Device.SetViewport(viewport.X, viewport.Y, viewport.Width, viewport.Height);
        state.Device.DrawTriangles(vertices, indices, state.World * state.View * state.Projection, render);
        return Ok;
    }

    private static Vector4 DecodeColor(uint argb) =>
        new Vector4((argb >> 16) & 255, (argb >> 8) & 255, argb & 255, argb >> 24) / 255f;
}
