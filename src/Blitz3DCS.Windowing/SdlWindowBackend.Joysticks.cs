using System.Runtime.InteropServices;
using BlitzCS.LegacyRuntime;

namespace Blitz3DCS.Windowing;

public sealed partial class SdlWindowBackend
{
    private const uint JoystickSubsystem = 0x200;
    private readonly List<(uint Id, nint Device, JoystickState State)> joysticks = [];
    private bool joystickStarted;

    internal JoystickState? Joystick(int port)
    {
        if (!joystickStarted)
        {
            if (!Native.SDL_InitSubSystem(JoystickSubsystem)) return null;
            joystickStarted = true;
            var ids = Native.SDL_GetJoysticks(out var count);
            if (ids != 0)
            {
                try
                {
                    for (int i = 0; i < count; i++) OpenJoystick(unchecked((uint)Marshal.ReadInt32(ids, i * 4)));
                }
                finally { Native.SDL_free(ids); }
            }
        }
        return (uint)port < joysticks.Count ? joysticks[port].State : null;
    }

    private static float NormalizeAxis(short raw) => raw / (raw < 0 ? 32768f : 32767f);

    private void OpenJoystick(uint id)
    {
        foreach (var pad in joysticks) if (pad.Id == id) return;
        var device = Native.SDL_OpenJoystick(id);
        if (device == 0) return;
        var state = new JoystickState(Native.SDL_IsGamepad(id));
        int axes = Math.Min(8, Native.SDL_GetNumJoystickAxes(device));
        int buttons = Math.Min(255, Native.SDL_GetNumJoystickButtons(device));
        for (int i = 0; i < axes; i++) state.SetAxis(i, NormalizeAxis(Native.SDL_GetJoystickAxis(device, i)));
        for (int i = 0; i < buttons; i++) state.Button(i, Native.SDL_GetJoystickButton(device, i), initial: true);
        if (Native.SDL_GetNumJoystickHats(device) > 0) state.SetHat(Native.SDL_GetJoystickHat(device, 0));
        joysticks.Add((id, device, state));
    }

    private void HandleJoystick(SdlEvent e)
    {
        if (!joystickStarted) return;
        // SDL_Joy*Event.which shares offset 16 with windowID. Axis/hat/button is byte 20.
        uint id = e.WindowId;
        if (e.Type == 0x605) { OpenJoystick(id); return; }
        for (int i = 0; i < joysticks.Count; i++)
        {
            var pad = joysticks[i];
            if (pad.Id != id) continue;
            switch (e.Type)
            {
                case 0x600: pad.State.SetAxis(e.JoyIndex, NormalizeAxis(e.JoyAxisValue)); break;
                case 0x602 when e.JoyIndex == 0: pad.State.SetHat(e.JoyHatValue); break;
                case 0x603: case 0x604: pad.State.Button(e.JoyIndex, e.Type == 0x603); break;
                case 0x606:
                    Native.SDL_CloseJoystick(pad.Device);
                    joysticks.RemoveAt(i);
                    break;
            }
            return;
        }
    }

    private void CloseJoysticks()
    {
        if (!joystickStarted) return;
        foreach (var pad in joysticks) Native.SDL_CloseJoystick(pad.Device);
        joysticks.Clear();
        Native.SDL_QuitSubSystem(JoystickSubsystem);
        joystickStarted = false;
    }

    private static partial class Native
    {
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern nint SDL_GetJoysticks(out int count);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool SDL_IsGamepad(uint id);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern nint SDL_OpenJoystick(uint id);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern void SDL_CloseJoystick(nint device);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern int SDL_GetNumJoystickAxes(nint device);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern int SDL_GetNumJoystickButtons(nint device);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern int SDL_GetNumJoystickHats(nint device);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern short SDL_GetJoystickAxis(nint device, int axis);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool SDL_GetJoystickButton(nint device, int button);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern byte SDL_GetJoystickHat(nint device, int hat);
    }
}
