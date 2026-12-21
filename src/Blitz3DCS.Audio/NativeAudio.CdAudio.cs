namespace Blitz3DCS.Audio;

/// <summary>
/// Blitz3D CD audio (bbaudio.cpp:67, gxaudio.cpp:40-67). One CD channel exists; PlayCDTrack restarts it on a track
/// with mode 1 (once), 2 (loop) or 3 (play to the end of the disc). Like the original it always reports itself as
/// playing, ignores pitch and pan, and delegates to Fmod375's FSOUND_CD_* layer.
/// </summary>
public static partial class NativeAudio
{
    /// <summary>The handle of the single CD channel; FSOUND channel handles are small positive integers.</summary>
    internal const int CdChannel = 0x7ffe_cd00;

    /// <summary>Plays a CD audio track and returns the CD channel, or 0 when no CD audio device is available or mode is invalid.</summary>
    public static int PlayCDTrack(int track, int mode = 1)
    {
        if (!OperatingSystem.IsWindows() || mode is < 1 or > 3 || !EnsureAudioInitialized()) return 0;
        // Blitz3D mode 3 is continuous (FSOUND_CD_PLAYCONTINUOUS = 0); modes 1 and 2 match FSOUND directly.
        Fmod375.FSOUND_CD_SetPlayMode(0, mode == 3 ? 0 : mode);
        return Fmod375.FSOUND_CD_Play(0, track) != 0 ? CdChannel : 0;
    }

    private static void StopCd() => Fmod375.FSOUND_CD_Stop(0);

    private static void PauseCd(bool paused) => Fmod375.FSOUND_CD_SetPaused(0, paused ? 1 : 0);
}
