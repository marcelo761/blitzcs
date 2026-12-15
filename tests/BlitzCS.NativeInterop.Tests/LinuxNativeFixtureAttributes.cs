using Xunit;

namespace BlitzCS.NativeInterop.Tests;

[AttributeUsage(AttributeTargets.Method)]
internal sealed class LinuxNativeFixtureFactAttribute : FactAttribute
{
    public LinuxNativeFixtureFactAttribute()
    {
        if (!OperatingSystem.IsLinux())
            Skip = "Native C .so integration fixture requires Linux and cc.";
    }
}

[AttributeUsage(AttributeTargets.Method)]
internal sealed class LinuxNativeFixtureTheoryAttribute : TheoryAttribute
{
    public LinuxNativeFixtureTheoryAttribute()
    {
        if (!OperatingSystem.IsLinux())
            Skip = "Native C .so integration fixture requires Linux and cc.";
    }
}
