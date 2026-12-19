using System.Numerics;
using Blitz3DCS.Graphics.D3D11;

namespace Blitz3DCS.Engine.Windows;

/// <summary>
/// Blitz3D 2D canvas origin and viewport (bbgraphics.cpp:539-545, gxcanvas.cpp:272-299). Each buffer keeps its own
/// origin and viewport. Plot, Line, Rect, Oval, Text and the image drawing commands add the origin and are clipped
/// to the viewport; Cls fills only the viewport. CopyRect, pixel access and 3D rendering are unaffected.
/// </summary>
public static partial class LegacyGraphics
{
    /// <summary>Offsets subsequent 2D drawing on the current buffer.</summary>
    public static void Origin(int x, int y)
    {
        CheckThreadIfStarted();
        var target = GetBuffer(ResolveBufferHandle(0));
        target.OriginX = x;
        target.OriginY = y;
    }

    /// <summary>Restricts subsequent 2D drawing on the current buffer to a rectangle clipped to the buffer.</summary>
    public static void Viewport(int x, int y, int width, int height)
    {
        CheckThreadIfStarted();
        var target = GetBuffer(ResolveBufferHandle(0));
        long left = Math.Max(0L, x), top = Math.Max(0L, y);
        long right = Math.Min((long)target.Width, (long)x + width), bottom = Math.Min((long)target.Height, (long)y + height);
        target.HasViewport = true;
        // A rectangle outside the buffer selects an empty viewport (gxcanvas.cpp:282).
        if (right <= left || bottom <= top) (left, top, right, bottom) = (0, 0, 0, 0);
        target.ViewportX = (int)left;
        target.ViewportY = (int)top;
        target.ViewportWidth = (int)(right - left);
        target.ViewportHeight = (int)(bottom - top);
    }

    internal static (int X, int Y, int Width, int Height, int OriginX, int OriginY) GetCanvasStateForTesting()
    {
        var target = GetBuffer(ResolveBufferHandle(0));
        return target.HasViewport
            ? (target.ViewportX, target.ViewportY, target.ViewportWidth, target.ViewportHeight, target.OriginX, target.OriginY)
            : (0, 0, target.Width, target.Height, target.OriginX, target.OriginY);
    }

    private static bool ViewportCoversBuffer(BufferState target) =>
        target.ViewportX == 0 && target.ViewportY == 0 &&
        target.ViewportWidth == target.Width && target.ViewportHeight == target.Height;

    /// <summary>Applies the buffer's origin to a drawing position and selects its viewport for the renderer's 2D blits.</summary>
    private static CanvasScope BeginCanvas(BufferState target, ref int x, ref int y)
    {
        x += target.OriginX;
        y += target.OriginY;
        var front = target is FrontBufferState;
        if (!target.HasViewport || ViewportCoversBuffer(target)) return front ? new CanvasScope(null, true) : default;
        var renderer = RequireRenderer();
        renderer.BlitClip = BlitClip.Rectangle(target.ViewportX, target.ViewportY, target.ViewportWidth, target.ViewportHeight);
        return new CanvasScope(renderer, front);
    }

    private static void ClearViewportColor(BufferState target, float red, float green, float blue)
    {
        if (target.ViewportWidth <= 0 || target.ViewportHeight <= 0) return;
        var renderer = RequireRenderer();
        var destination = target.IsBackBuffer ? null : target.Frame!.Resource;
        renderer.DrawTextureRegion(DrawingWhitePixel(renderer), 0, 0, 1, 1,
            target.ViewportX, target.ViewportY, target.ViewportWidth, target.ViewportHeight,
            new Vector4(red, green, blue, 1), alphaBlend: false, destination: destination);
    }

    // A new display has a new back buffer canvas with the default origin and viewport.
    private static void ResetBackBufferCanvas()
    {
        var back = BackBufferState.Instance;
        back.OriginX = back.OriginY = 0;
        back.HasViewport = false;
        back.ViewportX = back.ViewportY = back.ViewportWidth = back.ViewportHeight = 0;
        FrontBufferState.Instance.ResetCanvas();
    }

    private readonly struct CanvasScope(D3D11Renderer? renderer, bool frontBuffer) : IDisposable
    {
        public void Dispose()
        {
            if (renderer is not null) renderer.BlitClip = default;
            if (frontBuffer) ShowFrontBuffer();
        }
    }
}
