using System.Runtime.InteropServices;
using System.Globalization;
using BlitzCS.LegacyRuntime;
using BlitzCS.NativeInterop;
using Blitz3DCS.Engine.Windows;
using Blitz3DCS.Runtime;
using Blitz3DCS.Windowing;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

[Collection("LegacyGraphics static state")]
public sealed class LegacyGraphicsSystemWindowsSmokeTests
{
    [Fact]
    public void Legacy_display_modes_and_bank_rect_use_the_persistent_native_window()
        => RunSmoke();

    [WindowsInputSmokeFact]
    public void Input_queues_are_available_before_the_first_graphics_mode()
    {
        LegacyGraphics.ResetForTests();
        LegacyInput.CloseWindow();
        try
        {
            Assert.Throws<InvalidOperationException>(() => LegacyInput.CurrentWindow);
            LegacyInput.FlushKeys();
            LegacyInput.FlushMouse();
            Assert.Equal(0, LegacyInput.GetKey());
            Assert.Equal(0, LegacyInput.GetMouse());
            Assert.Equal(0, LegacyInput.MouseX());
            Assert.Equal(0, LegacyInput.MouseY());
            var window = LegacyInput.CurrentWindow;

            LegacyGraphics.Graphics3D(320, 240, mode: 2);
            Assert.Same(window, LegacyInput.CurrentWindow);
            Assert.Equal((320, 240), (window.ClientWidth, window.ClientHeight));
        }
        finally
        {
            LegacyGraphics.EndGraphics();
            LegacyInput.CloseWindow();
            LegacyGraphics.ResetForTests();
        }
    }

    [WindowsInputSmokeFact]
    public void Implicit_window_opens_at_400x300_on_front_buffer_and_upgrades_to_explicit_graphics()
    {
        LegacyGraphics.ResetForTests();
        LegacyInput.CloseWindow();
        try
        {
            LegacyGraphics.AppTitle("Implicit Title");
            LegacyGraphics.ClsColor(10, 20, 30);
            LegacyGraphics.Cls();

            Assert.True(LegacyGraphics.IsImplicitGraphicsForTesting);
            Assert.Equal(400, LegacyGraphics.GraphicsWidth());
            Assert.Equal(300, LegacyGraphics.GraphicsHeight());
            Assert.Equal(32, LegacyGraphics.GraphicsDepth());
            Assert.Equal(LegacyGraphics.FrontBuffer(), LegacyGraphics.GraphicsBuffer());
            var window = LegacyInput.CurrentWindow;
            Assert.True(window.IsVisible);
            Assert.Equal((400, 300), (window.ClientWidth, window.ClientHeight));
            var hwnd = window.GetWin32WindowHandle();

            LegacyGraphics.Graphics3D(640, 480, 0, 2);
            Assert.False(LegacyGraphics.IsImplicitGraphicsForTesting);
            Assert.Equal(640, LegacyGraphics.GraphicsWidth());
            Assert.Equal(480, LegacyGraphics.GraphicsHeight());
            Assert.Equal(LegacyGraphics.BackBuffer(), LegacyGraphics.GraphicsBuffer());
            Assert.Same(window, LegacyInput.CurrentWindow);
            Assert.Equal(hwnd, window.GetWin32WindowHandle());
            Assert.Equal((640, 480), (window.ClientWidth, window.ClientHeight));
        }
        finally
        {
            LegacyGraphics.EndGraphics();
            LegacyInput.CloseWindow();
            LegacyGraphics.ResetForTests();
        }
    }

    [WindowsInputSmokeFact]
    public void VWait_and_MouseWait_open_implicit_400x300_window_before_graphics()
    {
        LegacyGraphics.ResetForTests();
        LegacyInput.CloseWindow();
        try
        {
            LegacyGraphics.VWait();
            Assert.True(LegacyGraphics.IsImplicitGraphicsForTesting);
            Assert.Equal((400, 300), (LegacyGraphics.GraphicsWidth(), LegacyGraphics.GraphicsHeight()));
            Assert.Equal(LegacyGraphics.FrontBuffer(), LegacyGraphics.GraphicsBuffer());
            Assert.True(LegacyInput.CurrentWindow.IsVisible);

            LegacyGraphics.EndGraphics();
            LegacyInput.CloseWindow();
            LegacyGraphics.ResetForTests();

            // Simulate a queued click while MouseWait opens the visible 400x300 window.
            LegacyInput.FlushMouse();
            var hidden = LegacyInput.CurrentWindow;
            Assert.False(hidden.IsVisible);
            var hwnd = hidden.GetWin32WindowHandle();
            using var clickPosted = new ManualResetEventSlim(false);
            var poster = Task.Run(() =>
            {
                var deadline = Environment.TickCount64 + 3000;
                while (!NativeTestMessages.IsWindowVisible(hwnd) && Environment.TickCount64 < deadline)
                    Thread.Sleep(20);
                Assert.True(NativeTestMessages.IsWindowVisible(hwnd));
                NativeTestMessages.PostLeftClick(hwnd, 50, 50);
                clickPosted.Set();
            });
            var button = LegacyInput.MouseWait();
            Assert.True(clickPosted.Wait(TimeSpan.FromSeconds(5)));
            poster.GetAwaiter().GetResult();
            Assert.Equal(1, button);
            Assert.True(hidden.IsVisible);
            Assert.Equal((400, 300), (hidden.ClientWidth, hidden.ClientHeight));
        }
        finally
        {
            LegacyGraphics.EndGraphics();
            LegacyInput.CloseWindow();
            LegacyGraphics.ResetForTests();
        }
    }

    private static class NativeTestMessages
    {
        private const uint WmLButtonDown = 0x0201;
        private const uint WmLButtonUp = 0x0202;
        private const nint MkLButton = 0x0001;

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsWindowVisible(nint hWnd);

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

        public static void PostLeftClick(nint hWnd, int x, int y)
        {
            nint lParam = (y << 16) | (x & 0xFFFF);
            PostMessageW(hWnd, WmLButtonDown, MkLButton, lParam);
            PostMessageW(hWnd, WmLButtonUp, 0, lParam);
        }
    }

    private sealed class WindowsInputSmokeFactAttribute : FactAttribute
    {
        public WindowsInputSmokeFactAttribute()
        {
            if (!OperatingSystem.IsWindows())
                Skip = "This probe uses the native Windows application window.";
            else if (Environment.GetEnvironmentVariable("BLITZCS_RUN_D3D11_SMOKE") != "1")
                Skip = "Set BLITZCS_RUN_D3D11_SMOKE=1 to exercise native input and graphics.";
        }
    }

    [Fact]
    public void Fullscreen_graphics_uses_the_requested_display_mode_and_can_return_to_windowed()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("BLITZCS_RUN_D3D11_SMOKE") != "1") return;

        LegacyGraphics.ResetForTests();
        LegacyInput.CloseWindow();
        try
        {
            var window = ApplicationWindowBootstrap.EnsureApplicationWindow();
            var handle = window.GetWin32WindowHandle();
            var modes = SdlWindowBackend.GetPrimaryDisplayModes();
            Assert.NotEmpty(modes);
            var mode = modes.FirstOrDefault(mode => mode is { Width: 1920, Height: 1080 }, modes[0]);

            Assert.Throws<InvalidOperationException>(() => LegacyGraphics.Graphics3D(17, 19, mode: 1));
            Assert.False(window.IsFullscreen);

            LegacyGraphics.Graphics3D(640, 480, mode: 2);
            LegacyGraphics.Graphics3D(mode.Width, mode.Height, mode: 1);
            Assert.True(window.IsFullscreen);
            Assert.Equal((mode.Width, mode.Height), (window.ClientWidth, window.ClientHeight));
            Assert.Equal((mode.Width, mode.Height), (LegacyGraphics.GraphicsWidth(), LegacyGraphics.GraphicsHeight()));
            Assert.Equal(handle, window.GetWin32WindowHandle());
            LegacyGraphics.Cls();
            LegacyGraphics.Flip(0);

            LegacyGraphics.EndGraphics();
            Assert.False(window.IsFullscreen);
            LegacyGraphics.Graphics3D(320, 240, mode: 2);
            Assert.False(window.IsFullscreen);
            Assert.Equal((320, 240), (window.ClientWidth, window.ClientHeight));
            Assert.Equal(handle, window.GetWin32WindowHandle());
        }
        finally
        {
            LegacyGraphics.EndGraphics();
            LegacyInput.CloseWindow();
            LegacyGraphics.ResetForTests();
        }
    }

    internal static void RunSmoke()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("BLITZCS_RUN_D3D11_SMOKE") != "1") return;

        LegacyGraphics.ResetForTests();
        // EndGraphics hides the shared SDL window and preserves its last client size.
        // This test starts before the first Graphics3D call, with a new hidden window.
        LegacyInput.CloseWindow();
        try
        {
            var modeCount = LegacyGraphics.CountGfxModes3D();
            Assert.True(modeCount > 0);
            Assert.Equal(modeCount, LegacyGraphics.CountGfxModes());
            Assert.All(Enumerable.Range(1, modeCount), mode =>
            {
                var width = LegacyGraphics.GfxModeWidth(mode);
                var height = LegacyGraphics.GfxModeHeight(mode);
                Assert.True(width > 0);
                Assert.True(height > 0);
                Assert.Equal(32, LegacyGraphics.GfxModeDepth(mode));
                Assert.Equal(1, LegacyGraphics.GfxMode3D(mode));
                Assert.Equal(1, LegacyGraphics.GfxModeExists(width, height, 32));
                Assert.Equal(1, LegacyGraphics.GfxMode3DExists(width, height, 32));
                Assert.Equal(1, LegacyGraphics.GfxModeExists(width, height, 16));
                Assert.Equal(1, LegacyGraphics.GfxMode3DExists(width, height, 16));
                Assert.Equal(0, LegacyGraphics.GfxModeExists(width, height, 24));
                Assert.Equal(0, LegacyGraphics.GfxMode3DExists(width, height, 24));
            });
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.GfxModeWidth(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.GfxModeDepth(modeCount + 1));
            Assert.Equal(0, LegacyGraphics.GraphicsDepth());
            Assert.Equal(0, LegacyGraphics.GfxDriver3D(0));
            Assert.Equal(1, LegacyGraphics.GfxDriver3D(1));
            Assert.Equal(0, LegacyGraphics.GfxDriver3D(2));
            LegacyGraphics.SetGfxDriver(0);
            LegacyGraphics.SetGfxDriver(1);
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.SetGfxDriver(2));

            LegacyGraphics.AppTitle("Blitz3DCS native system smoke", "Blitz3DCS native system error");
            var windowHandleText = LegacyWindowBindings.SystemProperty("AppHWND");
            Assert.True(long.TryParse(windowHandleText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var windowHandleValue));
            Assert.NotEqual(0L, windowHandleValue);
            var windowToken = unchecked((int)windowHandleValue);
            var desktop = LegacyWindowBindings.api_GetDesktopWindow();

            var bank = LegacyBanks.CreateBank(16);
            try
            {
                Assert.Equal(1, LegacyWindowBindings.api_GetClientRect(desktop, bank));
                Assert.True(LegacyBanks.PeekInt(bank, 8) > 0);
                Assert.True(LegacyBanks.PeekInt(bank, 12) > 0);
                Assert.Equal(1, LegacyWindowBindings.api_GetClientRect(windowToken, bank));
                Assert.Equal(1, LegacyBanks.PeekInt(bank, 8));
                Assert.Equal(1, LegacyBanks.PeekInt(bank, 12));

            Assert.Equal("0", LegacyWindowBindings.SystemProperty("Direct3DDevice7"));
            LegacyGraphics.Graphics3D(320, 240);
            Assert.Equal(32, LegacyGraphics.GraphicsDepth());
            var device = LegacyDirect3DDevice.Current;
            Assert.NotNull(device);
            Assert.Equal(device.Token.ToString(CultureInfo.InvariantCulture), LegacyWindowBindings.SystemProperty("direct3ddevice7"));
            Assert.Equal((320, 240), (device.Width, device.Height));
            if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
                VerifyNativeDevice(device.Token);
            Assert.Equal(1, LegacyGraphics.CountGfxDrivers());
            var vulkan = typeof(LegacyGraphics).Assembly.GetReferencedAssemblies().Any(name => name.Name == "Blitz3DCS.Graphics.Vulkan");
            Assert.Equal(vulkan ? "Vulkan" : "Direct3D 11", LegacyGraphics.GfxDriverName(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.GfxDriverName(2));
            LegacyGraphics.HidePointer();
            LegacyGraphics.ShowPointer();
            // Only the application window belongs to this thread's input queue.
            Assert.Contains(LegacyWindowBindings.api_GetFocus(), new[] { 0, windowToken });
            var afterGraphicsHandle = LegacyWindowBindings.SystemProperty("AppHWND");
                Assert.Equal(windowHandleText, afterGraphicsHandle);
                Assert.Equal(1, LegacyWindowBindings.api_GetClientRect(windowToken, bank));
                Assert.Equal(320, LegacyBanks.PeekInt(bank, 8));
                Assert.Equal(240, LegacyBanks.PeekInt(bank, 12));
            }
            finally { LegacyBanks.FreeBank(bank); }
        }
        finally
        {
            LegacyGraphics.EndGraphics();
            Assert.Equal("0", LegacyWindowBindings.SystemProperty("Direct3DDevice7"));
            LegacyInput.CloseWindow();
            LegacyGraphics.ResetForTests();
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint DeviceCall(nint device);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint ClearCall(nint device, uint count, nint rectangles, uint flags, uint color, float depth, uint stencil);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint RenderStateCall(nint device, uint state, uint value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint DrawCall(nint device, uint primitive, uint format, nint vertices, uint count, uint flags);

    private static void VerifyNativeDevice(int token)
    {
        var resolve = Assert.IsType<Func<int, (bool Handled, nint Address)>>(
            AppContext.GetData("__BlitzCS.LegacyDevicePointerResolver"));
        var pointer = resolve(token);
        Assert.True(pointer.Handled);
        Assert.NotEqual(nint.Zero, pointer.Address);
        Assert.Equal(pointer, resolve(token));
        Assert.False(resolve(123).Handled);

        var device = pointer.Address;
        var vtable = Marshal.ReadIntPtr(device);
        T Method<T>(int slot) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(vtable, slot * nint.Size));

        Assert.Equal(2u, Method<DeviceCall>(1)(device));
        var vertices = Marshal.AllocHGlobal(48);
        try
        {
            int[] data =
            [
                BitConverter.SingleToInt32Bits(-0.8f), BitConverter.SingleToInt32Bits(-0.8f), 0x3f000000, unchecked((int)0xffff0000),
                0, BitConverter.SingleToInt32Bits(0.8f), 0x3f000000, unchecked((int)0xffff0000),
                BitConverter.SingleToInt32Bits(0.8f), BitConverter.SingleToInt32Bits(-0.8f), 0x3f000000, unchecked((int)0xffff0000)
            ];
            Marshal.Copy(data, 0, vertices, data.Length);
            Assert.Equal(0u, Method<ClearCall>(10)(device, 0, 0, 3, 0xff000000, 1, 0));
            Assert.Equal(0u, Method<DeviceCall>(5)(device));
            Assert.Equal(0u, Method<RenderStateCall>(20)(device, 137, 0));
            Assert.Equal(0u, Method<RenderStateCall>(20)(device, 22, 1));
            Assert.Equal(0u, Method<DrawCall>(25)(device, 4, 0x42, vertices, 3, 0));
            Assert.Equal(0u, Method<DeviceCall>(6)(device));
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(160, 120).R);
            Assert.Equal((byte)0, LegacyGraphics.ReadPixelForTesting(0, 0).R);
        }
        finally
        {
            Marshal.FreeHGlobal(vertices);
            Assert.Equal(1u, Method<DeviceCall>(2)(device));
        }
    }

}
