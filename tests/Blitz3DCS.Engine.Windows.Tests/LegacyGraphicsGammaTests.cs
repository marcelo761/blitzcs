using Blitz3DCS.Engine.Windows;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

public sealed class LegacyGraphicsGammaTests : IDisposable
{
    public LegacyGraphicsGammaTests() => LegacyGraphics.ResetRenderStateForTesting();

    public void Dispose() => LegacyGraphics.ResetRenderStateForTesting();

    [Fact]
    public void GammaRampDefaultsToIdentityAndClampsSetGammaEntries()
    {
        Assert.Equal(0f, LegacyGraphics.GammaRed(0));
        Assert.Equal(128f, LegacyGraphics.GammaGreen(128));
        Assert.Equal(255f, LegacyGraphics.GammaBlue(255));
        Assert.Equal(0f, LegacyGraphics.GammaRed(-1));
        Assert.Equal(0f, LegacyGraphics.GammaBlue(256));

        LegacyGraphics.SetGamma(10, 20, 30, -5f, 140.5f, 300f);
        LegacyGraphics.SetGamma(-1, 256, 999, 50f, 50f, 50f);
        LegacyGraphics.UpdateGamma();
        LegacyGraphics.UpdateGamma(1);

        Assert.Equal(0f, LegacyGraphics.GammaRed(10));
        Assert.Equal(140.5f, LegacyGraphics.GammaGreen(20));
        Assert.Equal(255f, LegacyGraphics.GammaBlue(30));

        LegacyGraphics.ResetRenderStateForTesting();
        Assert.Equal(10f, LegacyGraphics.GammaRed(10));
        Assert.Equal(20f, LegacyGraphics.GammaGreen(20));
        Assert.Equal(30f, LegacyGraphics.GammaBlue(30));
    }
}
