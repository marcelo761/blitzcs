using System.Runtime.InteropServices;
using Blitz3DCS.Graphics.D3D11;

namespace Blitz3DCS.Graphics.Vulkan;

internal sealed unsafe partial class VulkanRenderer
{
    private const uint MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct Win32Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoExW
    {
        public uint Size;
        public Win32Rect Monitor;
        public Win32Rect Work;
        public uint Flags;
        public fixed char Device[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Win32GammaRamp
    {
        public fixed ushort Red[256];
        public fixed ushort Green[256];
        public fixed ushort Blue[256];
    }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfoExW info);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateDCW(string driver, string device, string? output, nint initData);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(nint hdc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDeviceGammaRamp(nint hdc, ref Win32GammaRamp ramp);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDeviceGammaRamp(nint hdc, ref Win32GammaRamp ramp);

    private bool _gammaApplied;
    private bool _gammaSaved;
    private Win32GammaRamp _savedGammaRamp;
    private string? _gammaDeviceName;
    private D3D11GammaApplyStatus _lastGammaStatus = D3D11GammaApplyStatus.WindowedNoOp;

    public D3D11GammaApplyStatus LastGammaStatus => _lastGammaStatus;

    /// <summary>
    /// Applies a 256-entry RGB gamma ramp (values in [0, 255]) to the containing Windows monitor HDC via
    /// <c>SetDeviceGammaRamp</c> when running in fullscreen mode. In windowed mode this is a no-op,
    /// matching original Blitz3D V1.118 and the Direct3D 11 renderer.
    /// </summary>
    public D3D11GammaApplyStatus ApplyGammaRamp(
        ReadOnlySpan<float> red,
        ReadOnlySpan<float> green,
        ReadOnlySpan<float> blue,
        bool isFullscreen)
    {
        CheckAccess();
        if (red.Length != 256 || green.Length != 256 || blue.Length != 256)
            throw new ArgumentException("Gamma ramps must contain exactly 256 entries per channel.");

        if (!isFullscreen)
        {
            _lastGammaStatus = D3D11GammaApplyStatus.WindowedNoOp;
            return _lastGammaStatus;
        }

        if (!OperatingSystem.IsWindows())
        {
            _lastGammaStatus = D3D11GammaApplyStatus.NotAvailable;
            return _lastGammaStatus;
        }

        var deviceName = GetContainingMonitorDeviceName();
        if (deviceName is null)
        {
            _lastGammaStatus = D3D11GammaApplyStatus.NoOutput;
            return _lastGammaStatus;
        }

        var hdc = CreateDCW("DISPLAY", deviceName, null, 0);
        if (hdc == 0)
        {
            _lastGammaStatus = D3D11GammaApplyStatus.NoOutput;
            return _lastGammaStatus;
        }

        try
        {
            if (!_gammaSaved || !string.Equals(_gammaDeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
            {
                Win32GammaRamp current = default;
                if (!GetDeviceGammaRamp(hdc, ref current))
                {
                    _lastGammaStatus = D3D11GammaApplyStatus.NotAvailable;
                    return _lastGammaStatus;
                }
                _savedGammaRamp = current;
                _gammaDeviceName = deviceName;
                _gammaSaved = true;
            }

            var ramp = BuildWin32GammaRamp(red, green, blue);
            if (!SetDeviceGammaRamp(hdc, ref ramp))
            {
                _lastGammaStatus = D3D11GammaApplyStatus.NotAvailable;
                return _lastGammaStatus;
            }

            _gammaApplied = true;
            _lastGammaStatus = D3D11GammaApplyStatus.Applied;
            return _lastGammaStatus;
        }
        finally
        {
            _ = DeleteDC(hdc);
        }
    }

    /// <summary>Restores the monitor's previous gamma ramp if a fullscreen ramp was applied.</summary>
    public void ResetGammaRampIfApplied()
    {
        if (!_gammaApplied) return;
        _gammaApplied = false;
        if (!OperatingSystem.IsWindows()) return;

        var deviceName = _gammaDeviceName ?? GetContainingMonitorDeviceName();
        if (deviceName is null) return;

        var hdc = CreateDCW("DISPLAY", deviceName, null, 0);
        if (hdc == 0) return;
        try
        {
            var restore = _gammaSaved ? _savedGammaRamp : BuildIdentityWin32GammaRamp();
            _ = SetDeviceGammaRamp(hdc, ref restore);
        }
        finally
        {
            _ = DeleteDC(hdc);
            _gammaSaved = false;
            _gammaDeviceName = null;
        }
    }

    private string? GetContainingMonitorDeviceName()
    {
        nint hwnd;
        try
        {
            hwnd = window.GetWin32WindowHandle();
        }
        catch
        {
            return null;
        }
        if (hwnd == 0) return null;

        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor == 0) return null;

        MonitorInfoExW info = default;
        info.Size = (uint)sizeof(MonitorInfoExW);
        if (!GetMonitorInfoW(monitor, ref info)) return null;

        return new string(info.Device);
    }

    internal static Win32GammaRamp BuildWin32GammaRamp(
        ReadOnlySpan<float> red,
        ReadOnlySpan<float> green,
        ReadOnlySpan<float> blue)
    {
        if (red.Length != 256 || green.Length != 256 || blue.Length != 256)
            throw new ArgumentException("Gamma ramps must contain exactly 256 entries per channel.");

        Win32GammaRamp ramp = default;
        for (var i = 0; i < 256; i++)
        {
            ramp.Red[i] = ToGammaWord(red[i]);
            ramp.Green[i] = ToGammaWord(green[i]);
            ramp.Blue[i] = ToGammaWord(blue[i]);
        }
        return ramp;
    }

    private static Win32GammaRamp BuildIdentityWin32GammaRamp()
    {
        Win32GammaRamp ramp = default;
        for (var i = 0; i < 256; i++)
        {
            var v = (ushort)(i * 257);
            ramp.Red[i] = v;
            ramp.Green[i] = v;
            ramp.Blue[i] = v;
        }
        return ramp;
    }

    private static ushort ToGammaWord(float value)
    {
        if (!float.IsFinite(value)) return 0;
        var clamped = Math.Clamp(value, 0f, 255f);
        return (ushort)Math.Clamp(MathF.Round(clamped * 257f), 0f, 65535f);
    }
}
