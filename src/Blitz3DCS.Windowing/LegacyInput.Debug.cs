using System.Diagnostics;

namespace Blitz3DCS.Windowing;

/// <summary>Blitz3D input-mode switches and debugger statements (bbinput.cpp:234-240, bbruntime.cpp:9-12, basic.cpp:506).</summary>
public static partial class LegacyInput
{
    private static bool _directInput;

    /// <summary>
    /// Selects DirectInput (1) or Windows messages (0) as the keyboard and mouse source. Both map to the same SDL
    /// events here, so the switch only changes the value DirectInputEnabled reports.
    /// </summary>
    public static void EnableDirectInput(int enable) => _directInput = enable != 0;

    /// <summary>Returns the last EnableDirectInput selection; Blitz3D starts with DirectInput disabled.</summary>
    public static int DirectInputEnabled() => _directInput ? 1 : 0;

    /// <summary>
    /// Debugger breakpoint. With a .NET debugger attached it breaks into it. Without one, Blitz3D suspends the
    /// program (gxRuntime::forceSuspend) until the window is closed, which then ends the program.
    /// </summary>
    public static void Stop()
    {
        if (Debugger.IsAttached)
        {
            Debugger.Break();
            return;
        }
        var host = _host;
        if (host is null) return;
        while (!host.CloseRequested)
        {
            host.PumpEvents();
            Thread.Sleep(20);
        }
        throw new OperationCanceledException();
    }

    /// <summary>
    /// Writes runtime statistics to the debug trace, like the debugger log of the original. The managed runtime has
    /// no reference-counted string or object allocator, so it reports the managed heap instead of those counters.
    /// </summary>
    public static void RuntimeStats()
    {
        Trace.WriteLine($"Managed heap bytes :{GC.GetTotalMemory(false)}");
        Trace.WriteLine($"Collections (gen0/1/2) :{GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}");
    }

    internal static void ResetDebugStateForTesting() => _directInput = false;
}
