using Vortice.Direct3D11;

namespace Blitz3DCS.Graphics.D3D11;

/// <summary>Renderer-owned RGBA8 texture and shader-resource view.</summary>
public sealed class D3D11Texture : IDisposable
{
    private bool _disposed;
    private bool _mipmapsDirty;

    internal D3D11Texture(
        D3D11Renderer owner,
        ID3D11Texture2D resource,
        ID3D11ShaderResourceView view,
        int width,
        int height,
        bool mutable,
        ID3D11RenderTargetView? renderTargetView = null, ID3D11DepthStencilView? depthView = null)
    {
        Owner = owner;
        Resource = resource;
        ShaderResourceView = view;
        Width = width;
        Height = height;
        IsMutable = mutable;
        RenderTargetView = renderTargetView;
        DepthView = depthView;
    }

    internal D3D11Renderer Owner { get; }
    internal ID3D11Texture2D Resource { get; }
    internal ID3D11ShaderResourceView ShaderResourceView { get; }
    internal ID3D11RenderTargetView? RenderTargetView { get; }
    internal ID3D11DepthStencilView? DepthView { get; }
    internal bool IsMutable { get; }

    public int Width { get; }
    public int Height { get; }
    public int MipLevels => checked((int)Resource.Description.MipLevels);

    internal bool HasMipmaps => MipLevels > 1;
    internal bool MipmapsDirty => _mipmapsDirty;

    internal void MarkMipmapsDirty()
    {
        ContentVersion++;
        if (HasMipmaps)
            _mipmapsDirty = true;
    }

    /// <summary>Counts writes, so a cube map knows which of its faces changed since it last copied them.</summary>
    internal int ContentVersion { get; private set; }

    /// <summary>The six writable faces of a cube map, in D3D order (+X, -X, +Y, -Y, +Z, -Z); null for 2D textures.</summary>
    internal D3D11Texture[]? CubeFaces { get; init; }
    internal int[]? CubeFaceVersions { get; init; }
    public bool IsCube => CubeFaces is not null;

    /// <summary>The face a Blitz3D face index (0 left, 1 front, 2 right, 3 back, 4 up, 5 down) names.</summary>
    public D3D11Texture CubeFace(int blitzFace) => CubeFaces is { } faces
        ? faces[blitzFace switch { 0 => 1, 1 => 4, 2 => 0, 3 => 5, 4 => 2, 5 => 3, _ => throw new ArgumentOutOfRangeException(nameof(blitzFace)) }]
        : throw new InvalidOperationException("The texture is not a cube map.");

    internal void MarkMipmapsClean() => _mipmapsDirty = false;

    public void Dispose()
    {
        if (_disposed) return;
        Owner.DisposeTexture(this);
    }

    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    internal void DisposeFromRenderer()
    {
        if (_disposed) return;
        _disposed = true;
        if (CubeFaces is not null)
            foreach (var face in CubeFaces) face.DisposeFromRenderer();
        DepthView?.Dispose();
        RenderTargetView?.Dispose();
        ShaderResourceView.Dispose();
        Resource.Dispose();
    }
}
