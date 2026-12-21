using System.Runtime.InteropServices;
using Blitz3DCS.Windowing;

namespace Blitz3DCS.Engine.Windows;

/// <summary>
/// Blitz3D driver switches, capability queries and frame statistics (bbblitz3d.cpp:216-348, gxscene.cpp:50-290,
/// bbgraphics.cpp:365-545). Switches whose Direct3D 7 render state has no visible effect on a 32-bit D3D11
/// device keep their value so the program observes the same state transitions.
/// </summary>
public static partial class LegacyGraphics
{
    // The D3D11 pipeline samples up to eight texture layers in one pass, the Blitz3D MAX_TEXTURES limit.
    private const int HardwareTextureStages = 8;
    private static bool _hwMultiTex = true;
    private static bool _dither;
    private static int _terrainMaxVertices, _terrainMaxTriangles;

    /// <summary>Enables or disables dithering. A 32-bit swap chain has no dither stage, matching a 32-bit D3D7 display.</summary>
    public static void Dither(int enable)
    {
        CheckThreadIfStarted();
        _ = RequireRenderer();
        _dither = enable != 0;
    }

    /// <summary>
    /// Requests W-buffering. Blitz3D only honours it on a 16-bit depth buffer with W-buffer caps
    /// (gxscene.cpp:61,283); the D3D11 depth buffer is 24-bit, so the request is ignored like the original.
    /// </summary>
    public static void WBuffer(int enable)
    {
        CheckThreadIfStarted();
        _ = RequireRenderer();
        _ = enable;
    }

    /// <summary>
    /// Enables or disables hardware multitexturing. When disabled Blitz3D reports one texture unit and renders
    /// extra layers in additional blended passes; the D3D11 pipeline composes the same layers in a single pass.
    /// </summary>
    public static void HWMultiTex(int enable)
    {
        CheckThreadIfStarted();
        _ = RequireRenderer();
        _hwMultiTex = enable != 0;
    }

    /// <summary>Returns the texture units used per pass: all hardware stages, or 1 after HWMultiTex 0.</summary>
    public static int HWTexUnits()
    {
        CheckThreadIfStarted();
        _ = RequireRenderer();
        return _hwMultiTex ? HardwareTextureStages : 1;
    }

    /// <summary>
    /// Returns the Blitz3D driver capability level: 110 when cube maps are available, otherwise 100.
    /// Both Direct3D 11 and Vulkan implement cube-map textures (flag 128), matching original Blitz3D V1.118.
    /// </summary>
    public static int GfxDriverCaps3D()
    {
        CheckThreadIfStarted();
        _ = RequireRenderer();
        return 110;
    }

    /// <summary>Returns 1 after the graphics device was lost (removed or reset), otherwise 0.</summary>
    public static int GraphicsLost()
    {
        CheckThreadIfStarted();
        return _renderer is { IsDeviceLost: true } ? 1 : 0;
    }

    /// <summary>
    /// Blitz3D backs up a managed canvas so its pixels survive a lost display. Buffers here live in video memory
    /// that is not lost on mode switches, so the command only validates the buffer.
    /// </summary>
    public static void BufferDirty(int buffer)
    {
        CheckThreadIfStarted();
        _ = GetBuffer(buffer);
    }

    /// <summary>
    /// Returns Blitz3D rendering statistics: 0 is the number of mesh triangles tested by the last UpdateWorld,
    /// 1 and 2 are the largest terrain vertex and triangle counts built so far. Other slots stay zero.
    /// </summary>
    public static float Stats3D(int type) => type switch
    {
        0 => LegacyScene.Current.CollisionTrianglesTested,
        1 => _terrainMaxVertices,
        2 => _terrainMaxTriangles,
        >= 3 and < 10 => 0f,
        _ => throw new ArgumentOutOfRangeException(nameof(type), "Stats3D accepts statistics 0 to 9.")
    };

    /// <summary>Waits for the next vertical blank. Like bbVWait (bbgraphics.cpp:517) the frame count is not used.</summary>
    public static void VWait(int frames = 1)
    {
        CheckThreadIfStarted();
        _ = frames;
        EnsureImplicitGraphicsIfWindows();
        RequireRenderer().WaitForVerticalBlank();
    }

    /// <summary>Returns the scan line the display is currently refreshing, or 0 when the driver cannot report it.</summary>
    public static int ScanLine()
    {
        CheckThreadIfStarted();
        _ = RequireRenderer();
        return DisplayScanLine.Read(LegacyInput.CurrentWindow.GetWin32WindowHandle());
    }

    // TerrainRep::render keeps the most vertices and triangles any terrain render produced.
    private static void RecordTerrainStats(int vertices, int triangles)
    {
        _terrainMaxVertices = Math.Max(_terrainMaxVertices, vertices);
        _terrainMaxTriangles = Math.Max(_terrainMaxTriangles, triangles);
    }

    /// <summary>Graphics modes 6 and 7 suspend the program while another application is active.</summary>
    private static void SuspendWhileInactive()
    {
        var window = LegacyInput.CurrentWindow;
        while (!window.HasFocus && !window.CloseRequested)
        {
            window.PumpEvents();
            Thread.Sleep(10);
        }
    }

    // gxScene state is recreated by every Graphics3D call.
    private static void ResetDriverState()
    {
        _hwMultiTex = true;
        _dither = false;
    }

    internal static bool DitherForTesting => _dither;

    private static class DisplayScanLine
    {
        public static int Read(nint hwnd)
        {
            var monitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (monitor == 0 || !GetMonitorInfoW(monitor, ref info)) return 0;
            var hdc = CreateDCW(info.Device, null, null, 0);
            if (hdc == 0) return 0;
            try
            {
                var open = new OpenAdapterFromHdc { Hdc = hdc };
                if (D3DKMTOpenAdapterFromHdc(ref open) != 0) return 0;
                try
                {
                    var scan = new GetScanLineArgs { Adapter = open.Adapter, VidPnSourceId = open.VidPnSourceId };
                    return D3DKMTGetScanLine(ref scan) == 0 ? (int)scan.ScanLine : 0;
                }
                finally
                {
                    var close = new CloseAdapter { Adapter = open.Adapter };
                    _ = D3DKMTCloseAdapter(ref close);
                }
            }
            finally { DeleteDC(hdc); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MonitorInfoEx
        {
            public int Size;
            public int MonitorLeft, MonitorTop, MonitorRight, MonitorBottom;
            public int WorkLeft, WorkTop, WorkRight, WorkBottom;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct OpenAdapterFromHdc
        {
            public nint Hdc;
            public uint Adapter;
            public uint LuidLow;
            public int LuidHigh;
            public uint VidPnSourceId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GetScanLineArgs
        {
            public uint Adapter;
            public uint VidPnSourceId;
            public byte InVerticalBlank;
            public uint ScanLine;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CloseAdapter { public uint Adapter; }

        [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfoEx info);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        private static extern nint CreateDCW(string driver, string? device, string? output, nint init);
        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteDC(nint hdc);
        [DllImport("gdi32.dll")] private static extern int D3DKMTOpenAdapterFromHdc(ref OpenAdapterFromHdc args);
        [DllImport("gdi32.dll")] private static extern int D3DKMTGetScanLine(ref GetScanLineArgs args);
        [DllImport("gdi32.dll")] private static extern int D3DKMTCloseAdapter(ref CloseAdapter args);
    }
}
