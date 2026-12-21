using System.Numerics;
using System.Runtime.InteropServices;
using Blitz3DCS.Windowing;
using static Blitz3DCS.Graphics.Vulkan.VulkanNative;
using Blitz3DCS.Graphics.D3D11;

namespace Blitz3DCS.Graphics.Vulkan;

// The engine's draw contract is shared at compile time.
internal static unsafe class VulkanNative
{
    // .NET probes libblitzvk.so on Linux and blitzvk.dll on Windows.
    const string Lib = "blitzvk";
    [DllImport(Lib)] internal static extern nint vk_error();
    [DllImport(Lib)] internal static extern int vk_open(nint window, int w, int h);
    [DllImport(Lib)] internal static extern void vk_close();
    [DllImport(Lib)] internal static extern int vk_present(int sync);
    [DllImport(Lib)] internal static extern void vk_swapchain_extent(out int width, out int height);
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
    [DllImport(Lib)] internal static extern int vk_device_lost();
    [DllImport(Lib)] internal static extern int vk_validation_active();
    [DllImport(Lib)] internal static extern void vk_validation_counts(out int errors, out int warnings);
    [DllImport(Lib)] internal static extern void vk_validation_reset();
    [DllImport(Lib)] internal static extern int vk_vram(out ulong total, out ulong budget, out ulong usage);
    [DllImport(Lib)] internal static extern int vk_wait_vblank();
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
    /// <summary>Counts writes to this texture so masked images and cube maps detect content changes.</summary>
    internal int ContentVersion { get; private set; }
    internal void MarkContentChanged() => ContentVersion++;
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
        owner.CheckAccess();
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
    internal bool BelongsTo(VulkanRenderer renderer) => ReferenceEquals(owner, renderer);
    internal uint Count;

    public void Dispose()
    {
        if (handle == 0) return;
        owner.CheckAccess();
        vk_free_mesh(handle);
        handle = 0;
        owner.Live.Remove(this);
    }
}

internal sealed unsafe partial class VulkanRenderer : IDisposable
{
    private const int SupportedEffects = 0xc03f;
    private const int FogEnabledFlag = 0x10000;
    private const int MaximumLightingLights = 8;

    readonly int width, height;
    readonly int threadId = Environment.CurrentManagedThreadId;
    readonly WindowHost window;
    internal readonly HashSet<IDisposable> Live = [];
    // std140 vertex data: 4 matrices, 4 material/scene vectors, 8 lights of 4 vectors each and the BSP ambient.
    readonly Vector4[] scene = new Vector4[53];
    D3D11Texture? frontBuffer, frontBufferSave;
    bool disposed;
    D3D11Texture? sceneTarget;
    float textureLodBias;
    (int X, int Y, int Width, int Height) windowViewport;
    public float TextureLodBias
    {
        get => textureLodBias;
        set
        {
            CheckAccess();
            if (!float.IsFinite(value) || value < -16f || value >= 16f)
                throw new ArgumentOutOfRangeException(nameof(value), "Texture LOD bias must be finite and within [-16, 16).");
            textureLodBias = value;
        }
    }
    /// <summary>Clips 2D blits to the drawing viewport, applied here to the rectangles before they reach the device.</summary>
    public BlitClip BlitClip { get; set; }
    /// <summary>True after Vulkan reports VK_ERROR_DEVICE_LOST on this renderer.</summary>
    public bool IsDeviceLost => vk_device_lost() != 0;
    internal static int ValidationActiveMode => vk_validation_active();
    internal static (int Errors, int Warnings) GetValidationCounts()
    {
        vk_validation_counts(out var errors, out var warnings);
        return (errors, warnings);
    }
    internal static void ResetValidationCounts() => vk_validation_reset();
    /// <summary>Waits for the Windows output containing the Vulkan window.</summary>
    public void WaitForVerticalBlank()
    {
        CheckAccess();
        if (OperatingSystem.IsWindows()) Check(vk_wait_vblank());
    }

    internal void CheckAccess()
    {
        if (Environment.CurrentManagedThreadId != threadId)
            throw new InvalidOperationException("Vulkan renderer access must stay on its creating thread.");
        ObjectDisposedException.ThrowIf(disposed, this);
    }

    static void ValidateColor(float value, string parameter)
    {
        if (!float.IsFinite(value) || value is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(parameter, "Color components must be finite values in [0, 1].");
    }

    static void ValidateFiniteVector(Vector3 value, string parameter)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
            throw new ArgumentOutOfRangeException(parameter, "Vector components must be finite.");
    }
    /// <summary>A copy of the last presented frame; drawing to it and calling <see cref="PresentFrontBuffer"/> shows it.</summary>
    public D3D11Texture FrontBuffer => frontBuffer ??= CreateMutableTexture(width, height);
    public bool HasFrontBuffer => frontBuffer is not null;
    /// <summary>Shows the front buffer without disturbing the back buffer.</summary>
    public void PresentFrontBuffer()
    {
        CheckAccess();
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
        CheckAccess();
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
        CheckAccess();
        ResetGammaRampIfApplied();
        foreach (var item in Live.ToArray()) item.Dispose();
        vk_close(); disposed = true;
        if (Environment.GetEnvironmentVariable("BLITZCS_VK_VALIDATION_STRICT") == "1")
        {
            var (errors, warnings) = GetValidationCounts();
            if (errors != 0 || warnings != 0)
                throw new InvalidOperationException($"Vulkan validation reported {errors} errors and {warnings} warnings.");
        }
    }
    public void Present(bool vsync = true)
    {
        CheckAccess();
        window.PumpEvents();
        window.ThrowIfClosed();
        // The front buffer holds the frame being shown, as Blitz3D's front buffer does after a flip.
        if (frontBuffer is not null) CopyTextureRegion(null, frontBuffer, 0, 0, 0, 0, width, height);
        Check(vk_present(vsync ? 1 : 0));
    }
    public void SetAntialias(bool enabled) { CheckAccess(); Check(vk_aa(enabled ? 1 : 0)); }
    internal (int Width, int Height) GetSwapchainExtent()
    {
        CheckAccess();
        vk_swapchain_extent(out var swapchainWidth, out var swapchainHeight);
        return (swapchainWidth, swapchainHeight);
    }
    public void SubmitQueuedDraws() { CheckAccess(); vk_end_scene(); }
    public void Clear(float r, float g, float b, bool clearColor = true, bool clearDepth = true)
    {
        CheckAccess();
        Check(vk_clear(sceneTarget?.Handle ?? 0, r, g, b, 1, clearColor ? 1 : 0, clearDepth ? 1 : 0));
        if (clearColor) sceneTarget?.MarkContentChanged();
    }
    public void ClearViewport(float r, float g, float b, bool clearColor, bool clearDepth)
    {
        CheckAccess();
        Check(vk_clear_viewport(r, g, b, clearColor ? 1 : 0, clearDepth ? 1 : 0));
        if (clearColor) sceneTarget?.MarkContentChanged();
    }

    public void ClearTexture(D3D11Texture t, float r, float g, float b, float a = 0) =>
        ClearTexture(t, r, g, b, a, clearColor: true, clearDepth: false);

    public void ClearTexture(D3D11Texture t, float r, float g, float b, float a, bool clearColor, bool clearDepth)
    {
        CheckAccess();
        if (!clearColor && (!clearDepth || !t.HasDepth)) return;
        Check(vk_clear(t.Handle, r, g, b, a, clearColor ? 1 : 0, clearDepth && t.HasDepth ? 1 : 0));
        if (clearColor) t.MarkContentChanged();
    }
    public static void ValidateViewport(int x, int y, int w, int h, int maxW, int maxH)
    {
        if (x < 0 || y < 0 || w <= 0 || h <= 0 || x > maxW - w || y > maxH - h) throw new ArgumentOutOfRangeException(nameof(w));
    }
    public void SetViewport(int x, int y, int w, int h)
    {
        CheckAccess();
        ValidateViewport(x, y, w, h, sceneTarget?.Width ?? width, sceneTarget?.Height ?? height);
        if (sceneTarget is null) windowViewport = (x, y, w, h);
        vk_view(x, y, w, h);
    }

    public void SetSceneTarget(D3D11Texture? texture)
    {
        CheckAccess();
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
        CheckAccess();
        if (vk_vram(out var total, out var budget, out var usage) != 0 && total > 0)
            return D3D11VideoMemory.FromAdapterValues(total, budget, usage);
        if (OperatingSystem.IsLinux() && Directory.Exists("/sys/class/drm"))
        {
            foreach (string dir in Directory.EnumerateDirectories("/sys/class/drm", "card*"))
            {
                string prefix = dir + "/device/mem_info_vram_";
                if (File.Exists(prefix + "total") && File.Exists(prefix + "used"))
                    return D3D11VideoMemory.FromAdapterValues(0, ulong.Parse(File.ReadAllText(prefix + "total")), ulong.Parse(File.ReadAllText(prefix + "used")));
            }
        }
        return default;
    }
    D3D11Texture Allocate(int w, int h, bool mip, byte* data)
    {
        CheckAccess();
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
        CheckAccess();
        ValidateViewport(x, y, w, h, t?.Width ?? width, t?.Height ?? height);
        if (pixels.Length != checked(w * h * 4)) throw new ArgumentException(nameof(pixels));
        fixed (byte* ptr = pixels) Check(vk_upload(t?.Handle ?? 0, x, y, w, h, ptr));
        t?.MarkContentChanged();
    }
    public byte[] ReadTexturePixels(D3D11Texture? t = null)
    {
        CheckAccess();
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
        CheckAccess();
        ValidateViewport(sx, sy, w, h, s?.Width ?? width, s?.Height ?? height);
        ValidateViewport(dx, dy, w, h, d?.Width ?? width, d?.Height ?? height);
        Check(vk_copy(s?.Handle ?? 0, d?.Handle ?? 0, sx, sy, dx, dy, w, h));
        d?.MarkContentChanged();
    }
    public void DrawTextureRegion(D3D11Texture source, int sourceX, int sourceY, int sourceWidth, int sourceHeight, float destinationX, float destinationY, float destinationWidth, float destinationHeight, Vector4? tint = null, bool alphaBlend = true, D3D11Texture? destination = null)
        => DrawTextureRegions(source, [new(sourceX, sourceY, sourceWidth, sourceHeight, destinationX, destinationY, destinationWidth, destinationHeight)], tint, alphaBlend, destination);
    public void DrawTextureRegions(D3D11Texture source, ReadOnlySpan<D3D11TextureRegion> regions, Vector4? tint = null, bool alphaBlend = true, D3D11Texture? destination = null)
    {
        CheckAccess();
        ArgumentNullException.ThrowIfNull(source);
        if (!source.BelongsTo(this)) throw new ArgumentException("The texture belongs to a different renderer.", nameof(source));
        _ = source.Handle;
        if (destination is not null)
        {
            if (!destination.BelongsTo(this)) throw new ArgumentException("The texture belongs to a different renderer.", nameof(destination));
            _ = destination.Handle;
        }
        var color = tint ?? Vector4.One;
        ValidateColor(color.X, nameof(tint));
        ValidateColor(color.Y, nameof(tint));
        ValidateColor(color.Z, nameof(tint));
        ValidateColor(color.W, nameof(tint));
        foreach (var region in regions)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(region.SourceWidth);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(region.SourceHeight);
            if (!float.IsFinite(region.DestinationX) || !float.IsFinite(region.DestinationY) ||
                !float.IsFinite(region.DestinationWidth) || !float.IsFinite(region.DestinationHeight) ||
                region.DestinationWidth <= 0 || region.DestinationHeight <= 0)
                throw new ArgumentOutOfRangeException(nameof(regions), "Destination coordinates and dimensions must be finite, with positive dimensions.");
        }
        if (regions.IsEmpty || BlitClip.IsEmpty) return;
        if (source == destination)
        {
            // All regions in one draw must sample the frame as it was before the first blit.
            using var snapshot = CreateMutableTexture(source.Width, source.Height);
            CopyTextureRegion(source, snapshot, 0, 0, 0, 0, source.Width, source.Height);
            DrawTextureRegions(snapshot, regions, tint, alphaBlend, destination);
            return;
        }
        float w = destination?.Width ?? width, h = destination?.Height ?? height, sw = source.Width, sh = source.Height;
        Vector4* rects = stackalloc Vector4[512];
        int n = 0;
        bool drew = false;
        foreach (var a in regions)
        {
            // First clip source rectangle to [0, sw) x [0, sh), scaling destination proportionally (matches D3D11 TryClipRegion).
            long leftSkip = Math.Max(0L, -(long)a.SourceX);
            long topSkip = Math.Max(0L, -(long)a.SourceY);
            long rightEnd = Math.Min((long)a.SourceWidth, (long)source.Width - a.SourceX);
            long bottomEnd = Math.Min((long)a.SourceHeight, (long)source.Height - a.SourceY);
            if (rightEnd <= leftSkip || bottomEnd <= topSkip) continue;
            float clippedSx = a.SourceX + leftSkip;
            float clippedSy = a.SourceY + topSkip;
            float clippedSw = rightEnd - leftSkip;
            float clippedSh = bottomEnd - topSkip;
            float dx = a.DestinationX + leftSkip * a.DestinationWidth / a.SourceWidth;
            float dy = a.DestinationY + topSkip * a.DestinationHeight / a.SourceHeight;
            float dw = clippedSw * a.DestinationWidth / a.SourceWidth;
            float dh = clippedSh * a.DestinationHeight / a.SourceHeight;
            if (!float.IsFinite(dx + dw) || !float.IsFinite(dy + dh))
                throw new ArgumentOutOfRangeException(nameof(regions), "The clipped destination rectangle must remain finite.");
            float sx = clippedSx, sy = clippedSy, sourceWidth = clippedSw, sourceHeight = clippedSh;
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
            p[2] = color;
            // Sampling stays inside the clipped source rectangle, as without viewport clipping.
            p[3] = new((clippedSx + 0.5f) / sw, (clippedSy + 0.5f) / sh, (clippedSx + clippedSw - 0.5f) / sw, (clippedSy + clippedSh - 0.5f) / sh);
            if (++n == 128) { Check(vk_blit(source.Handle, destination?.Handle ?? 0, alphaBlend ? 1 : 0, rects, n)); drew = true; n = 0; }
        }
        if (n > 0) { Check(vk_blit(source.Handle, destination?.Handle ?? 0, alphaBlend ? 1 : 0, rects, n)); drew = true; }
        if (drew) destination?.MarkContentChanged();
    }
    public D3D11Mesh CreateMesh(ReadOnlySpan<D3D11Vertex> v, ReadOnlySpan<uint> i) => CreateResizableMesh(v, i, v.Length, (uint)i.Length, false);
    public D3D11Mesh CreateDynamicMesh(ReadOnlySpan<D3D11Vertex> v, ReadOnlySpan<uint> i) => CreateMesh(v, i);
    public D3D11Mesh CreateResizableMesh(ReadOnlySpan<D3D11Vertex> v, ReadOnlySpan<uint> i, int vc, uint ic, bool resizable = true)
    {
        CheckAccess();
        vc = Math.Max(v.Length, vc); ic = Math.Max((uint)i.Length, ic);
        if (vc <= 0 || ic == 0 || vc > uint.MaxValue / 56 || ic > uint.MaxValue / 4) throw new ArgumentOutOfRangeException(nameof(vc));
        var m = new D3D11Mesh(this, Check(vk_mesh(vc, ic)), vc, ic, resizable); Live.Add(m);
        TryUpdateResizableMesh(m, v, i); return m;
    }
    public bool TryUpdateResizableMesh(D3D11Mesh mesh, ReadOnlySpan<D3D11Vertex> v, ReadOnlySpan<uint> i)
    {
        CheckAccess();
        if (v.Length > mesh.VertexCapacity || i.Length > mesh.IndexCapacity) return false;
        fixed (D3D11Vertex* vp = v) fixed (uint* ip = i) Check(vk_update(mesh.Handle, vp, v.Length, ip, i.Length));
        mesh.Count = (uint)i.Length; return true;
    }
    public void UpdateResizableMeshIndices(D3D11Mesh mesh, ReadOnlySpan<uint> i)
    {
        CheckAccess();
        if (!mesh.IsResizable || i.Length > mesh.IndexCapacity || i.Length % 3 != 0) throw new ArgumentOutOfRangeException(nameof(i));
        if (i.Length > 0) fixed (uint* ip = i) Check(vk_update(mesh.Handle, null, 0, ip, i.Length));
        mesh.Count = (uint)i.Length;
    }
    public void UpdateMeshVertices(D3D11Mesh mesh, ReadOnlySpan<D3D11Vertex> v)
    {
        CheckAccess();
        fixed (D3D11Vertex* vp = v) Check(vk_update(mesh.Handle, vp, v.Length, null, 0));
    }
    public void SetSceneLighting(Vector3 ambient, Vector3 eye, ReadOnlySpan<D3D11Light> lights)
    {
        CheckAccess();
        ValidateColor(ambient.X, nameof(ambient));
        ValidateColor(ambient.Y, nameof(ambient));
        ValidateColor(ambient.Z, nameof(ambient));
        ValidateFiniteVector(eye, nameof(eye));
        if (lights.Length > MaximumLightingLights)
            throw new ArgumentOutOfRangeException(nameof(lights), "At most eight ordered lights can be active per scene.");
        for (int i = 0; i < lights.Length; i++)
        {
            var l = lights[i];
            if (l.Type is < 1 or > 3)
                throw new ArgumentOutOfRangeException(nameof(lights), "Light type must be directional (1), point (2), or spot (3).");
        }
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
        CheckAccess();
        ArgumentNullException.ThrowIfNull(mesh);
        if (!mesh.BelongsTo(this)) throw new ArgumentException("The mesh belongs to a different renderer.", nameof(mesh));
        var meshHandle = mesh.Handle;
        var activeIndexCount = indexCount ?? mesh.Count;
        if (activeIndexCount > mesh.Count) throw new ArgumentOutOfRangeException(nameof(indexCount));
        if (layers.Length > 8) throw new ArgumentOutOfRangeException(nameof(layers), "Vulkan supports at most eight texture stages here.");
        var state = lightingDrawState ?? D3D11LightingDrawState.Default;
        if ((state.Effects & ~SupportedEffects) != 0)
            throw new ArgumentOutOfRangeException(nameof(lightingDrawState), $"Entity FX flags 0x{state.Effects:x} include unsupported bits.");
        if ((uint)state.Blend > 3)
            throw new ArgumentOutOfRangeException(nameof(lightingDrawState), "Only replace, alpha, multiply, and additive entity blends are supported.");
        if ((uint)state.DepthMode > 2)
            throw new ArgumentOutOfRangeException(nameof(lightingDrawState), "Only normal, read-only and disabled depth modes are supported.");
        if ((state.Effects & 8) != 0) fog = null;
        var color = materialColor ?? Vector4.One;
        ValidateColor(color.X, nameof(materialColor));
        ValidateColor(color.Y, nameof(materialColor));
        ValidateColor(color.Z, nameof(materialColor));
        ValidateColor(color.W, nameof(materialColor));
        if (fog is { } activeFog)
        {
            if (worldView is null) throw new ArgumentException("Fog requires the mesh world-view transform.", nameof(worldView));
            ValidateColor(activeFog.Color.X, nameof(fog));
            ValidateColor(activeFog.Color.Y, nameof(fog));
            ValidateColor(activeFog.Color.Z, nameof(fog));
        }
        var matrices = MemoryMarshal.Cast<Vector4, Matrix4x4>(scene.AsSpan(0, 16));
        matrices[0] = wvp; matrices[1] = world ?? Matrix4x4.Identity; matrices[2] = worldView ?? Matrix4x4.Identity;
        // The shader reads the normal matrix only for lit draws (FX_FULLBRIGHT is 1).
        matrices[3] = (state.Effects & 1) == 0 && Matrix4x4.Invert(matrices[1], out var inv) ? Matrix4x4.Transpose(inv) : Matrix4x4.Identity;
        scene[16] = color; scene[19].X = state.Effects; scene[19].Y = state.Shininess;
        scene[52] = new(state.ConditionalAmbient, 0);
        // Fragment data: fog and parameters followed by 8 stages of 3 vectors each.
        nint* tex = stackalloc nint[8]; int* samplers = stackalloc int[8]; Vector4* fs = stackalloc Vector4[26];
        fs[0] = fog is { } f0 ? new(f0.Color, f0.Start) : Vector4.Zero;
        float mask = layers.Length > 0 && layers[0].Texture is not null && layers[0].Masked ? ((state.Effects & 32) != 0 ? 0 : MathF.Truncate(128 * color.W) / 255) : -1;
        fs[1] = new(fog?.End ?? 0, mask, state.Effects | (fog is not null ? FogEnabledFlag : 0), textureLodBias);
        D3D11TextureLayer none = default;
        for (int i = 0; i < 8; i++)
        {
            // By reference: the layer is a large struct and every draw visits all eight stages.
            ref readonly var l = ref i < layers.Length ? ref layers[i] : ref none;
            if (i < layers.Length)
            {
                if ((uint)l.CoordinateSet > 1) throw new ArgumentOutOfRangeException(nameof(layers), "Texture coordinate set must be zero or one.");
                if ((uint)l.Blend > 6) throw new ArgumentOutOfRangeException(nameof(layers), $"Texture blend mode {l.Blend} is not supported.");
                if (l.BumpMatrix is { } bm && (!float.IsFinite(bm.X) || !float.IsFinite(bm.Y) || !float.IsFinite(bm.Z) || !float.IsFinite(bm.W)))
                    throw new ArgumentOutOfRangeException(nameof(layers), "Bump matrix coefficients must be finite.");
                if (l.Texture is not null && !l.Texture.BelongsTo(this))
                    throw new ArgumentException("A texture belongs to a different renderer.", nameof(layers));
            }
            tex[i] = l.Texture?.Handle ?? 0; samplers[i] = (l.ClampU ? 1 : 0) | (l.ClampV ? 2 : 0);
            var m = l.UvTransform.GetValueOrDefault(Matrix3x2.Identity);
            // w: coordinate set in bit 0, texgen (1 sphere map, 2 + CubeMode cube map) above it.
            fs[2 + i * 3] = new(m.M11, m.M21, m.M31, (l.CoordinateSet != 0 ? 1 : 0) + 2 * l.TexGen);
            fs[3 + i * 3] = new(m.M12, m.M22, m.M32, tex[i] == 0 ? 0 : l.AlphaOnly ? l.Blend + 10 : l.UseAlpha ? l.Blend : -l.Blend);
            fs[4 + i * 3] = l.BumpMatrix.GetValueOrDefault();
        }
        int blend = state.Blend == 0 && alphaBlend ? 1 : state.Blend;
        fixed (Vector4* vs = scene) Check(vk_draw(meshHandle, activeIndexCount, tex, samplers, vs, fs, blend, state.DepthMode, state.Effects & 16, state.Wireframe ? 1 : 0, FlippedWinding ? 1 : 0));
        sceneTarget?.MarkContentChanged();
    }
}
