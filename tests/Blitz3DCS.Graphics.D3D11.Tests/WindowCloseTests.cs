using System.Runtime.InteropServices;
using Blitz3DCS.Graphics.D3D11;
using Blitz3DCS.Windowing;
using Xunit;

namespace Blitz3DCS.Graphics.D3D11.Tests;

/// <summary>
/// Blitz3D's window procedure answers WM_CLOSE (the X button, Alt+F4, "Close window" on the taskbar) by posting
/// WM_END, and the program ends at the runtime's next message pump. A Flip loop must therefore end the program.
/// </summary>
[Collection(SdlWindowCollection.Name)]
public sealed class WindowCloseTests
{
    private const uint WmClose = 0x0010;

    [WindowsD3D11SmokeFact]
    public void Present_ends_the_program_after_the_window_is_asked_to_close()
    {
        using var window = new WindowHost(1, 1, "close request smoke");
        using var renderer = new D3D11Renderer(64, 64, "close request smoke", window);
        renderer.Clear(0, 0, 0);
        renderer.Present(vsync: false);

        Assert.True(PostMessage(window.GetWin32WindowHandle(), WmClose, 0, 0));

        var closed = Assert.Throws<OperationCanceledException>(() => renderer.Present(vsync: false));
        Assert.Equal(true, closed.Data["Blitz3DCS.WindowClosed"]);
    }

    [WindowsD3D11SmokeFact]
    public void Front_buffer_present_ends_the_program_after_the_window_is_asked_to_close()
    {
        using var window = new WindowHost(1, 1, "close request front buffer smoke");
        using var renderer = new D3D11Renderer(64, 64, "close request front buffer smoke", window);
        _ = renderer.FrontBuffer;
        renderer.Clear(0, 0, 0);
        renderer.Present(vsync: false);
        Assert.True(renderer.HasFrontBuffer);

        Assert.True(PostMessage(window.GetWin32WindowHandle(), WmClose, 0, 0));

        var closed = Assert.Throws<OperationCanceledException>(renderer.PresentFrontBuffer);
        Assert.Equal(true, closed.Data["Blitz3DCS.WindowClosed"]);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint hwnd, uint message, nint wParam, nint lParam);

    private sealed class WindowsD3D11SmokeFactAttribute : FactAttribute
    {
        public WindowsD3D11SmokeFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "D3D11 is a Windows-only runtime.";
            else if (Environment.GetEnvironmentVariable("BLITZCS_RUN_D3D11_SMOKE") != "1")
                Skip = "Set BLITZCS_RUN_D3D11_SMOKE=1 to run the real device/window smoke test.";
        }
    }
}

/// <summary>Runs the classes that open an SDL window one after another: SDL allows one window host per process.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SdlWindowCollection
{
    public const string Name = "SDL window";
}
