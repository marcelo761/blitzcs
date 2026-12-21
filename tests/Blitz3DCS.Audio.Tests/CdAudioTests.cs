using Blitz3DCS.Audio.Tests.Fmod375Parity;
using Xunit;

namespace Blitz3DCS.Audio.Tests;

[Collection(Fmod375Collection.Name)]
public sealed class CdAudioTests
{
    private const int ErrCdDevice = 19;

    [Fact]
    public void Play_cd_track_rejects_invalid_modes_without_touching_device()
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        Fmod375.FSOUND_SetOutput(Fmod375.OutputNoSound);
        try
        {
            Assert.Equal(1, Fmod375.FSOUND_Init(44100, 16, 0));
            var error = Fmod375.FSOUND_GetError();
            Assert.Equal(0, NativeAudio.PlayCDTrack(1, 0));
            Assert.Equal(0, NativeAudio.PlayCDTrack(1, -1));
            Assert.Equal(0, NativeAudio.PlayCDTrack(1, 4));
            Assert.Equal(0, NativeAudio.PlayCDTrack(1, 99));
            Assert.Equal(error, Fmod375.FSOUND_GetError());
            Assert.Equal(0, Fmod375.CdDriveCountForTesting);
        }
        finally
        {
            Fmod375.FSOUND_Close();
        }
    }

    [Fact]
    public void Cd_audio_without_drive_returns_zero_and_sets_cd_device_error()
    {
        if (!OperatingSystem.IsWindows() || !ParityTests.FmodCoreAvailable()) return;
        var hasReadyDrive = DriveInfo.GetDrives().Any(d => d.DriveType == DriveType.CDRom && d.IsReady);
        if (hasReadyDrive) return;

        Fmod375.FSOUND_SetOutput(Fmod375.OutputNoSound);
        try
        {
            Assert.Equal(0, NativeAudio.PlayCDTrack(1, 1));
            Assert.Equal(ErrCdDevice, Fmod375.FSOUND_GetError());
            Assert.Equal(0, NativeAudio.PlayCDTrack(1, 2));
            Assert.Equal(ErrCdDevice, Fmod375.FSOUND_GetError());
            Assert.Equal(0, NativeAudio.PlayCDTrack(1, 3));
            Assert.Equal(ErrCdDevice, Fmod375.FSOUND_GetError());

            Assert.Equal(0, Fmod375.FSOUND_CD_GetNumTracks(0));
            Assert.Equal(ErrCdDevice, Fmod375.FSOUND_GetError());
            Assert.Equal(0, Fmod375.FSOUND_CD_GetTrack(0));
            Assert.Equal(ErrCdDevice, Fmod375.FSOUND_GetError());
            Assert.Equal(0, Fmod375.FSOUND_CD_GetPaused(0));
            Assert.Equal(ErrCdDevice, Fmod375.FSOUND_GetError());
            Assert.Equal(-1, Fmod375.FSOUND_CD_GetVolume(0));
            Assert.Equal(ErrCdDevice, Fmod375.FSOUND_GetError());
            Assert.Equal(0, Fmod375.FSOUND_CD_Stop(0));
            Assert.Equal(ErrCdDevice, Fmod375.FSOUND_GetError());
            Assert.Equal(0, Fmod375.FSOUND_CD_SetPaused(0, 1));
            Assert.Equal(ErrCdDevice, Fmod375.FSOUND_GetError());
            Assert.Equal(0, Fmod375.FSOUND_CD_GetTrackTime(0));
            Assert.Equal(ErrCdDevice, Fmod375.FSOUND_GetError());
            Assert.Equal(0, Fmod375.FSOUND_CD_GetTrackLength(0, 1));
            Assert.Equal(ErrCdDevice, Fmod375.FSOUND_GetError());
            Assert.Equal(0, Fmod375.FSOUND_CD_SetTrackTime(0, 1000));
            Assert.Equal(ErrCdDevice, Fmod375.FSOUND_GetError());

            // Classic Blitz3D semantics: channel 0 reports not playing; the CD channel handle always reports playing.
            Assert.Equal(0, NativeAudio.ChannelPlaying(0));
            Assert.Equal(1, NativeAudio.ChannelPlaying(NativeAudio.CdChannel));
            Assert.Equal(1, NativeAudio.ChannelPan(NativeAudio.CdChannel, -1f));
            Assert.Equal(1, NativeAudio.ChannelPitch(NativeAudio.CdChannel, 22050));
            Assert.Equal(1, NativeAudio.PauseChannel(NativeAudio.CdChannel));
            Assert.Equal(1, NativeAudio.ResumeChannel(NativeAudio.CdChannel));
            Assert.Equal(1, NativeAudio.StopChannel(NativeAudio.CdChannel));
            Assert.Equal(0, Fmod375.CdDriveCountForTesting);
        }
        finally
        {
            Fmod375.FSOUND_Close();
            Assert.Equal(0, Fmod375.CdDriveCountForTesting);
        }
    }

    [WindowsCdDriveFact]
    public async Task Play_cd_track_finishes_repeats_or_advances_on_physical_drive()
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        Fmod375.FSOUND_SetOutput(Fmod375.OutputDSound);
        try
        {
            Assert.Equal(1, Fmod375.FSOUND_Init(44100, 16, 0));
            var tracks = Fmod375.FSOUND_CD_GetNumTracks(0);
            Assert.True(tracks == 2, $"Insert the CD-DA test disc with two audio tracks in the default drive. Tracks={tracks}, error={Fmod375.FSOUND_GetError()}.");
            var firstLength = Fmod375.FSOUND_CD_GetTrackLength(0, 1);
            Assert.InRange(firstLength, 1000, 10_000);
            var secondLength = Fmod375.FSOUND_CD_GetTrackLength(0, 2);
            Assert.InRange(secondLength, 1000, 10_000);
            var boundaryTimeout = TimeSpan.FromMilliseconds(firstLength + 3000);

            var channel = await StartTrack(1);
            await WaitFor(() => Fmod375.ReadCdPlaybackModeForTesting() == "stopped",
                boundaryTimeout, "Mode 1 did not stop at the end of track 1.");
            Assert.Equal(1, NativeAudio.ChannelPlaying(channel));

            Assert.Equal(channel, await StartTrack(3));
            await WaitFor(() => Fmod375.FSOUND_CD_GetTrack(0) == 2 &&
                Fmod375.ReadCdPlaybackModeForTesting() == "playing", boundaryTimeout, "Mode 3 did not continue to track 2.");
            await WaitFor(() => Fmod375.ReadCdPlaybackModeForTesting() == "stopped", TimeSpan.FromMilliseconds(secondLength + 3000),
                "Mode 3 did not stop at the end of the disc.");
            Assert.Equal(1, NativeAudio.StopChannel(channel));
            Assert.Equal("stopped", Fmod375.ReadCdPlaybackModeForTesting());

            Assert.Equal(channel, await StartTrack(2));
            await WaitFor(() => Fmod375.FSOUND_CD_GetTrackTime(0) >= firstLength - 500,
                boundaryTimeout, "Mode 2 did not reach the end of track 1.");
            await WaitFor(() => Fmod375.FSOUND_CD_GetTrack(0) == 1 &&
                Fmod375.ReadCdPlaybackModeForTesting() == "playing" &&
                Fmod375.FSOUND_CD_GetTrackTime(0) < 500, TimeSpan.FromSeconds(4), "Mode 2 did not restart track 1.");
            Assert.Equal(1, NativeAudio.StopChannel(channel));
            await Task.Delay(750);
            Assert.Equal("stopped", Fmod375.ReadCdPlaybackModeForTesting());
            Assert.Equal(1, NativeAudio.ChannelPlaying(channel));

            // Close with the repeat timer still armed.
            Assert.Equal(channel, await StartTrack(2));
            Assert.Equal(1, Fmod375.CdDriveCountForTesting);
        }
        finally
        {
            Fmod375.FSOUND_Close();
            Assert.Equal(0, Fmod375.CdDriveCountForTesting);
        }

        static async Task<int> StartTrack(int mode)
        {
            var channel = NativeAudio.PlayCDTrack(1, mode);
            Assert.Equal(NativeAudio.CdChannel, channel);
            Assert.Equal(1, NativeAudio.ChannelPlaying(channel));
            await WaitFor(() => Fmod375.ReadCdPlaybackModeForTesting() == "playing" &&
                Fmod375.FSOUND_CD_GetTrackTime(0) > 0, TimeSpan.FromSeconds(3), $"MCI track clock did not advance in mode {mode}.");
            return channel;
        }

        static async Task WaitFor(Func<bool> condition, TimeSpan timeout, string diagnostic)
        {
            using var clock = new CancellationTokenSource(timeout);
            while (!condition())
            {
                try { await Task.Delay(50, clock.Token); }
                catch (OperationCanceledException) { Assert.Fail(diagnostic); }
            }
        }
    }
}
