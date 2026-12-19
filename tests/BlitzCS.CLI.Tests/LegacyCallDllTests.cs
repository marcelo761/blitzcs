using BlitzCS.LegacyRuntime;
using Xunit;

namespace BlitzCS.CLI.Tests;

/// <summary>CallDLL loads a library and export once and returns 0 when either is missing (gxruntime.cpp:1200).</summary>
public sealed class LegacyCallDllTests
{
    [Fact]
    public void Missing_library_or_export_returns_zero()
    {
        Assert.Equal(0, LegacyBanks.CallDLL("blitzcs-missing-library.dll", "Anything"));
        if (OperatingSystem.IsWindows())
            Assert.Equal(0, LegacyBanks.CallDLL("kernel32.dll", "BlitzCSMissingExport"));
    }

    [Fact]
    public void Calls_the_export_with_null_banks_and_zero_sizes()
    {
        if (!OperatingSystem.IsWindows()) return;
        // kernel32!MulDiv(0, 0, 0) divides by zero and returns -1: the null in-bank pointer, its zero size and the
        // null out-bank pointer arrive as the first three integer arguments.
        Assert.Equal(-1, LegacyBanks.CallDLL("kernel32.dll", "MulDiv"));
    }

    [Fact]
    public void Lends_the_bank_bytes_and_size_to_the_export()
    {
        if (!OperatingSystem.IsWindows()) return;
        var bank = LegacyBanks.CreateBank(16);
        try
        {
            foreach (var (offset, value) in new[] { (0, (int)'B'), (1, (int)'l'), (2, (int)'i'), (3, 0) })
                LegacyBanks.PokeByte(bank, offset, value);
            // kernel32!lstrlenA(const char*) reads the bank through the pointer CallDLL passes as its first argument.
            Assert.Equal(3, LegacyBanks.CallDLL("kernel32.dll", "lstrlenA", bank));
        }
        finally { LegacyBanks.FreeBank(bank); }
    }
}
