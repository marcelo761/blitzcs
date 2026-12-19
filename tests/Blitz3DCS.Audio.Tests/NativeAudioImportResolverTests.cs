using Xunit;

namespace Blitz3DCS.Audio.Tests;

public sealed class NativeAudioImportResolverTests
{
    [Fact]
    public void Windows_imports_resolve_to_fmodcore_dll()
    {
        Assert.Equal("fmodcore.dll", NativeAudioImportResolver.WindowsFileName("fmodcore"));
    }

    [Theory]
    [InlineData("unrelated-native.dll")]
    [InlineData("libsndfile.so.1")]
    [InlineData("libSDL3.so.0")]
    public void Non_fmod_imports_are_left_to_the_platform_loader(string importName)
    {
        Assert.Null(NativeAudioImportResolver.WindowsFileName(importName));
    }
}
