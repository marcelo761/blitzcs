using BlitzCS.LegacyRuntime;
using Xunit;

namespace BlitzCS.CLI.Tests;

public sealed class LegacyJoystickTests
{
    [Fact]
    public void IndependentHitCountsAndButtonQueueSurvivePolling()
    {
        var pad = new JoystickState();
        pad.Button(0, true);
        pad.Button(0, true);
        pad.Button(0, false);
        pad.Button(3, true);
        pad.Button(0, true);
        Assert.Equal(2, pad.Hit(1));
        Assert.Equal(0, pad.Hit(1));
        Assert.Equal(1, pad.Get());
        Assert.Equal(4, pad.Get());
        pad.Flush();
        Assert.Equal(0, pad.Get());
        Assert.Equal(0, pad.Hit(4));
        Assert.Equal(1, pad.Down(4));
        Assert.Equal(0, pad.Down(-1));
        Assert.Equal(0, pad.Down(256));
    }

    [Fact]
    public void HatsUseDegreesAndDirectionsHaveAOneThirdDeadZone()
    {
        var pad = new JoystickState(false);
        Assert.Equal(2, pad.Type);
        Assert.Equal(-1, pad.Hat);
        pad.SetHat(9);
        Assert.Equal(315, pad.Hat);
        Assert.Equal(0, JoystickState.Direction(1f / 3));
        Assert.Equal(1, JoystickState.Direction(.34f));
        Assert.Equal(-1, JoystickState.Direction(-.34f));
        pad.SetAxis(3, -2);
        Assert.Equal(-1, pad.Axis(3));
    }
}
