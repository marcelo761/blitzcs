using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Blitz3DCS.Graphics.D3D11;

/// <summary>
/// Cube maps (Blitz3D texture flag 128). Each face is an ordinary render-target texture, so every buffer command
/// works on the selected face unchanged; the sampled TextureCube is refreshed from faces written since the last draw.
/// </summary>
public sealed partial class D3D11Renderer
{
    private const int CubeSlotBase = 8;
    private readonly ID3D11ShaderResourceView?[] _cubeDesired = new ID3D11ShaderResourceView?[8];
    private readonly ID3D11ShaderResourceView?[] _cubeBound = new ID3D11ShaderResourceView?[8];

    public D3D11Texture CreateCubeTexture(int width, int height)
    {
        CheckAccess();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        var faces = new D3D11Texture[6];
        ID3D11Texture2D? resource = null;
        ID3D11ShaderResourceView? view = null;
        try
        {
            for (var face = 0; face < faces.Length; face++) faces[face] = CreateMutableTexture(width, height);
            resource = _device!.CreateTexture2D(new Texture2DDescription(Format.R8G8B8A8_UNorm, (uint)width, (uint)height,
                6, 1, BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, 1, 0,
                ResourceOptionFlags.TextureCube));
            view = _device.CreateShaderResourceView(resource, new ShaderResourceViewDescription
            {
                Format = Format.R8G8B8A8_UNorm,
                ViewDimension = ShaderResourceViewDimension.TextureCube,
                TextureCube = new TextureCubeShaderResourceView { MostDetailedMip = 0, MipLevels = 1 }
            });
            var cube = new D3D11Texture(this, resource, view, width, height, mutable: true)
            {
                CubeFaces = faces,
                CubeFaceVersions = Enumerable.Repeat(-1, 6).ToArray()
            };
            _textures.Add(cube);
            return cube;
        }
        catch
        {
            view?.Dispose();
            resource?.Dispose();
            foreach (var face in faces) if (face is not null) DisposeTexture(face);
            throw;
        }
    }

    private void BindStageTexture(int stage, D3D11Texture texture)
    {
        if (texture.CubeFaces is null)
        {
            _pixelShaderResources[stage] = texture.ShaderResourceView;
            return;
        }
        SynchronizeCubeFaces(texture);
        _cubeDesired[stage] = texture.ShaderResourceView;
    }

    private void SynchronizeCubeFaces(D3D11Texture cube)
    {
        var faces = cube.CubeFaces!;
        var versions = cube.CubeFaceVersions!;
        for (var face = 0; face < faces.Length; face++)
        {
            if (versions[face] == faces[face].ContentVersion) continue;
            _context!.CopySubresourceRegion(cube.Resource, (uint)face, 0, 0, 0, faces[face].Resource, 0, null);
            versions[face] = faces[face].ContentVersion;
        }
    }
}
