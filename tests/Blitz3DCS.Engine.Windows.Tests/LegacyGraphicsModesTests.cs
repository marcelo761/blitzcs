using Blitz3DCS.Engine.Windows;
using Blitz3DCS.Windowing;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

[Collection("LegacyGraphics static state")]
public sealed class LegacyGraphicsModesTests
{
    [Fact]
    public void Invalid_graphics_modes_and_depths_are_rejected()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Throws<NotSupportedException>(() => LegacyGraphics.Graphics3D(320, 240, depth: 8, mode: 2));
        Assert.Throws<NotSupportedException>(() => LegacyGraphics.Graphics3D(320, 240, depth: 32, mode: 4));
        Assert.Throws<NotSupportedException>(() => LegacyGraphics.Graphics3D(320, 240, depth: 32, mode: 5));
        Assert.Throws<NotSupportedException>(() => LegacyGraphics.Graphics3D(320, 240, depth: 32, mode: 99));
        Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.Graphics3D(0, 240, depth: 32, mode: 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.Graphics3D(320, 0, depth: 32, mode: 2));
    }

    [Fact]
    public void Display_modes_and_runtime_switching_across_modes_0_1_2_3_6_7_work_cleanly()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("BLITZCS_RUN_D3D11_SMOKE") != "1") return;

        LegacyGraphics.ResetForTests();
        LegacyInput.CloseWindow();
        var previousDebugMode = LegacyGraphics.DebugGraphicsMode;
        try
        {
            var count = LegacyGraphics.CountGfxModes();
            Assert.True(count > 0);
            Assert.Equal(count, LegacyGraphics.CountGfxModes3D());

            var firstWidth = LegacyGraphics.GfxModeWidth(1);
            var firstHeight = LegacyGraphics.GfxModeHeight(1);
            Assert.Equal(32, LegacyGraphics.GfxModeDepth(1));
            Assert.Equal(1, LegacyGraphics.GfxMode3D(1));
            Assert.Equal(1, LegacyGraphics.GfxModeExists(firstWidth, firstHeight, 0));
            Assert.Equal(1, LegacyGraphics.GfxModeExists(firstWidth, firstHeight, 32));
            Assert.Equal(1, LegacyGraphics.GfxMode3DExists(firstWidth, firstHeight, 32));
            Assert.Equal(0, LegacyGraphics.GfxModeExists(17, 19, 32));

            // Mode 0 in debug builds opens windowed.
            LegacyGraphics.DebugGraphicsMode = true;
            LegacyGraphics.Graphics3D(320, 240, 32, 0);
            AssertDisplayAlive(320, 240, expectedFullscreen: false);

            // Mode 2: windowed 16/24/32/0 depths accepted.
            foreach (var depth in new[] { 0, 16, 24, 32 })
            {
                LegacyGraphics.Graphics3D(256, 192, depth, 2);
                AssertDisplayAlive(256, 192, expectedFullscreen: false);
            }

            // Mode 3: scaled/resizable window.
            LegacyGraphics.Graphics3D(320, 200, 32, 3);
            AssertDisplayAlive(320, 200, expectedFullscreen: false);

            // Mode 6: auto-suspending window.
            LegacyGraphics.Graphics3D(240, 180, 32, 6);
            Assert.True(LegacyGraphics.AutoSuspendForTesting);
            AssertDisplayAlive(240, 180, expectedFullscreen: false, flipIfUnfocused: false);

            // Mode 7: scaled auto-suspending window.
            LegacyGraphics.Graphics3D(240, 180, 32, 7);
            Assert.True(LegacyGraphics.AutoSuspendForTesting);
            AssertDisplayAlive(240, 180, expectedFullscreen: false, flipIfUnfocused: false);

            // Mode 1: fullscreen using a real supported display mode, then switch back to windowed.
            var modes = SdlWindowBackend.GetPrimaryDisplayModes();
            var fsMode = modes.FirstOrDefault(m => m is { Width: 1920, Height: 1080 }, modes[0]);
            LegacyGraphics.Graphics3D(fsMode.Width, fsMode.Height, 32, 1);
            Assert.False(LegacyGraphics.AutoSuspendForTesting);
            AssertDisplayAlive(fsMode.Width, fsMode.Height, expectedFullscreen: true);

            // Direct runtime switch from fullscreen back to mode 2 without explicit EndGraphics.
            LegacyGraphics.Graphics3D(320, 240, 32, 2);
            AssertDisplayAlive(320, 240, expectedFullscreen: false);

            // Capabilities, memory queries, VWait, ScanLine.
            Assert.Equal(110, LegacyGraphics.GfxDriverCaps3D());
            Assert.Equal(0, LegacyGraphics.GraphicsLost());
            Assert.True(LegacyGraphics.TotalVidMem() > 0);
            Assert.True(LegacyGraphics.AvailVidMem() >= 0);
            Assert.True(LegacyGraphics.ScanLine() >= 0);
            LegacyGraphics.VWait();

            // EndGraphics and re-open cleanly.
            LegacyGraphics.EndGraphics();
            Assert.Equal(0, LegacyGraphics.GraphicsWidth());
            Assert.Equal(0, LegacyGraphics.GraphicsHeight());
            Assert.Equal(0, LegacyGraphics.GraphicsDepth());

            LegacyGraphics.Graphics3D(160, 120, 32, 2);
            AssertDisplayAlive(160, 120, expectedFullscreen: false);
        }
        finally
        {
            LegacyGraphics.DebugGraphicsMode = previousDebugMode;
            LegacyGraphics.EndGraphics();
            LegacyInput.CloseWindow();
            LegacyGraphics.ResetForTests();
        }
    }

    private static void AssertDisplayAlive(int width, int height, bool expectedFullscreen, bool flipIfUnfocused = true)
    {
        var window = LegacyInput.CurrentWindow;
        Assert.Equal(expectedFullscreen, window.IsFullscreen);
        Assert.Equal(width, LegacyGraphics.GraphicsWidth());
        Assert.Equal(height, LegacyGraphics.GraphicsHeight());
        Assert.Equal(32, LegacyGraphics.GraphicsDepth());
        LegacyGraphics.ClsColor(16, 128, 224);
        LegacyGraphics.Cls();
        var px = LegacyGraphics.ReadPixelForTesting(width / 2, height / 2);
        Assert.Equal((byte)16, px.R);
        Assert.Equal((byte)128, px.G);
        Assert.Equal((byte)224, px.B);
        if (flipIfUnfocused || window.HasFocus)
            LegacyGraphics.Flip(0);
    }
}
