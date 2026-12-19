using Blitz3DCS.Audio.Tests.Fmod375Parity;
using Xunit;

namespace Blitz3DCS.Audio.Tests;

[Collection(Fmod375Collection.Name)]
public sealed class NativeAudioTests
{
    private static string Fixture(string name) =>
        Path.Combine(AppContext.BaseDirectory, "Fmod375", "fixtures", name);

    [Fact]
    public void Native_asset_and_channel_failures_use_zero_sentinel()
    {
        Assert.Equal(0, NativeAudio.HandleOrZero(-1));
        Assert.Equal(0, NativeAudio.HandleOrZero(0));
        Assert.Equal(4097, NativeAudio.HandleOrZero(4097));
        Assert.Equal(0, NativeAudio.PlaySound(int.MaxValue));
    }

    [Fact]
    public void Sound_channels_are_reused_round_robin_like_gx_audio()
    {
        NativeAudio.ResetChannelsForTesting();
        try
        {
            var playing = new HashSet<int>();
            var handles = new List<int>();
            for (var token = 1; token <= 4096; token++) handles.Add(NativeAudio.AdoptChannel(token, playing.Contains));
            Assert.Equal(4096, handles.Distinct().Count());

            var reused = NativeAudio.AdoptChannel(5000, playing.Contains);
            Assert.Equal(handles[0], reused);
            Assert.Equal(5000, NativeAudio.ChannelToken(handles[0]));

            playing.Add(2);
            Assert.Equal(handles[2], NativeAudio.AdoptChannel(5001, playing.Contains));
        }
        finally { NativeAudio.ResetChannelsForTesting(); }
    }

    [Fact]
    public void A_full_channel_table_doubles_and_hands_out_the_new_entries_first()
    {
        NativeAudio.ResetChannelsForTesting();
        try
        {
            static bool AllPlaying(int token) => true;
            var handles = new List<int>();
            for (var token = 1; token <= 4097; token++) handles.Add(NativeAudio.AdoptChannel(token, AllPlaying));
            Assert.Equal(4097, handles.Distinct().Count());
            Assert.Equal(handles[4095] + 1, handles[4096]);
            Assert.Equal(handles[4096] + 1, NativeAudio.AdoptChannel(9000, static _ => false));
        }
        finally { NativeAudio.ResetChannelsForTesting(); }
    }

    [Fact]
    public void Channel_zero_is_ignored_and_unknown_handles_pass_through()
    {
        Assert.Equal(0, NativeAudio.ChannelPlaying(0));
        Assert.Equal(0, NativeAudio.StopChannel(0));
        Assert.Equal(12345, NativeAudio.ChannelToken(12345));
        Assert.Equal(0, NativeAudio.AdoptChannel(0));
        Assert.Equal(0, NativeAudio.AdoptChannel(-1));
    }

    [Fact]
    public void Sound_and_channel_controls_run_on_fmod375()
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        NativeAudio.ResetChannelsForTesting();
        Fmod375.FSOUND_SetOutput(Fmod375.OutputNoSound);
        try
        {
            var sound = NativeAudio.LoadSound(Fixture("tone22k-mono16.wav"));
            var sound3d = NativeAudio.Load3DSound(Fixture("tone22k-mono16.wav"));
            Assert.NotEqual(0, sound);
            Assert.NotEqual(0, sound3d);
            Assert.Equal(1, NativeAudio.LoopSound(sound));
            Assert.Equal(1, NativeAudio.SoundVolume(sound, 0.5f));
            Assert.Equal(1, NativeAudio.SoundPan(sound, -1f));
            Assert.Equal(1, NativeAudio.SoundPitch(sound, 11025));

            var channel = NativeAudio.PlaySound(sound);
            Assert.NotEqual(0, channel);
            Assert.Equal(1, NativeAudio.ChannelPlaying(channel));
            var token = NativeAudio.ChannelToken(channel);
            Assert.Equal(127, Fmod375.FSOUND_GetVolume(token));
            Assert.Equal(0, Fmod375.FSOUND_GetPan(token));
            Assert.Equal(11025, Fmod375.FSOUND_GetFrequency(token));

            Assert.Equal(1, NativeAudio.ChannelVolume(channel, 0.5f));
            Assert.Equal(127, Fmod375.FSOUND_GetVolume(token));
            Assert.Equal(1, NativeAudio.ChannelPan(channel, 1f));
            Assert.Equal(255, Fmod375.FSOUND_GetPan(token));
            Assert.Equal(1, NativeAudio.ChannelPitch(channel, 22050));
            Assert.Equal(22050, Fmod375.FSOUND_GetFrequency(token));

            Assert.Equal(1, NativeAudio.PauseChannel(channel));
            Assert.Equal(1, Fmod375.FSOUND_GetPaused(token));
            Assert.Equal(1, NativeAudio.ResumeChannel(channel));
            Assert.Equal(0, Fmod375.FSOUND_GetPaused(token));

            Assert.Equal(1, NativeAudio.StopChannel(channel));
            Assert.Equal(0, NativeAudio.ChannelPlaying(channel));
            Assert.Equal(1, NativeAudio.FreeSound(sound));
            Assert.Equal(1, NativeAudio.FreeSound(sound3d));
        }
        finally
        {
            Fmod375.FSOUND_Close();
            NativeAudio.ResetChannelsForTesting();
        }
    }

    [Theory]
    [InlineData("theme.mid")]
    [InlineData("theme.xm")]
    [InlineData("theme.flac")]
    public void Play_music_returns_zero_for_missing_files(string file)
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        NativeAudio.ResetChannelsForTesting();
        Fmod375.FSOUND_SetOutput(Fmod375.OutputNoSound);
        try
        {
            Assert.Equal(0, NativeAudio.PlayMusic(Path.Combine(Path.GetTempPath(), "blitzcs-missing-" + Guid.NewGuid() + "-" + file)));
        }
        finally
        {
            Fmod375.FSOUND_Close();
            NativeAudio.ResetChannelsForTesting();
        }
    }

    [Fact]
    public void Play_music_loads_modules_and_ignores_pitch_and_pan()
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        var path = Path.Combine(Path.GetTempPath(), "blitzcs-" + Guid.NewGuid() + ".song");
        File.Copy(Fixture("song.mod"), path, overwrite: true);
        NativeAudio.ResetChannelsForTesting();
        Fmod375.FSOUND_SetOutput(Fmod375.OutputNoSound);
        try
        {
            var channel = NativeAudio.PlayMusic(path);
            Assert.NotEqual(0, channel);
            Assert.Equal(1, NativeAudio.ChannelPlaying(channel));
            Assert.Equal(1, NativeAudio.ChannelPitch(channel, 11025));
            Assert.Equal(1, NativeAudio.ChannelPan(channel, -1f));
            Assert.Equal(1, NativeAudio.ChannelVolume(channel, 0.5f));
            Assert.Equal(1, NativeAudio.PauseChannel(channel));
            Assert.Equal(1, NativeAudio.ResumeChannel(channel));
            Assert.Equal(1, NativeAudio.StopChannel(channel));
            Assert.Equal(0, NativeAudio.ChannelPlaying(channel));
        }
        finally
        {
            Fmod375.FSOUND_Close();
            NativeAudio.ResetChannelsForTesting();
            File.Delete(path);
        }
    }

    [Fact]
    public void Play_music_returns_zero_for_a_file_that_is_neither_stream_nor_module()
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        var path = Path.Combine(Path.GetTempPath(), "blitzcs-" + Guid.NewGuid() + ".mid");
        File.WriteAllBytes(path, new byte[2000]);
        NativeAudio.ResetChannelsForTesting();
        Fmod375.FSOUND_SetOutput(Fmod375.OutputNoSound);
        try { Assert.Equal(0, NativeAudio.PlayMusic(path)); }
        finally
        {
            Fmod375.FSOUND_Close();
            NativeAudio.ResetChannelsForTesting();
            File.Delete(path);
        }
    }

    [Fact]
    public void Play_music_streams_and_restarts_the_cached_channel_for_the_same_name()
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        var path = Fixture("tone.ogg");
        NativeAudio.ResetChannelsForTesting();
        Fmod375.FSOUND_SetOutput(Fmod375.OutputNoSound);
        try
        {
            var first = NativeAudio.PlayMusic(path);
            Assert.NotEqual(0, first);
            Assert.Equal(1, NativeAudio.ChannelPlaying(first));

            NativeAudio.StopChannel(first);
            Assert.Equal(0, NativeAudio.ChannelPlaying(first));

            var again = NativeAudio.PlayMusic(path.ToUpperInvariant() == path ? path : path.ToLowerInvariant());
            Assert.Equal(first, again);
            Assert.Equal(1, NativeAudio.ChannelPlaying(first));
        }
        finally
        {
            Fmod375.FSOUND_Close();
            NativeAudio.ResetChannelsForTesting();
        }
    }
}
