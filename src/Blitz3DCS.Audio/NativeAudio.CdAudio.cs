using System.Runtime.InteropServices;
using System.Text;

namespace Blitz3DCS.Audio;

/// <summary>
/// Blitz3D CD audio (bbaudio.cpp:67, gxaudio.cpp:40-67). One CD channel exists; PlayCDTrack restarts it on a track
/// with mode 1 (once), 2 (loop) or 3 (play to the end of the disc). Like the original it always reports itself as
/// playing, ignores pitch and pan, and is driven through the Windows MCI cdaudio device.
/// </summary>
public static partial class NativeAudio
{
    /// <summary>The handle of the single CD channel; FSOUND channel handles are small positive integers.</summary>
    internal const int CdChannel = 0x7ffe_cd00;
    private const string CdAlias = "blitzcs_cd";
    private static bool _cdOpen;
    private static int _cdTrack, _cdMode;
    private static Timer? _cdLoopTimer;
    private static readonly object CdGate = new();

    /// <summary>Plays a CD audio track and returns the CD channel, or 0 when no CD audio device is available.</summary>
    public static int PlayCDTrack(int track, int mode = 1)
    {
        if (!OperatingSystem.IsWindows()) return 0;
        lock (CdGate)
        {
            StopCdLocked();
            if (!_cdOpen)
            {
                if (Mci($"open cdaudio alias {CdAlias} shareable") != 0) return 0;
                _cdOpen = true;
                _ = Mci($"set {CdAlias} time format tmsf");
            }
            _cdTrack = track;
            _cdMode = mode;
            var tracks = CdTrackCount();
            // FSOUND_CD_PLAYONCE and _PLAYLOOPED play one track; _PLAYCONTINUOUS plays to the end of the disc.
            var command = mode == 3 || track >= tracks
                ? $"play {CdAlias} from {track}"
                : $"play {CdAlias} from {track} to {track + 1}";
            if (Mci(command) != 0) return CdChannel;
            if (mode == 2) _cdLoopTimer = new Timer(_ => RestartLoopedTrack(), null, 500, 500);
            return CdChannel;
        }
    }

    private static int CdTrackCount()
    {
        var text = new StringBuilder(32);
        return Mci($"status {CdAlias} number of tracks", text) == 0 && int.TryParse(text.ToString(), out var count) ? count : 0;
    }

    private static void RestartLoopedTrack()
    {
        lock (CdGate)
        {
            if (!_cdOpen || _cdMode != 2) return;
            var status = new StringBuilder(32);
            if (Mci($"status {CdAlias} mode", status) != 0 || status.ToString() != "stopped") return;
            var tracks = CdTrackCount();
            _ = Mci(_cdTrack >= tracks ? $"play {CdAlias} from {_cdTrack}" : $"play {CdAlias} from {_cdTrack} to {_cdTrack + 1}");
        }
    }

    private static void StopCdLocked()
    {
        _cdLoopTimer?.Dispose();
        _cdLoopTimer = null;
        if (_cdOpen) _ = Mci($"stop {CdAlias}");
    }

    private static void StopCd() { lock (CdGate) StopCdLocked(); }

    private static void PauseCd(bool paused)
    {
        lock (CdGate)
        {
            if (!_cdOpen) return;
            if (paused) _ = Mci($"pause {CdAlias}");
            else _ = Mci($"resume {CdAlias}");
        }
    }

    private static int Mci(string command, StringBuilder? result = null) =>
        mciSendStringW(command, result, result?.Capacity ?? 0, 0);

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int mciSendStringW(string command, StringBuilder? returnString, int returnLength, nint callback);
}
