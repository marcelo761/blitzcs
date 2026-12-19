using System.Numerics;
using System.Runtime.InteropServices;
using Blitz3DCS.Windowing;
using static Blitz3DCS.Graphics.Vulkan.VulkanNative;
using Blitz3DCS.Graphics.D3D11;

namespace Blitz3DCS.Graphics.Vulkan;

// The existing engine's draw contract is shared at compile time. No D3D device or DXGI library is used.
internal static unsafe class VulkanNative
{
    const string Lib = "libblitzvk.so";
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
    [DllImport(Lib)] internal static extern int vk_draw(nint mesh, uint count, nint* textures, int* filters, Vector4* vs, Vector4* fs, int blend, int depth, int twoSided, int wire);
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
    public bool IsCube => false;
    public D3D11Texture CubeFace(int blitzFace) => throw new InvalidOperationException("Texture is not a cube map.");

    public void Dispose()
    {
        if (handle == 0) return;
        owner.UnbindSceneTarget(this);
        vk_free_texture(handle);
        handle = 0;
        owner.Live.Remove(this);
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
    // std140 vertex data: 4 matrices, 4 material/scene vectors and 8 lights of 4 vectors each.
    readonly Vector4[] scene = new Vector4[52];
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
    public D3D11Texture FrontBuffer => throw Unsupported("FrontBuffer");
    public void PresentFrontBuffer() => throw Unsupported("FrontBuffer");
    public bool FlippedWinding
    {
        get => false;
        set { if (value) throw Unsupported("CreateMirror"); }
    }
    public D3D11Texture CreateCubeTexture(int width, int height) => throw Unsupported("Cube map textures (flag 128)");
    private static NotSupportedException Unsupported(string feature) =>
        new($"{feature} is not implemented by the Vulkan provider; it is available with Direct3D 11 on Windows.");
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
        if (BlitClip.Active)
        {
            if (BlitClip.IsEmpty) return;
            var clipped = new List<D3D11TextureRegion>(regions.Length);
            foreach (var region in regions)
                if (ClipRegion(region, BlitClip) is { } kept) clipped.Add(kept);
            var saved = BlitClip;
            BlitClip = default;
            try { DrawTextureRegions(source, CollectionsMarshal.AsSpan(clipped), tint, alphaBlend, destination); }
            finally { BlitClip = saved; }
            return;
        }
        float w = destination?.Width ?? width, h = destination?.Height ?? height, sw = source.Width, sh = source.Height;
        Vector4* rects = stackalloc Vector4[512];
        while (!regions.IsEmpty)
        {
            int n = Math.Min(128, regions.Length);
            for (int i = 0; i < n; i++)
            {
                var a = regions[i]; var p = rects + i * 4;
                p[0] = new(a.DestinationX / w, a.DestinationY / h, a.DestinationWidth / w, a.DestinationHeight / h);
                p[1] = new(a.SourceX / sw, a.SourceY / sh, a.SourceWidth / sw, a.SourceHeight / sh);
                p[2] = tint ?? Vector4.One;
                p[3] = new((a.SourceX + 0.5f) / sw, (a.SourceY + 0.5f) / sh, (a.SourceX + a.SourceWidth - 0.5f) / sw, (a.SourceY + a.SourceHeight - 0.5f) / sh);
            }
            Check(vk_blit(source.Handle, destination?.Handle ?? 0, alphaBlend ? 1 : 0, rects, n)); regions = regions[n..];
        }
    }
    /// <summary>Intersects a blit with the clip rectangle, moving the source edges by the same proportion.</summary>
    internal static D3D11TextureRegion? ClipRegion(D3D11TextureRegion region, BlitClip clip)
    {
        float left = Math.Max(region.DestinationX, clip.X), top = Math.Max(region.DestinationY, clip.Y);
        float right = Math.Min(region.DestinationX + region.DestinationWidth, clip.X + clip.Width);
        float bottom = Math.Min(region.DestinationY + region.DestinationHeight, clip.Y + clip.Height);
        if (right <= left || bottom <= top || region.DestinationWidth <= 0 || region.DestinationHeight <= 0) return null;
        if (left == region.DestinationX && top == region.DestinationY &&
            right == region.DestinationX + region.DestinationWidth && bottom == region.DestinationY + region.DestinationHeight) return region;
        var scaleX = region.SourceWidth / region.DestinationWidth;
        var scaleY = region.SourceHeight / region.DestinationHeight;
        var sourceLeft = (int)MathF.Round(region.SourceX + (left - region.DestinationX) * scaleX);
        var sourceTop = (int)MathF.Round(region.SourceY + (top - region.DestinationY) * scaleY);
        var sourceRight = (int)MathF.Round(region.SourceX + (right - region.DestinationX) * scaleX);
        var sourceBottom = (int)MathF.Round(region.SourceY + (bottom - region.DestinationY) * scaleY);
        if (sourceRight <= sourceLeft || sourceBottom <= sourceTop) return null;
        return new D3D11TextureRegion(sourceLeft, sourceTop, sourceRight - sourceLeft, sourceBottom - sourceTop,
            left, top, right - left, bottom - top);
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
        if ((state.Effects & 0x8000) != 0 || state.ConditionalAmbient != Vector3.Zero)
            throw Unsupported("Emissive BSP lighting (BSPLighting 0, BSPAmbientLight)");
        foreach (var layer in layers)
        {
            if (layer.TexGen != 0) throw Unsupported("Sphere and cube map texture coordinates");
            if (layer.Blend == 4) throw Unsupported("TextureBlend 4 (DOT3)");
        }
        var color = materialColor ?? Vector4.One;
        var matrices = MemoryMarshal.Cast<Vector4, Matrix4x4>(scene.AsSpan(0, 16));
        matrices[0] = wvp; matrices[1] = world ?? Matrix4x4.Identity; matrices[2] = worldView ?? Matrix4x4.Identity;
        matrices[3] = Matrix4x4.Invert(matrices[1], out var inv) ? Matrix4x4.Transpose(inv) : Matrix4x4.Identity;
        scene[16] = color; scene[19].X = state.Effects; scene[19].Y = Math.Clamp(state.Shininess, 0, 1);
        // Fragment data: fog and parameters followed by 8 stages of 3 vectors each.
        nint* tex = stackalloc nint[8]; int* samplers = stackalloc int[8]; Vector4* fs = stackalloc Vector4[26];
        fs[0] = new(fog?.Color ?? Vector3.Zero, fog?.Start ?? -1);
        float mask = layers.Length > 0 && layers[0].Masked ? ((state.Effects & 32) != 0 ? 0 : MathF.Truncate(128 * color.W) / 255) : -1;
        fs[1] = new(fog?.End ?? 0, mask, state.Effects, TextureLodBias);
        for (int i = 0; i < 8; i++)
        {
            var l = i < layers.Length ? layers[i] : default;
            tex[i] = l.Texture?.Handle ?? 0; samplers[i] = (l.ClampU ? 1 : 0) | (l.ClampV ? 2 : 0);
            var m = l.UvTransform ?? Matrix3x2.Identity;
            fs[2 + i * 3] = new(m.M11, m.M21, m.M31, l.CoordinateSet);
            fs[3 + i * 3] = new(m.M12, m.M22, m.M32, tex[i] == 0 ? 0 : l.UseAlpha ? l.Blend : -l.Blend);
            fs[4 + i * 3] = l.BumpMatrix ?? Vector4.Zero;
        }
        int blend = state.Blend == 0 && alphaBlend ? 1 : state.Blend;
        if ((uint)blend > 3 || (uint)state.DepthMode > 2) throw new ArgumentOutOfRangeException(nameof(lightingDrawState));
        fixed (Vector4* vs = scene) Check(vk_draw(mesh.Handle, indexCount ?? mesh.Count, tex, samplers, vs, fs, blend, state.DepthMode, state.Effects & 16, state.Wireframe ? 1 : 0));
    }
}
