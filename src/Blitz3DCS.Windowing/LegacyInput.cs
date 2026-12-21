namespace Blitz3DCS.Windowing;

/// <summary>Historical keyboard/mouse bindings backed by an explicitly owned SDL window.</summary>
/// <remarks>OpenWindow is a host bootstrap extension, not an implementation of Graphics3D.</remarks>
public static partial class LegacyInput
{
    private static WindowHost? _host;
    private static bool _applicationWindow;
    private static bool _pointerVisible = true;
    private static WindowHost Host => _host ?? throw new InvalidOperationException(
        "Input requires an active window. Open the Blitz3DCS window host first.");

    internal const int ImplicitWindowWidth = 400;
    internal const int ImplicitWindowHeight = 300;

    // Legacy programs poll or clear input queues before their first graphics mode.
    // Graphics adopts this same application window when the program opens a display.
    private static WindowHost InputQueueHost => _host ?? (OperatingSystem.IsWindows()
        ? EnsureApplicationWindow("Blitz3DCS") : Host);

    // Blocking wait commands need a visible window so the user can press a key or click.
    // Matches Blitz3D V1.118's implicit 400x300 window when no Graphics/Graphics3D was called.
    private static WindowHost WaitHost
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return Host;
            var host = _host ?? EnsureApplicationWindow("Blitz3DCS");
            if (_applicationWindow && !host.IsVisible)
            {
                host.SetSize(ImplicitWindowWidth, ImplicitWindowHeight);
                host.Show();
            }
            return host;
        }
    }

    /// <summary>The currently open SDL window, for renderer components that must share its native window.</summary>
    public static WindowHost CurrentWindow
    {
        get
        {
            var host = Host;
            _ = host.CloseRequested; // Validate that the window is live and accessed from its owning thread.
            return host;
        }
    }

    public static void OpenWindow(int width, int height, string title)
    {
        if (_host is not null) throw new InvalidOperationException("A window host is already open.");
        _host = new WindowHost(width, height, title);
        _applicationWindow = false;
        ApplyPointerVisibility();
    }

    public static void CloseWindow()
    {
        if (_host is null) return;
        _host.Dispose();
        _host = null;
        _applicationWindow = false;
    }

    internal static WindowHost EnsureApplicationWindow(string title)
    {
        if (_host is null)
        {
            _host = WindowHost.CreateHiddenApplicationWindow(title);
            _applicationWindow = true;
            ApplyPointerVisibility();
        }
        return _host;
    }

    internal static void HideApplicationWindow()
    {
        if (_host is not null && _applicationWindow) _host.Hide();
    }

    internal static bool TrySetWindowTitle(string title)
    {
        if (_host is null) return false;
        _host.SetTitle(title);
        return true;
    }

    public static void PumpEvents() => Host.PumpEvents();
    public static int WindowOpen()
    {
        if (_host is null) return 0;
        _host.PumpEvents();
        return _host.CloseRequested ? 0 : 1;
    }
    public static int WindowFocused() { Host.PumpEvents(); return Host.HasFocus ? 1 : 0; }
    public static int KeyDown(int key) => InputQueueHost.KeyDown(key);
    public static int KeyHit(int key) => InputQueueHost.KeyHit(key);
    public static int GetKey() => InputQueueHost.GetKey();
    public static int WaitKey() => WaitHost.WaitKey();
    public static void FlushKeys() => InputQueueHost.FlushKeys();
    public static int MouseDown(int button) => InputQueueHost.MouseDown(button);
    public static int MouseHit(int button) => InputQueueHost.MouseHit(button);
    public static int GetMouse() => InputQueueHost.GetMouse();
    public static int WaitMouse() => WaitHost.WaitMouse();
    public static int MouseWait() => WaitHost.WaitMouse();
    public static int MouseX() => InputQueueHost.MouseX();
    public static int MouseY() => InputQueueHost.MouseY();
    public static int MouseZ() => InputQueueHost.MouseZ();
    public static int MouseXSpeed() => InputQueueHost.MouseXSpeed();
    public static int MouseYSpeed() => InputQueueHost.MouseYSpeed();
    public static int MouseZSpeed() => InputQueueHost.MouseZSpeed();
    public static void FlushMouse() => InputQueueHost.FlushMouse();
    public static void MoveMouse(int x, int y) => Host.MoveMouse(x, y);

    public static void HidePointer()
    {
        _pointerVisible = false;
        _host?.HidePointer();
    }

    public static void ShowPointer()
    {
        _pointerVisible = true;
        _host?.ShowPointer();
    }

    private static void ApplyPointerVisibility()
    {
        if (_pointerVisible) _host!.ShowPointer();
        else _host!.HidePointer();
    }
}

/// <summary>Host lifecycle helpers for the shared application window; not BASIC command bindings.</summary>
public static class ApplicationWindowBootstrap
{
    public static WindowHost EnsureApplicationWindow(string title = "Blitz3DCS") => LegacyInput.EnsureApplicationWindow(title);
    public static void HideApplicationWindow() => LegacyInput.HideApplicationWindow();
    public static bool TrySetWindowTitle(string title) => LegacyInput.TrySetWindowTitle(title);
}
