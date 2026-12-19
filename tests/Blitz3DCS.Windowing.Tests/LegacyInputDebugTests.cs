using Blitz3DCS.Windowing;
using Xunit;

namespace Blitz3DCS.Windowing.Tests;

public sealed class LegacyInputDebugTests
{
    [Fact]
    public void DirectInput_switch_starts_disabled_and_reports_the_last_selection()
    {
        LegacyInput.ResetDebugStateForTesting();
        Assert.Equal(0, LegacyInput.DirectInputEnabled());
        LegacyInput.EnableDirectInput(5);
        Assert.Equal(1, LegacyInput.DirectInputEnabled());
        LegacyInput.EnableDirectInput(0);
        Assert.Equal(0, LegacyInput.DirectInputEnabled());
    }
}
