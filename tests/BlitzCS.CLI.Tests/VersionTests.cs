using System.Reflection;
using System.Text.RegularExpressions;
using BlitzCS.CLI;
using Xunit;

namespace BlitzCS.CLI.Tests;

public sealed class VersionTests
{
    [Fact]
    public void VersionFlagPrintsProductVersionAndExitsZero()
    {
        var output = new StringWriter();
        var errors = new StringWriter();

        var exitCode = CliApplication.Run(["--version"], output, errors);

        Assert.Equal(0, exitCode);
        Assert.Equal("", errors.ToString());
        var reported = output.ToString().Trim();
        Assert.Matches(new Regex(@"^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$"), reported);

        var informational = typeof(CliApplication).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        Assert.False(string.IsNullOrWhiteSpace(informational));
        var expected = informational!.Split('+', 2)[0];
        Assert.Equal(expected, reported);
    }

    [Fact]
    public void VersionFlagWithExtraArgumentPrintsUsageAndExitsTwo()
    {
        var output = new StringWriter();
        var errors = new StringWriter();

        var exitCode = CliApplication.Run(["--version", "extra.bb"], output, errors);

        Assert.Equal(2, exitCode);
        Assert.Equal("", output.ToString());
        Assert.Contains("blitzcs --version", errors.ToString());
    }

    [Fact]
    public void UsageListsVersionFlag()
    {
        var errors = new StringWriter();
        Assert.Equal(2, CliApplication.Run([], new StringWriter(), errors));
        Assert.Contains("blitzcs --version", errors.ToString());
    }
}
