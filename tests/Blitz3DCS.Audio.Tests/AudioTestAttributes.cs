using Xunit;

namespace Blitz3DCS.Audio.Tests;

/// <summary>Skips a test with a clear reason when no Windows default audio output endpoint exists.</summary>
public sealed class WindowsAudioOutputFactAttribute : FactAttribute
{
    public WindowsAudioOutputFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Requires Windows WASAPI audio output endpoint.";
            return;
        }
        if (!WasapiLoopbackCapture.HasDefaultOutputDevice(out var reason))
            Skip = reason;
    }
}

/// <summary>Skips a test with a clear reason when no Windows CD-ROM drive with loaded media is present.</summary>
public sealed class WindowsCdDriveFactAttribute : FactAttribute
{
    public WindowsCdDriveFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Requires Windows MCI CD-ROM device.";
            return;
        }
        if (!HasAudioCdDrive(out var reason))
            Skip = reason;
    }

    private static bool HasAudioCdDrive(out string reason)
    {
        var drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.CDRom).ToArray();
        if (drives.Length == 0)
        {
            reason = "No CD-ROM drive detected on this machine.";
            return false;
        }
        if (!drives.Any(d => d.IsReady))
        {
            reason = $"CD-ROM drive(s) present ({string.Join(", ", drives.Select(d => d.Name))}) but no disc is loaded.";
            return false;
        }
        reason = "";
        return true;
    }
}

/// <summary>Skips a test with a clear reason when BLITZ3D_HOME is not configured.</summary>
public sealed class Blitz3DHomeTheoryAttribute : TheoryAttribute
{
    public Blitz3DHomeTheoryAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Native Blitz3D oracle requires Windows.";
            return;
        }
        var home = Environment.GetEnvironmentVariable("BLITZ3D_HOME");
        if (string.IsNullOrWhiteSpace(home))
        {
            Skip = "BLITZ3D_HOME environment variable is not set.";
        }
    }
}
