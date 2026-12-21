using Blitz3DCS.Graphics.D3D11;

namespace Blitz3DCS.Engine.Windows;

/// <summary>
/// FrontBuffer (bbgraphics.cpp bbFrontBuffer): the buffer on screen. Reads see the last presented frame; anything
/// drawn on it appears at once, as drawing on the DirectDraw primary surface did, while the back buffer keeps its
/// contents for the next Flip.
/// </summary>
public static partial class LegacyGraphics
{
    private const int FrontBufferHandle = 2;

    public static int FrontBuffer()
    {
        CheckThreadIfStarted();
        EnsureImplicitGraphicsIfWindows();
        // From the first request on, every Flip also keeps a copy of the presented frame.
        _ = RequireRenderer().FrontBuffer;
        return FrontBufferHandle;
    }

    private static void ShowFrontBuffer() => RequireRenderer().PresentFrontBuffer();

    private static void ShowIfFrontBuffer(BufferState buffer)
    {
        if (buffer is FrontBufferState) ShowFrontBuffer();
    }

    private sealed class FrontBufferState : BufferState
    {
        private TextureFrame? _frame;
        public static FrontBufferState Instance { get; } = new();
        public override bool IsBackBuffer => false;
        public override int Width => _width;
        public override int Height => _height;

        public override TextureFrame Frame
        {
            get
            {
                var texture = RequireRenderer().FrontBuffer;
                if (!ReferenceEquals(_frame?.Resource, texture)) _frame = new TextureFrame(texture, FrontBufferHandle);
                return _frame;
            }
        }

        protected override void UploadPixels(byte[] pixels)
        {
            base.UploadPixels(pixels);
            ShowFrontBuffer();
        }

        public void ResetCanvas()
        {
            OriginX = OriginY = 0;
            HasViewport = false;
            ViewportX = ViewportY = ViewportWidth = ViewportHeight = 0;
        }
    }
}
