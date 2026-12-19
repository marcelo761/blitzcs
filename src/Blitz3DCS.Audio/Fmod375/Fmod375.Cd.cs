using System.Runtime.InteropServices;
using System.Text;

namespace Blitz3DCS.Audio;

/// <summary>
/// CD audio through the Windows MCI cdaudio device, as the original drives it. drive is a drive letter, or 0 for
/// the first CD drive. Without a CD device every call fails with FMOD_ERR_CDDEVICE.
/// </summary>
public static partial class Fmod375
{
    private sealed class CdDrive
    {
        public string Alias = "";
        public int Mode;
        public int Track;
        public int Volume = 255;
        public bool Paused;
        public Timer? Loop;
    }

    private static readonly Dictionary<int, CdDrive> CdDrives = [];

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "mciSendStringW")]
    private static extern int MciSendString(string command, StringBuilder? result, int length, nint callback);

    private static int Mci(string command, StringBuilder? result = null) =>
        OperatingSystem.IsWindows() ? MciSendString(command, result, result?.Capacity ?? 0, 0) : -1;

    private static string? MciText(string command)
    {
        var text = new StringBuilder(128);
        return Mci(command, text) == 0 ? text.ToString() : null;
    }

    private static CdDrive? Cd(int drive)
    {
        if (!_initialized) { _error = ErrUninitialized; return null; }
        var letter = (char)(drive & 0xFF);
        var key = char.ToUpperInvariant(letter);
        if (CdDrives.TryGetValue(key, out var open)) { _error = ErrNone; return open; }
        var alias = $"fsoundcd{(int)key}";
        var device = key == 0 ? "cdaudio" : $"{key}: type cdaudio";
        if (Mci($"open {device} alias {alias} shareable") != 0) { _error = ErrCdDevice; return null; }
        Mci($"set {alias} time format tmsf");
        var cd = new CdDrive { Alias = alias, Mode = 1 };
        CdDrives[key] = cd;
        _error = ErrNone;
        return cd;
    }

    private static int CdTracks(CdDrive cd) => int.TryParse(MciText($"status {cd.Alias} number of tracks"), out var n) ? n : 0;

    private static int CdCall(int drive, Func<CdDrive, int> action, int failure = 0)
    {
        lock (Gate)
        {
            if (Cd(drive) is not { } cd) return failure;
            return action(cd);
        }
    }

    private static void ReleaseCdDrives()
    {
        foreach (var cd in CdDrives.Values)
        {
            cd.Loop?.Dispose();
            Mci($"close {cd.Alias}");
        }
        CdDrives.Clear();
    }

    private static int PlayTrack(CdDrive cd, int track)
    {
        var tracks = CdTracks(cd);
        if (track < 1 || track > tracks) return Fail(ErrInvalidParam);
        var command = cd.Mode == 0 || track >= tracks
            ? $"play {cd.Alias} from {track}"
            : $"play {cd.Alias} from {track} to {track + 1}";
        if (Mci(command) != 0) return Fail(ErrCdDevice);
        cd.Track = track;
        cd.Paused = false;
        cd.Loop?.Dispose();
        cd.Loop = null;
        if (cd.Mode is 2 or 3)
            cd.Loop = new Timer(_ =>
            {
                lock (Gate)
                {
                    if (cd.Paused || MciText($"status {cd.Alias} mode") != "stopped") return;
                    if (cd.Mode == 2) PlayTrack(cd, cd.Track);
                    else if (cd.Mode == 3) PlayTrack(cd, Random.Shared.Next(1, CdTracks(cd) + 1));
                }
            }, null, 500, 500);
        return Ok();
    }

    /// <summary>FSOUND_CD_PLAYCONTINUOUS 0 (to the end of the disc), _PLAYONCE 1, _PLAYLOOPED 2, _PLAYRANDOM 3.</summary>
    public static void FSOUND_CD_SetPlayMode(int drive, int mode)
    {
        lock (Gate)
        {
            if (Cd(drive) is { } cd) cd.Mode = (sbyte)mode;
        }
    }

    public static int FSOUND_CD_Play(int drive, int track) => CdCall(drive, cd => PlayTrack(cd, track));

    public static int FSOUND_CD_Stop(int drive) => CdCall(drive, cd =>
    {
        cd.Loop?.Dispose();
        cd.Loop = null;
        return Mci($"stop {cd.Alias}") == 0 ? Ok() : Fail(ErrCdDevice);
    });

    public static int FSOUND_CD_SetPaused(int drive, int paused) => CdCall(drive, cd =>
    {
        cd.Paused = (sbyte)paused != 0;
        return Mci(cd.Paused ? $"pause {cd.Alias}" : $"resume {cd.Alias}") == 0 ? Ok() : Fail(ErrCdDevice);
    });

    public static int FSOUND_CD_GetPaused(int drive) => CdCall(drive, cd => cd.Paused ? 1 : 0);

    public static int FSOUND_CD_GetTrack(int drive) => CdCall(drive, cd =>
        int.TryParse(MciText($"status {cd.Alias} current track"), out var track) ? track : 0);

    public static int FSOUND_CD_GetNumTracks(int drive) => CdCall(drive, CdTracks);

    public static int FSOUND_CD_SetVolume(int drive, int volume) => CdCall(drive, cd =>
    {
        cd.Volume = Math.Clamp(volume, 0, 255);
        Mci($"setaudio {cd.Alias} volume to {cd.Volume * 1000 / 255}");
        return Ok();
    });

    public static int FSOUND_CD_GetVolume(int drive) => CdCall(drive, cd => cd.Volume, -1);

    private static int Tmsf(string? text)
    {
        // "tt:mm:ss:ff" or "mm:ss:ff": milliseconds within the track.
        if (text is null) return 0;
        var parts = text.Split(':');
        if (parts.Length < 3) return 0;
        var m = int.Parse(parts[^3]);
        var s = int.Parse(parts[^2]);
        var f = int.Parse(parts[^1]);
        return (m * 60 + s) * 1000 + f * 1000 / 75;
    }

    public static int FSOUND_CD_GetTrackTime(int drive) => CdCall(drive, cd =>
    {
        Mci($"set {cd.Alias} time format msf");
        var ms = Tmsf(MciText($"status {cd.Alias} position"));
        var start = Tmsf(MciText($"status {cd.Alias} position track {Math.Max(cd.Track, 1)}"));
        Mci($"set {cd.Alias} time format tmsf");
        return Math.Max(ms - start, 0);
    });

    public static int FSOUND_CD_GetTrackLength(int drive, int track) => CdCall(drive, cd =>
        track < 1 || track > CdTracks(cd) ? Fail(ErrInvalidParam) : Tmsf(MciText($"status {cd.Alias} length track {track}")));

    public static int FSOUND_CD_SetTrackTime(int drive, int ms) => CdCall(drive, cd =>
    {
        var track = Math.Max(cd.Track, 1);
        var target = $"{track}:{ms / 60000}:{ms / 1000 % 60}:{ms % 1000 * 75 / 1000}";
        return Mci($"play {cd.Alias} from {target}") == 0 ? Ok() : Fail(ErrCdDevice);
    });

    public static int FSOUND_CD_OpenTray(int drive, int open) => CdCall(drive, cd =>
        Mci($"set {cd.Alias} door {((sbyte)open != 0 ? "open" : "closed")}") == 0 ? Ok() : Fail(ErrCdDevice));

    /// <summary>Undocumented export of fmod.dll 3.75: opens the tray.</summary>
    public static int FSOUND_CD_Eject(int drive) => FSOUND_CD_OpenTray(drive, 1);
}
