using Vortice.Direct3D11;

namespace Blitz3DCS.Graphics.D3D11;

/// <summary>
/// Blitz3D's FrontBuffer is the surface on screen. A DXGI swap chain exposes no writable front buffer, so the
/// renderer keeps a copy of the last presented frame once a program asks for it: reads see what is on screen,
/// and <see cref="PresentFrontBuffer"/> shows drawing done on the copy at once without disturbing the back buffer.
/// </summary>
public sealed partial class D3D11Renderer
{
    private D3D11Texture? _frontBuffer;
    private ID3D11Texture2D? _frontBufferSave;

    /// <summary>A render-target copy of the frame on screen, kept current by every Present from now on.</summary>
    public D3D11Texture FrontBuffer
    {
        get
        {
            CheckAccess();
            if (_frontBuffer is { } existing && existing.Width == _width && existing.Height == _height) return existing;
            if (_frontBuffer is not null) DisposeTexture(_frontBuffer);
            _frontBuffer = CreateMutableTexture(_width, _height);
            return _frontBuffer;
        }
    }

    /// <summary>Whether a program asked for the front buffer, so Present copies each frame into it.</summary>
    public bool HasFrontBuffer => _frontBuffer is not null;

    private void CopyPresentedFrameToFrontBuffer()
    {
        if (_frontBuffer is null || _frontBuffer.Width != _width || _frontBuffer.Height != _height) return;
        using var backBuffer = _swapChain!.GetBuffer<ID3D11Texture2D>(0);
        _context!.CopyResource(_frontBuffer.Resource, backBuffer);
    }

    /// <summary>
    /// Shows the front-buffer copy now. The back buffer's contents are kept: with antialiasing they live in the
    /// multisampled target, otherwise they are saved around the present and restored after it.
    /// </summary>
    public void PresentFrontBuffer()
    {
        CheckAccess();
        if (_frontBuffer is null) return;
        EndIfWindowClosed();
        ClearPipelineState();
        using (var backBuffer = _swapChain!.GetBuffer<ID3D11Texture2D>(0))
        {
            if (_antialiasSampleCount == 1)
            {
                _frontBufferSave ??= _device!.CreateTexture2D(backBuffer.Description with
                {
                    BindFlags = BindFlags.None,
                    MiscFlags = ResourceOptionFlags.None
                });
                _context!.CopyResource(_frontBufferSave, backBuffer);
            }
            _context!.CopyResource(backBuffer, _frontBuffer.Resource);
        }
        HandlePresentResult(_swapChain.Present(0, Vortice.DXGI.PresentFlags.None));
        if (_antialiasSampleCount == 1)
        {
            using var backBuffer = _swapChain.GetBuffer<ID3D11Texture2D>(0);
            _context!.CopyResource(backBuffer, _frontBufferSave!);
        }
        BindRenderTargets();
    }
}
