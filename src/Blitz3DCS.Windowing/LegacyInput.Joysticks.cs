using BlitzCS.LegacyRuntime;

namespace Blitz3DCS.Windowing;

public static partial class LegacyInput
{
    private static JoystickState? Pad(int port) => _host?.JoystickBackend()?.Joystick(port);

    public static int WaitJoy(int port = 0)
    {
        while (Pad(port) is { } pad)
        {
            if (Host.CloseRequested) throw new OperationCanceledException();
            int button = pad.Get();
            if (button != 0) return button;
            Thread.Sleep(20);
        }
        return 0;
    }

    public static void FlushJoy()
    {
        var backend = _host?.JoystickBackend();
        for (int port = 0; backend?.Joystick(port) is { } pad; port++) pad.Flush();
    }

    public static int JoyType(int port = 0) => Pad(port)?.Type ?? 0;
    public static int JoyDown(int button, int port = 0) => Pad(port)?.Down(button) ?? 0;
    public static int JoyHit(int button, int port = 0) => Pad(port)?.Hit(button) ?? 0;
    public static int GetJoy(int port = 0) => Pad(port)?.Get() ?? 0;
    public static int JoyWait(int port = 0) => WaitJoy(port);
    public static int JoyHat(int port = 0) => Pad(port)?.Hat ?? 0;
    private static float PadAxis(int port, int index) => Pad(port)?.Axis(index) ?? 0;
    public static float JoyX(int port = 0) => PadAxis(port, 0);
    public static float JoyY(int port = 0) => PadAxis(port, 1);
    public static float JoyZ(int port = 0) => PadAxis(port, 2);
    public static float JoyU(int port = 0) => PadAxis(port, 6);
    public static float JoyV(int port = 0) => PadAxis(port, 7);
    public static float JoyPitch(int port = 0) => PadAxis(port, 3) * 180;
    public static float JoyYaw(int port = 0) => PadAxis(port, 4) * 180;
    public static float JoyRoll(int port = 0) => PadAxis(port, 5) * 180;
    public static int JoyXDir(int port = 0) => JoystickState.Direction(JoyX(port));
    public static int JoyYDir(int port = 0) => JoystickState.Direction(JoyY(port));
    public static int JoyZDir(int port = 0) => JoystickState.Direction(JoyZ(port));
    public static int JoyUDir(int port = 0) => JoystickState.Direction(JoyU(port));
    public static int JoyVDir(int port = 0) => JoystickState.Direction(JoyV(port));
}
