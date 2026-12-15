using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Xunit;

namespace BlitzCS.CLI.Tests;

internal static class SymlinkTestSupport
{
    private const int ErrorPrivilegeNotHeld = 1314;

    private static readonly Lazy<string?> UnavailableReason = new(() =>
    {
        if (!OperatingSystem.IsWindows()) return null;
        var root = Path.Combine(Path.GetTempPath(), "blitzcs-symlink-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var target = Path.Combine(root, "target.txt");
            File.WriteAllText(target, "");
            File.CreateSymbolicLink(Path.Combine(root, "link.txt"), target);
            return null;
        }
        catch (IOException ex) when ((ex.HResult & 0xFFFF) == ErrorPrivilegeNotHeld)
        {
            return "Creating symbolic links requires elevated privileges or Developer Mode on Windows.";
        }
        catch (UnauthorizedAccessException)
        {
            return "Creating symbolic links requires elevated privileges or Developer Mode on Windows.";
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    });

    internal static string? SkipReason => UnavailableReason.Value;

    internal static void CreateHardLink(string link, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!CreateHardLinkW(link, target, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return;
        }
        var start = new ProcessStartInfo("ln") { RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add(target);
        start.ArgumentList.Add(link);
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(5000), "Hardlink creation timed out.");
        Assert.True(process.ExitCode == 0, error);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, nint lpSecurityAttributes);
}

[AttributeUsage(AttributeTargets.Method)]
internal sealed class SymlinkFactAttribute : FactAttribute
{
    public SymlinkFactAttribute() => Skip = SymlinkTestSupport.SkipReason;
}

[AttributeUsage(AttributeTargets.Method)]
internal sealed class SymlinkTheoryAttribute : TheoryAttribute
{
    public SymlinkTheoryAttribute() => Skip = SymlinkTestSupport.SkipReason;
}
