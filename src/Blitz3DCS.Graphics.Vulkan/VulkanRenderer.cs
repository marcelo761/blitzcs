using System.Numerics;
using System.Runtime.InteropServices;
using Blitz3DCS.Windowing;
using static Blitz3DCS.Graphics.Vulkan.VulkanNative;
using Blitz3DCS.Graphics.D3D11;

namespace Blitz3DCS.Graphics.Vulkan;

// The existing engine's draw contract is shared at compile time. No D3D device or DXGI library is used.
internal static unsafe class VulkanNative
{
    // .NET probes libblitzvk.so on Linux and blitzvk.dll on Windows.
    const string Lib = "blitzvk";
    [DllImport(Lib)] internal static extern nint vk_error();
    [DllImport(Lib)] internal static extern int vk_open(nint window, int w, int h);
    [DllImport(Lib)] internal static extern void vk_close();
    [DllImport(Lib)] internal static extern int vk_present(int sync);
    [DllImport(Lib)] internal static extern int vk_aa(int enabled);
    [DllImport(Lib)] internal static extern void vk_view(float x, float y, float w, float h);
    [DllImport(Lib)] internal static extern int vk_clear_viewport(float r, float g, float b, int clear, int depth);
    [DllImport(Lib)] internal static extern int vk_clear(nint texture, float r, float g, float b, float a, int clear, int depth);
    [DllImport(Lib)] internal static extern nint vk_texture(int w, int h, int levels, byte* data);
    [DllImport(Lib)] internal static extern int vk_texture_depth(nint texture);
    [DllImport(Lib)] internal static extern void vk_scene_target(nint texture);
    [DllImport(Lib)] internal static extern void vk_free_texture(nint texture);
    [DllImport(Lib)] internal static extern int vk_upload(nint texture, int x, int y, int w, int h, byte* data);
    [DllImport(Lib)] internal static extern int vk_read(nint texture, int x, int y, int w, int h, byte* data);
    [DllImport(Lib)] internal static extern int vk_copy(nint src, nint dst, int sx, int sy, int dx, int dy, int w, int h);
    [DllImport(Lib)] internal static extern nint vk_mesh(int vertices, uint indices);
    [DllImport(Lib)] internal static extern void vk_free_mesh(nint mesh);
    [DllImport(Lib)] internal static extern int vk_update(nint mesh, D3D11Vertex* v, int nv, uint* i, int ni);
    [DllImport(Lib)] internal static extern int vk_draw(nint mesh, uint count, nint* textures, int* filters, Vector4* vs, Vector4* fs, int blend, int depth, int twoSided, int wire, int flipped);
    [DllImport(Lib)] internal static extern nint vk_cube(int w, int h);
    [DllImport(Lib)] internal static extern void vk_cube_face(nint cube, int face, nint texture);
    [DllImport(Lib)] internal static extern int vk_blit(nint s, nint d, int blend, Vector4* rects, int n);
    [DllImport(Lib)] internal static extern void vk_end_scene();
    internal static nint Check(nint value) => value != 0 ? value : throw new InvalidOperationException("Vulkan: " + Marshal.PtrToStringUTF8(vk_error()));
}

public sealed class D3D11Texture : IDisposable
{
    private readonly VulkanRenderer owner;
    private nint handle;

    internal D3D11Texture(VulkanRenderer owner, nint handle, int width, int height)
    {
        this.owner = owner;
        this.handle = handle;
        Width = width;
        Height = height;
    }

    public int Width { get; }
    public int Height { get; }
    internal nint Handle => handle != 0 ? handle : throw new ObjectDisposedException(nameof(D3D11Texture));
    internal bool HasDepth { get; set; }
    internal bool BelongsTo(VulkanRenderer renderer) => ReferenceEquals(owner, renderer);
    /// <summary>The six face textures of a cube map in Vulkan layer order (+X, -X, +Y, -Y, +Z, -Z).</summary>
    internal D3D11Texture[]? CubeFaces { get; set; }
    public bool IsCube => CubeFaces is not null;
    public D3D11Texture CubeFace(int blitzFace) => CubeFaces is { } faces
        ? faces[blitzFace switch { 0 => 1, 1 => 4, 2 => 0, 3 => 5, 4 => 2, 5 => 3, _ => throw new ArgumentOutOfRangeException(nameof(blitzFace)) }]
        : throw new InvalidOperationException("The texture is not a cube map.");

    public void Dispose()
    {
        if (handle == 0) return;
        owner.UnbindSceneTarget(this);
        vk_free_texture(handle);
        handle = 0;
        owner.Live.Remove(this);
        if (CubeFaces is { } faces) foreach (var face in faces) face.Dispose();
    }
}

public sealed class D3D11Mesh : IDisposable
{
    private readonly VulkanRenderer owner;
    private nint handle;

    internal D3D11Mesh(VulkanRenderer owner, nint handle, int vertices, uint indices, bool resizable)
    {
        this.owner = owner;
        this.handle = handle;
        VertexCapacity = vertices;
        IndexCapacity = indices;
        IsResizable = resizable;
    }

    internal nint Handle => handle != 0 ? handle : throw new ObjectDisposedException(nameof(D3D11Mesh));
    internal int VertexCapacity { get; }
    internal uint IndexCapacity { get; }
    internal bool IsResizable { get; }
    internal uint Count;

    public void Dispose()
    {
        if (handle == 0) return;
        vk_free_mesh(handle);
        handle = 0;
        owner.Live.Remove(this);
    }
}

internal sealed unsafe class VulkanRenderer : IDisposable
{
    readonly int width, height;
    readonly WindowHost window;
    internal readonly HashSet<IDisposable> Live = [];
    // std140 vertex data: 4 matrices, 4 material/scene vectors, 8 lights of 4 vectors each and the BSP ambient.
    readonly Vector4[] scene = new Vector4[53];
    D3D11Texture? frontBuffer, frontBufferSave;
    bool disposed;
    D3D11Texture? sceneTarget;
    (int X, int Y, int Width, int Height) windowViewport;
    public float TextureLodBias { get; set; }
    /// <summary>Clips 2D blits to the drawing viewport, applied here to the rectangles before they reach the device.</summary>
    public BlitClip BlitClip { get; set; }
    /// <summary>Device loss surfaces as a Vulkan error instead of a lost state.</summary>
    public bool IsDeviceLost => false;
    /// <summary>Vulkan exposes no scanline wait; presentation already synchronizes with vsync.</summary>
    public void WaitForVerticalBlank() { }
    /// <summary>A copy of the last presented frame; drawing to it and calling <see cref="PresentFrontBuffer"/> shows it.</summary>
    public D3D11Texture FrontBuffer => frontBuffer ??= CreateMutableTexture(width, height);
    public bool HasFrontBuffer => frontBuffer is not null;
    /// <summary>Shows the front buffer without disturbing the back buffer.</summary>
    public void PresentFrontBuffer()
    {
        var front = FrontBuffer;
        frontBufferSave ??= CreateMutableTexture(width, height);
        CopyTextureRegion(null, frontBufferSave, 0, 0, 0, 0, width, height);
        CopyTextureRegion(front, null, 0, 0, 0, 0, width, height);
        window.PumpEvents();
        window.ThrowIfClosed();
        Check(vk_present(0));
        CopyTextureRegion(frontBufferSave, null, 0, 0, 0, 0, width, height);
    }
    /// <summary>Reverses the front face of mesh draws, for the reflected passes of mirrors.</summary>
    public bool FlippedWinding { get; set; }
    public D3D11Texture CreateCubeTexture(int width, int height)
    {
        var faces = new D3D11Texture[6];
        var created = 0;
        try
        {
            for (; created < 6; created++) faces[created] = CreateMutableTexture(width, height);
            var cube = new D3D11Texture(this, Check(vk_cube(width, height)), width, height) { CubeFaces = faces };
            Live.Add(cube);
            for (var face = 0; face < 6; face++) vk_cube_face(cube.Handle, face, faces[face].Handle);
            return cube;
        }
        catch
        {
            for (var face = 0; face < created; face++) faces[face].Dispose();
            throw;
        }
    }
    public VulkanRenderer(int w, int h, string title, WindowHost sharedWindow)
    {
        window = sharedWindow; width = w; height = h;
        windowViewport = (0, 0, w, h);
        window.SetSize(w, h); window.SetTitle(title); window.Show();
        try { Check(vk_open(window.SdlHandle, w, h)); }
        catch { vk_close(); throw; }
    }
    public void Dispose()
    {
        if (disposed) return;
        foreach (var item in Live.ToArray()) item.Dispose();
        vk_close(); disposed = true;
    }
    public void Present(bool vsync = true)
    {
        window.PumpEvents();
        window.ThrowIfClosed();
        // The front buffer holds the frame being shown, as Blitz3D's front buffer does after a flip.
        if (frontBuffer is not null) CopyTextureRegion(null, frontBuffer, 0, 0, 0, 0, width, height);
        Check(vk_present(vsync ? 1 : 0));
    }
    public void SetAntialias(bool enabled) => Check(vk_aa(enabled ? 1 : 0));
    public void SubmitQueuedDraws() => vk_end_scene();
    public void Clear(float r, float g, float b, bool clearColor = true, bool clearDepth = true) =>
        Check(vk_clear(sceneTarget?.Handle ?? 0, r, g, b, 1, clearColor ? 1 : 0, clearDepth ? 1 : 0));
    public void ClearViewport(float r, float g, float b, bool clearColor, bool clearDepth) =>
        Check(vk_clear_viewport(r, g, b, clearColor ? 1 : 0, clearDepth ? 1 : 0));

    public void ClearTexture(D3D11Texture t, float r, float g, float b, float a = 0) =>
        ClearTexture(t, r, g, b, a, clearColor: true, clearDepth: false);

    public void ClearTexture(D3D11Texture t, float r, float g, float b, float a, bool clearColor, bool clearDepth)
    {
        if (!clearColor && (!clearDepth || !t.HasDepth)) return;
        Check(vk_clear(t.Handle, r, g, b, a, clearColor ? 1 : 0, clearDepth && t.HasDepth ? 1 : 0));
    }
    public static void ValidateViewport(int x, int y, int w, int h, int maxW, int maxH)
    {
        if (x < 0 || y < 0 || w <= 0 || h <= 0 || x > maxW - w || y > maxH - h) throw new ArgumentOutOfRangeException(nameof(w));
    }
    public void SetViewport(int x, int y, int w, int h)
    {
        ValidateViewport(x, y, w, h, sceneTarget?.Width ?? width, sceneTarget?.Height ?? height);
        if (sceneTarget is null) windowViewport = (x, y, w, h);
        vk_view(x, y, w, h);
    }

    public void SetSceneTarget(D3D11Texture? texture)
    {
        if (ReferenceEquals(texture, sceneTarget)) return;
        if (texture is not null && !texture.BelongsTo(this))
            throw new ArgumentException("The texture belongs to a different renderer.", nameof(texture));

        vk_scene_target(texture?.Handle ?? 0);
        sceneTarget = texture;
        var viewport = texture is null ? windowViewport : (0, 0, texture.Width, texture.Height);
        vk_view(viewport.Item1, viewport.Item2, viewport.Item3, viewport.Item4);
    }

    internal void UnbindSceneTarget(D3D11Texture texture)
    {
        if (ReferenceEquals(texture, sceneTarget)) SetSceneTarget(null);
    }
    public D3D11VideoMemory QueryVideoMemory()
    {
        foreach (string dir in Directory.EnumerateDirectories("/sys/class/drm", "card*"))
        {
            string prefix = dir + "/device/mem_info_vram_";
            if (File.Exists(prefix + "total") && File.Exists(prefix + "used"))
                return D3D11VideoMemory.FromAdapterValues(0, ulong.Parse(File.ReadAllText(prefix + "total")), ulong.Parse(File.ReadAllText(prefix + "used")));
        }
        return default;
    }
    D3D11Texture Allocate(int w, int h, bool mip, byte* data)
    {
        if (w <= 0 || h <= 0) throw new ArgumentOutOfRangeException(nameof(w));
        _ = checked(w * h * 4);
        int levels = mip ? 1 + BitOperations.Log2((uint)Math.Max(w, h)) : 1;
        var t = new D3D11Texture(this, Check(vk_texture(w, h, levels, data)), w, h); Live.Add(t); return t;
    }
    public D3D11Texture CreateTexture(int width, int height, ReadOnlySpan<byte> rgba8, bool mipmaps = false)
    {
        if (rgba8.Length != checked(width * height * 4)) throw new ArgumentException(nameof(rgba8));
        fixed (byte* ptr = rgba8) return Allocate(width, height, mipmaps, ptr);
    }
    public D3D11Texture CreateMutableTexture(int width, int height, bool mipmaps = false) =>
        CreateMutableTexture(width, height, mipmaps, depth: false);

    public D3D11Texture CreateMutableTexture(int width, int height, bool mipmaps, bool depth)
    {
        var texture = Allocate(width, height, mipmaps, null);
        if (!depth) return texture;
        try
        {
            Check(vk_texture_depth(texture.Handle));
            texture.HasDepth = true;
            return texture;
        }
        catch
        {
            texture.Dispose();
            throw;
        }
    }
    public void UpdateTexturePixels(D3D11Texture? t, int x, int y, int w, int h, ReadOnlySpan<byte> pixels)
    {
        ValidateViewport(x, y, w, h, t?.Width ?? width, t?.Height ?? height);
        if (pixels.Length != checked(w * h * 4)) throw new ArgumentException(nameof(pixels));
        fixed (byte* ptr = pixels) Check(vk_upload(t?.Handle ?? 0, x, y, w, h, ptr));
    }
    public byte[] ReadTexturePixels(D3D11Texture? t = null)
    {
        int w = t?.Width ?? width, h = t?.Height ?? height;
        var data = new byte[checked(w * h * 4)];
        fixed (byte* ptr = data) Check(vk_read(t?.Handle ?? 0, 0, 0, w, h, ptr)); return data;
    }
    internal Rgba32 ReadPixelForTesting(int x, int y) => ReadTexturePixel(null, x, y);

    internal Rgba32 ReadTexturePixel(D3D11Texture? texture, int x, int y)
    {
        ValidateViewport(x, y, 1, 1, texture?.Width ?? width, texture?.Height ?? height);
        byte* p = stackalloc byte[4];
        Check(vk_read(texture?.Handle ?? 0, x, y, 1, 1, p));
        return new(p[0], p[1], p[2], p[3]);
    }
    public void CopyTextureRegion(D3D11Texture? s, D3D11Texture? d, int sx, int sy, int dx, int dy, int w, int h)
    {
        ValidateViewport(sx, sy, w, h, s?.Width ?? width, s?.Height ?? height);
        ValidateViewport(dx, dy, w, h, d?.Width ?? width, d?.Height ?? height);
        Check(vk_copy(s?.Handle ?? 0, d?.Handle ?? 0, sx, sy, dx, dy, w, h));
    }
    public void DrawTextureRegion(D3D11Texture source, int sourceX, int sourceY, int sourceWidth, int sourceHeight, float destinationX, float destinationY, float destinationWidth, float destinationHeight, Vector4? tint = null, bool alphaBlend = true, D3D11Texture? destination = null)
        => DrawTextureRegions(source, [new(sourceX, sourceY, sourceWidth, sourceHeight, destinationX, destinationY, destinationWidth, destinationHeight)], tint, alphaBlend, destination);
    public void DrawTextureRegions(D3D11Texture source, ReadOnlySpan<D3D11TextureRegion> regions, Vector4? tint = null, bool alphaBlend = true, D3D11Texture? destination = null)
    {
        if (source == destination)
        {
            // All regions in one draw must sample the frame as it was before the first blit.
            using var snapshot = CreateMutableTexture(source.Width, source.Height);
            CopyTextureRegion(source, snapshot, 0, 0, 0, 0, source.Width, source.Height);
            DrawTextureRegions(snapshot, regions, tint, alphaBlend, destination);
            return;
        }
        if (BlitClip.IsEmpty) return;
        float w = destination?.Width ?? width, h = destination?.Height ?? height, sw = source.Width, sh = source.Height;
        Vector4* rects = stackalloc Vector4[512];
        int n = 0;
        foreach (var a in regions)
        {
            float dx = a.DestinationX, dy = a.DestinationY, dw = a.DestinationWidth, dh = a.DestinationHeight;
            float sx = a.SourceX, sy = a.SourceY, sourceWidth = a.SourceWidth, sourceHeight = a.SourceHeight;
            if (BlitClip.Active)
            {
                // Clip in floating point, moving the source edges by the same proportion as the destination edges.
                float left = Math.Max(dx, BlitClip.X), top = Math.Max(dy, BlitClip.Y);
                float right = Math.Min(dx + dw, BlitClip.X + BlitClip.Width), bottom = Math.Min(dy + dh, BlitClip.Y + BlitClip.Height);
                if (right <= left || bottom <= top || dw <= 0 || dh <= 0) continue;
                float scaleX = sourceWidth / dw, scaleY = sourceHeight / dh;
                sx += (left - dx) * scaleX; sy += (top - dy) * scaleY;
                sourceWidth = (right - left) * scaleX; sourceHeight = (bottom - top) * scaleY;
                dx = left; dy = top; dw = right - left; dh = bottom - top;
            }
            var p = rects + n * 4;
            p[0] = new(dx / w, dy / h, dw / w, dh / h);
            p[1] = new(sx / sw, sy / sh, sourceWidth / sw, sourceHeight / sh);
            p[2] = tint ?? Vector4.One;
            // Sampling stays inside the original source rectangle, as without clipping.
            p[3] = new((a.SourceX + 0.5f) / sw, (a.SourceY + 0.5f) / sh, (a.SourceX + a.SourceWidth - 0.5f) / sw, (a.SourceY + a.SourceHeight - 0.5f) / sh);
            if (++n == 128) { Check(vk_blit(source.Handle, destination?.Handle ?? 0, alphaBlend ? 1 : 0, rects, n)); n = 0; }
        }
        if (n > 0) Check(vk_blit(source.Handle, destination?.Handle ?? 0, alphaBlend ? 1 : 0, rects, n));
    }
    public D3D11Mesh CreateMesh(ReadOnlySpan<D3D11Vertex> v, ReadOnlySpan<uint> i) => CreateResizableMesh(v, i, v.Length, (uint)i.Length, false);
    public D3D11Mesh CreateDynamicMesh(ReadOnlySpan<D3D11Vertex> v, ReadOnlySpan<uint> i) => CreateMesh(v, i);
    public D3D11Mesh CreateResizableMesh(ReadOnlySpan<D3D11Vertex> v, ReadOnlySpan<uint> i, int vc, uint ic, bool resizable = true)
    {
        vc = Math.Max(v.Length, vc); ic = Math.Max((uint)i.Length, ic);
        if (vc <= 0 || ic == 0 || vc > uint.MaxValue / 56 || ic > uint.MaxValue / 4) throw new ArgumentOutOfRangeException(nameof(vc));
        var m = new D3D11Mesh(this, Check(vk_mesh(vc, ic)), vc, ic, resizable); Live.Add(m);
        TryUpdateResizableMesh(m, v, i); return m;
    }
    public bool TryUpdateResizableMesh(D3D11Mesh mesh, ReadOnlySpan<D3D11Vertex> v, ReadOnlySpan<uint> i)
    {
        if (v.Length > mesh.VertexCapacity || i.Length > mesh.IndexCapacity) return false;
        fixed (D3D11Vertex* vp = v) fixed (uint* ip = i) Check(vk_update(mesh.Handle, vp, v.Length, ip, i.Length));
        mesh.Count = (uint)i.Length; return true;
    }
    public void UpdateResizableMeshIndices(D3D11Mesh mesh, ReadOnlySpan<uint> i)
    {
        if (!mesh.IsResizable || i.Length > mesh.IndexCapacity || i.Length % 3 != 0) throw new ArgumentOutOfRangeException(nameof(i));
        if (i.Length > 0) fixed (uint* ip = i) Check(vk_update(mesh.Handle, null, 0, ip, i.Length));
        mesh.Count = (uint)i.Length;
    }
    public void UpdateMeshVertices(D3D11Mesh mesh, ReadOnlySpan<D3D11Vertex> v)
    {
        fixed (D3D11Vertex* vp = v) Check(vk_update(mesh.Handle, vp, v.Length, null, 0));
    }
    public void SetSceneLighting(Vector3 ambient, Vector3 eye, ReadOnlySpan<D3D11Light> lights)
    {
        scene[17] = new(ambient, 1); scene[18] = new(eye, 1); scene[19].Z = lights.Length;
        for (int i = 0; i < lights.Length; i++)
        {
            var l = lights[i]; int j = 20 + i * 4;
            scene[j] = new(l.Direction, l.Type); scene[j + 1] = new(l.Position, l.Range); scene[j + 2] = new(l.Color, l.LinearAttenuation);
            scene[j + 3] = new(l.InnerConeRadians, l.OuterConeRadians, 0, 0);
        }
    }
    public void DrawMesh(D3D11Mesh mesh, in Matrix4x4 wvp, ReadOnlySpan<D3D11TextureLayer> layers, bool alphaBlend = false, Vector4? materialColor = null, D3D11Fog? fog = null, Matrix4x4? worldView = null, D3D11LightingDrawState? lightingDrawState = null, Matrix4x4? world = null, uint? indexCount = null)
    {
        if (layers.Length > 8 || indexCount > mesh.Count) throw new ArgumentOutOfRangeException(nameof(layers));
        var state = lightingDrawState ?? D3D11LightingDrawState.Default;
        var color = materialColor ?? Vector4.One;
        var matrices = MemoryMarshal.Cast<Vector4, Matrix4x4>(scene.AsSpan(0, 16));
        matrices[0] = wvp; matrices[1] = world ?? Matrix4x4.Identity; matrices[2] = worldView ?? Matrix4x4.Identity;
        // The shader reads the normal matrix only for lit draws (FX_FULLBRIGHT is 1).
        matrices[3] = (state.Effects & 1) == 0 && Matrix4x4.Invert(matrices[1], out var inv) ? Matrix4x4.Transpose(inv) : Matrix4x4.Identity;
        scene[16] = color; scene[19].X = state.Effects; scene[19].Y = state.Shininess;
        scene[52] = new(state.ConditionalAmbient, 0);
        // Fragment data: fog and parameters followed by 8 stages of 3 vectors each.
        nint* tex = stackalloc nint[8]; int* samplers = stackalloc int[8]; Vector4* fs = stackalloc Vector4[26];
        fs[0] = new(fog?.Color ?? Vector3.Zero, fog?.Start ?? -1);
        float mask = layers.Length > 0 && layers[0].Masked ? ((state.Effects & 32) != 0 ? 0 : MathF.Truncate(128 * color.W) / 255) : -1;
        fs[1] = new(fog?.End ?? 0, mask, state.Effects, TextureLodBias);
        D3D11TextureLayer none = default;
        for (int i = 0; i < 8; i++)
        {
            // By reference: the layer is a large struct and every draw visits all eight stages.
            ref readonly var l = ref i < layers.Length ? ref layers[i] : ref none;
            tex[i] = l.Texture?.Handle ?? 0; samplers[i] = (l.ClampU ? 1 : 0) | (l.ClampV ? 2 : 0);
            var m = l.UvTransform.GetValueOrDefault(Matrix3x2.Identity);
            // w: coordinate set in bit 0, texgen (1 sphere map, 2 + CubeMode cube map) above it.
            fs[2 + i * 3] = new(m.M11, m.M21, m.M31, (l.CoordinateSet != 0 ? 1 : 0) + 2 * l.TexGen);
            fs[3 + i * 3] = new(m.M12, m.M22, m.M32, tex[i] == 0 ? 0 : l.UseAlpha ? l.Blend : -l.Blend);
            fs[4 + i * 3] = l.BumpMatrix.GetValueOrDefault();
        }
        int blend = state.Blend == 0 && alphaBlend ? 1 : state.Blend;
        if ((uint)blend > 3 || (uint)state.DepthMode > 2) throw new ArgumentOutOfRangeException(nameof(lightingDrawState));
        fixed (Vector4* vs = scene) Check(vk_draw(mesh.Handle, indexCount ?? mesh.Count, tex, samplers, vs, fs, blend, state.DepthMode, state.Effects & 16, state.Wireframe ? 1 : 0, FlippedWinding ? 1 : 0));
    }
}
