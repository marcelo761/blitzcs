using Blitz3DCS.Audio;
using Xunit;

namespace Blitz3DCS.Audio.Tests;

public sealed class NativeAudioTests
{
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

            // Once the table wraps, the first channel object is handed out again for the new sound: an old handle
            // now drives, and reports, the new sound.
            var reused = NativeAudio.AdoptChannel(5000, playing.Contains);
            Assert.Equal(handles[0], reused);
            Assert.Equal(5000, NativeAudio.ChannelToken(handles[0]));

            // A channel whose sound still plays is skipped.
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

    [Theory]
    [InlineData("theme.mid")]
    [InlineData("theme.xm")]
    [InlineData("theme.flac")]
    public void Play_music_returns_zero_for_names_fmod_would_open_as_modules(string file)
    {
        NativeAudio.ResetChannelsForTesting();
        Assert.Equal(0, NativeAudio.PlayMusic(Path.Combine(Path.GetTempPath(), "blitzcs-missing-" + Guid.NewGuid() + "-" + file)));
    }

    [Fact]
    public void Play_music_streams_and_restarts_the_cached_channel_for_the_same_name()
    {
        var path = PlaybackFunctionalTests.WriteWave(new short[8000], channels: 1, sampleRate: 8000);
        var previous = Environment.GetEnvironmentVariable("SDL_AUDIO_DRIVER");
        Environment.SetEnvironmentVariable("SDL_AUDIO_DRIVER", "dummy");
        NativeAudio.ResetChannelsForTesting();
        try
        {
            var first = NativeAudio.PlayMusic(path);
            Assert.NotEqual(0, first);
            Assert.Equal(1, NativeAudio.ChannelPlaying(first));

            // StreamChannel::stop forgets the FSOUND channel, so the handle reports stopped.
            NativeAudio.StopChannel(first);
            Assert.Equal(0, NativeAudio.ChannelPlaying(first));

            // gxAudio::playFile looks the lower-cased name up and restarts the same channel object.
            var again = NativeAudio.PlayMusic(path.ToUpperInvariant() == path ? path : path.ToLowerInvariant());
            Assert.Equal(first, again);
            Assert.Equal(1, NativeAudio.ChannelPlaying(first));
            Assert.Equal(1, FSOUND.Statistics.Assets);
        }
        finally
        {
            FSOUND.Close();
            NativeAudio.ResetChannelsForTesting();
            Environment.SetEnvironmentVariable("SDL_AUDIO_DRIVER", previous);
            File.Delete(path);
        }
    }
}
