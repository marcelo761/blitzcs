namespace Blitz3DCS.Audio;

/// <summary>
/// The Blitz channel objects of gxruntime's gxAudio. <c>PlaySound</c> and <c>EmitSound</c> return a reusable
/// <c>SoundChannel</c> taken round-robin from a table of 4096 (doubled whenever every entry is playing), so a handle
/// whose sound has ended refers to a later sound once the table wraps. <c>PlayMusic</c> keeps one channel per
/// lower-cased file name and restarts it when the same file is played again.
/// </summary>
public static partial class NativeAudio
{
    private const int SoundChannelBase = 0x2000_0000;
    private const int MusicChannelBase = 0x3000_0000;
    private static readonly object ChannelGate = new();
    private static int[] _soundChannelTokens = new int[4096];
    private static bool[] _soundChannelCreated = new bool[4096];
    private static int _nextSoundChannel;
    private static readonly List<MusicChannel> MusicChannels = [];
    private static readonly Dictionary<string, int> Songs = new(StringComparer.Ordinal);
    private static long _musicSession = -1;

    private sealed class MusicChannel(int stream)
    {
        internal readonly int Stream = stream;
        internal int Token = -1;
    }

    /// <summary>Wraps a played FSOUND channel in a Blitz channel handle, as <c>allocSoundChannel</c> does.</summary>
    public static int AdoptChannel(int token) => AdoptChannel(token, static playing => FSOUND.IsPlaying(playing) != 0);

    internal static int AdoptChannel(int token, Func<int, bool> isPlaying)
    {
        if (token <= 0) return 0;
        lock (ChannelGate)
        {
            var size = _soundChannelTokens.Length;
            var chosen = -1;
            for (var k = 0; k < size; k++)
            {
                var slot = _nextSoundChannel;
                var free = !_soundChannelCreated[slot] || !isPlaying(_soundChannelTokens[slot]);
                if (++_nextSoundChannel == size) _nextSoundChannel = 0;
                if (free)
                {
                    chosen = slot;
                    break;
                }
            }
            if (chosen < 0)
            {
                _nextSoundChannel = size;
                Array.Resize(ref _soundChannelTokens, size * 2);
                Array.Resize(ref _soundChannelCreated, size * 2);
                chosen = _nextSoundChannel++;
            }
            _soundChannelCreated[chosen] = true;
            _soundChannelTokens[chosen] = token;
            return SoundChannelBase + chosen;
        }
    }

    internal static void ResetChannelsForTesting()
    {
        lock (ChannelGate)
        {
            _soundChannelTokens = new int[4096];
            _soundChannelCreated = new bool[4096];
            _nextSoundChannel = 0;
            MusicChannels.Clear();
            Songs.Clear();
            _musicSession = -1;
        }
    }

    /// <summary>The FSOUND channel a Blitz channel handle currently drives; other values pass through unchanged.</summary>
    internal static int ChannelToken(int channel)
    {
        lock (ChannelGate)
        {
            var sound = channel - SoundChannelBase;
            if (sound >= 0 && sound < _soundChannelTokens.Length && _soundChannelCreated[sound]) return _soundChannelTokens[sound];
            var music = channel - MusicChannelBase;
            if (music >= 0 && music < MusicChannels.Count && MusicChannelsAreCurrent()) return MusicChannels[music].Token;
            return channel;
        }
    }

    private static MusicChannel? Music(int channel)
    {
        lock (ChannelGate)
        {
            var music = channel - MusicChannelBase;
            return music >= 0 && music < MusicChannels.Count && MusicChannelsAreCurrent() ? MusicChannels[music] : null;
        }
    }

    // gxAudio's destructor frees every song, so a closed and reopened FSOUND session starts with none.
    private static bool MusicChannelsAreCurrent() => _musicSession == FSOUND.Runtime.Session;

    /// <summary>
    /// gxAudio::playFile: a lower-cased name containing .raw, .wav, .mp2, .mp3, .ogg, .wma or .asf opens a stream
    /// channel; any other name is an FMUSIC module, which this runtime does not play, so it returns 0 as a failed load.
    /// </summary>
    public static int PlayMusic(string file)
    {
        if (!FSOUND.Runtime.IsInitialized && FSOUND.Init(44100, 64, 0) == 0) return 0;
        var key = file.ToLowerInvariant();
        lock (ChannelGate)
        {
            if (!MusicChannelsAreCurrent())
            {
                MusicChannels.Clear();
                Songs.Clear();
                _musicSession = FSOUND.Runtime.Session;
            }
            if (Songs.TryGetValue(key, out var existing))
            {
                var channel = MusicChannels[existing - MusicChannelBase];
                FSOUND.StreamStop(channel.Stream);
                channel.Token = FSOUND.StreamPlay(-1, channel.Stream);
                return existing;
            }
            string[] streamed = [".raw", ".wav", ".mp2", ".mp3", ".ogg", ".wma", ".asf"];
            if (!streamed.Any(key.Contains)) return 0;
            var stream = FSOUND.StreamOpen(file, 0);
            if (stream <= 0) return 0;
            var music = new MusicChannel(stream) { Token = FSOUND.StreamPlay(-1, stream) };
            MusicChannels.Add(music);
            var handle = MusicChannelBase + MusicChannels.Count - 1;
            Songs[key] = handle;
            return handle;
        }
    }
}
