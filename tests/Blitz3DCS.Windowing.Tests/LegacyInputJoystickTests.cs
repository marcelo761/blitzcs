using System.Diagnostics;
using Blitz3DCS.Windowing;
using BlitzCS.LegacyRuntime;
using Xunit;

namespace Blitz3DCS.Windowing.Tests;

public sealed class LegacyInputJoystickTests
{
    [Fact]
    public void RuntimeStats_writes_heap_and_gc_counts_to_trace()
    {
        using var writer = new StringWriter();
        using var listener = new TextWriterTraceListener(writer);
        Trace.Listeners.Add(listener);
        try
        {
            LegacyInput.RuntimeStats();
            Trace.Flush();
            var text = writer.ToString();
            Assert.Contains("Managed heap bytes", text);
            Assert.Contains("Collections (gen0/1/2)", text);
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    [Fact]
    public void Stop_without_debugger_or_open_window_returns_cleanly()
    {
        if (Debugger.IsAttached) return;
        LegacyInput.CloseWindow();
        LegacyInput.Stop();
    }

    [Fact]
    public void Joystick_commands_return_safe_zero_defaults_when_no_pad_is_connected()
    {
        LegacyInput.CloseWindow();
        LegacyInput.FlushJoy();
        Assert.Equal(0, LegacyInput.JoyType(99));
        Assert.Equal(0, LegacyInput.JoyDown(1, 99));
        Assert.Equal(0, LegacyInput.JoyHit(1, 99));
        Assert.Equal(0, LegacyInput.GetJoy(99));
        Assert.Equal(0, LegacyInput.JoyWait(99));
        Assert.Equal(0, LegacyInput.WaitJoy(99));
        Assert.Equal(0, LegacyInput.JoyHat(99));
        Assert.Equal(0f, LegacyInput.JoyX(99));
        Assert.Equal(0f, LegacyInput.JoyY(99));
        Assert.Equal(0f, LegacyInput.JoyZ(99));
        Assert.Equal(0f, LegacyInput.JoyU(99));
        Assert.Equal(0f, LegacyInput.JoyV(99));
        Assert.Equal(0f, LegacyInput.JoyPitch(99));
        Assert.Equal(0f, LegacyInput.JoyYaw(99));
        Assert.Equal(0f, LegacyInput.JoyRoll(99));
        Assert.Equal(0, LegacyInput.JoyXDir(99));
        Assert.Equal(0, LegacyInput.JoyYDir(99));
        Assert.Equal(0, LegacyInput.JoyZDir(99));
        Assert.Equal(0, LegacyInput.JoyUDir(99));
        Assert.Equal(0, LegacyInput.JoyVDir(99));
    }

    [Fact]
    public void JoystickState_direction_maps_deadzone_and_positive_negative_axes()
    {
        Assert.Equal(-1, JoystickState.Direction(-0.8f));
        Assert.Equal(0, JoystickState.Direction(0.0f));
        Assert.Equal(1, JoystickState.Direction(0.8f));
    }
}
