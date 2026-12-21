using System.Buffers.Binary;
using System.Text;
using Blitz3DCS.Audio.Fmod;
using static Blitz3DCS.Audio.Fmod.FmodCore;

namespace Blitz3DCS.Audio;

/// <summary>A FMUSIC row, order, instrument or Zxx callback: (module, parameter).</summary>
public delegate void Fmod375MusicCallback(int module, int parameter);

/// <summary>
/// FMUSIC: MOD, S3M, XM, IT and MIDI songs played by Core's own module and MIDI players. What Core does not
/// report (song name, counts, pattern lengths, initial speed and tempo) is read from the file header.
/// </summary>
public static unsafe partial class Fmod375
{
    internal const int MusicNone = 0, MusicMod = 1, MusicS3m = 2, MusicXm = 3, MusicIt = 4, MusicMidi = 5, MusicFsb = 6;

    internal sealed class Song
    {
        public int Handle;
        public nint Sound;
        public nint Channel;
        public int Type;
        public string Name = "";
        public int Orders, Patterns, Instruments, Samples, Channels;
        public int[] OrderTable = [];
        public int[] PatternRows = [];
        public int Speed = 6, Bpm = 125, GlobalVolume = 64;
        public bool Started;
        public int MasterVolume = 256;
        public bool Paused, Looping = true, Finished;
        public int UserData;
        public int RowCallback, RowStep, OrderCallback, OrderStep, InstCallback, Instrument, ZxxCallback;
        public int LastRow = -1, LastOrder = -1;
        /// <summary>The position heard: the decoder's (order, row, pattern) once the mixer has caught up with it.</summary>
        public int Order, Row, Pattern;
        public uint MixedPcm;
        public readonly Queue<(uint Pcm, int Order, int Row, int Pattern)> Decoded = [];
        public float PanSeparation = 1;
        public Sample[] SampleObjects = [];
    }

    private static readonly HashSet<Song> PlayingSongs = [];

    private static void ReleaseSong(Song song)
    {
        StopSong(song);
        foreach (var sample in song.SampleObjects) Objects.Remove(sample.Handle);
        if (song.Sound != 0) FMOD_Sound_Release(song.Sound);
        song.Sound = 0;
        Objects.Remove(song.Handle);
    }

    private static void StopSong(Song song)
    {
        if (song.Channel != 0) FMOD_Channel_Stop(song.Channel);
        song.Channel = 0;
        PlayingSongs.Remove(song);
    }

    private static bool SongPlaying(Song song)
    {
        if (song.Channel == 0) return false;
        if (FMOD_Channel_IsPlaying(song.Channel, out var playing) == OK && playing != 0) return true;
        song.Channel = 0;
        song.Finished = true;
        PlayingSongs.Remove(song);
        return false;
    }

    /// <summary>Samples the song decodes ahead of the mixer (CREATESOUNDEXINFO.decodebuffersize).</summary>
    private static uint SongDecodeAhead => (uint)Math.Max(_blockLength, 256) * 2;

    /// <summary>
    /// Core reports order and row where its decoder is, a decode buffer ahead of the mix; 3.75 reports the row
    /// being mixed. Each poll queues the decoder's position at the PCM offset it belongs to and takes it once mixed.
    /// </summary>
    private static void TrackSongPosition(Song song)
    {
        if (FMOD_Channel_GetPosition(song.Channel, out var mixed, TimeUnitPcm) != OK) return;
        if (mixed < song.MixedPcm) song.Decoded.Clear();
        song.MixedPcm = mixed;
        FMOD_Channel_GetPosition(song.Channel, out var order, TimeUnitModOrder);
        FMOD_Channel_GetPosition(song.Channel, out var row, TimeUnitModRow);
        FMOD_Channel_GetPosition(song.Channel, out var pattern, TimeUnitModPattern);
        song.Decoded.Enqueue((mixed + SongDecodeAhead, (int)order, (int)row, (int)pattern));
        while (song.Decoded.Count > 0 && song.Decoded.Peek().Pcm <= mixed)
        {
            var heard = song.Decoded.Dequeue();
            (song.Order, song.Row, song.Pattern) = (heard.Order, heard.Row, heard.Pattern);
        }
    }

    private static void PollMusic()
    {
        foreach (var song in PlayingSongs.ToArray())
        {
            if (!SongPlaying(song)) continue;
            TrackSongPosition(song);
            var order = (uint)song.Order;
            var row = (uint)song.Row;
            if ((int)order != song.LastOrder)
            {
                song.LastOrder = (int)order;
                if (song.OrderCallback != 0 && (song.OrderStep <= 0 || order % (uint)song.OrderStep == 0)
                    && Callback<Fmod375MusicCallback>(song.OrderCallback) is { } orderCallback)
                    orderCallback(song.Handle, (int)order);
            }
            if ((int)row != song.LastRow)
            {
                song.LastRow = (int)row;
                if (song.RowCallback != 0 && (song.RowStep <= 0 || row % (uint)song.RowStep == 0)
                    && Callback<Fmod375MusicCallback>(song.RowCallback) is { } rowCallback)
                    rowCallback(song.Handle, (int)row);
            }
        }
    }

    public static int FMUSIC_LoadSong(string name) => FMUSIC_LoadSongEx(name, 0, 0, 0, [], 0);

    public static int FMUSIC_LoadSongEx(string name_or_data, int offset, int length, int mode, ReadOnlySpan<byte> samplelist, int samplelistnum)
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            if (string.IsNullOrEmpty(name_or_data)) return Fail(ErrFileNotFound);
            var flags = (uint)mode;
            byte[] file;
            if ((flags & LoadMemory) != 0)
            {
                file = Encoding.Latin1.GetBytes(name_or_data);
                if (length > 0 && length < file.Length) file = file[..length];
            }
            else if (TryReadAllBytesWithCallbacks(name_or_data, offset, length, out file, out var callbackError))
            {
                if (callbackError != ErrNone) return Fail(callbackError);
            }
            else
            {
                if (!File.Exists(name_or_data)) return Fail(ErrFileNotFound);
                try { file = File.ReadAllBytes(name_or_data); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return Fail(ErrFileBad); }
                if (offset > 0) file = offset < file.Length ? file[offset..] : [];
                if (length > 0 && length < file.Length) file = file[..length];
            }

            // The player decodes one mixer block at a time, so order and row are those of the mixed position, as in 3.75.
            var info = new CreateSoundExInfo
            {
                cbsize = sizeof(CreateSoundExInfo),
                length = (uint)file.Length,
                decodebuffersize = SongDecodeAhead,
            };
            int result;
            nint sound;
            fixed (byte* bytes = file)
                result = FMOD_System_CreateSound(_system, bytes, OpenMemory | CreateStream | FmodCore.Mode2D | FmodCore.LoopNormal | AccurateTime, &info, out sound);
            if (result != OK) return Fail(FileError(result));
            FMOD_Sound_GetFormat(sound, out var type, out _, out _, out _);
            var songType = type switch
            {
                SoundType.Mod => MusicMod,
                SoundType.S3m => MusicS3m,
                SoundType.Xm => MusicXm,
                SoundType.It => MusicIt,
                SoundType.Midi => MusicMidi,
                SoundType.Fsb => MusicFsb,
                _ => MusicNone,
            };
            // The original plays MIDI through DirectMusic, which the no-sound outputs do not open (measured).
            if (songType == MusicNone || (songType == MusicMidi && NoSoundOutput))
            {
                FMOD_Sound_Release(sound);
                return Fail(ErrFileFormat);
            }
            var song = new Song { Sound = sound, Type = songType };
            ReadHeader(song, file);
            song.Handle = NewHandle(song);
            song.SampleObjects = new Sample[song.Samples];
            for (var i = 0; i < song.Samples; i++)
            {
                song.SampleObjects[i] = new Sample { Song = song, DefFreq = 8363, Name = "" };
                song.SampleObjects[i].Handle = NewHandle(song.SampleObjects[i]);
            }
            if (song.Type == MusicMod) ReadModSamples(song, file);
            _error = ErrNone;
            return song.Handle;
        }
    }

    private static string Latin(ReadOnlySpan<byte> bytes)
    {
        var end = bytes.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? bytes : bytes[..end]).TrimEnd();
    }

    private static void ReadHeader(Song song, ReadOnlySpan<byte> file)
    {
        try
        {
            switch (song.Type)
            {
                case MusicMod: ReadMod(song, file); break;
                case MusicS3m: ReadS3m(song, file); break;
                case MusicXm: ReadXm(song, file); break;
                case MusicIt: ReadIt(song, file); break;
                default:
                    FMOD_Sound_GetMusicNumChannels(song.Sound, out song.Channels);
                    FMOD_Sound_GetLength(song.Sound, out var orders, TimeUnitModOrder);
                    song.Orders = (int)orders;
                    break;
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            // A truncated header leaves the counts read so far; Core already accepted the file.
        }
    }

    private static void ReadMod(Song song, ReadOnlySpan<byte> file)
    {
        song.Name = Latin(file[..20]);
        song.Samples = 31;
        song.Orders = file[950];
        song.OrderTable = file.Slice(952, 128).ToArray().Select(b => (int)b).ToArray();
        song.Patterns = song.OrderTable.Take(Math.Max(song.Orders, 1)).Max() + 1;
        var tag = Encoding.ASCII.GetString(file.Slice(1080, 4));
        song.Channels = tag switch
        {
            "M.K." or "M!K!" or "FLT4" or "4CHN" => 4,
            "FLT8" => 8,
            _ when tag.EndsWith("CHN", StringComparison.Ordinal) && char.IsDigit(tag[0]) => tag[0] - '0',
            _ when tag.EndsWith("CH", StringComparison.Ordinal) && int.TryParse(tag[..2], out var n) => n,
            _ => 4,
        };
        song.PatternRows = Enumerable.Repeat(64, song.Patterns).ToArray();
        song.GlobalVolume = 64;
    }

    private static void ReadModSamples(Song song, ReadOnlySpan<byte> file)
    {
        for (var i = 0; i < 31 && 20 + i * 30 + 30 <= file.Length; i++)
        {
            var header = file.Slice(20 + i * 30, 30);
            var sample = song.SampleObjects[i];
            sample.Name = Latin(header[..22]);
            sample.Length = BinaryPrimitives.ReadUInt16BigEndian(header[22..]) * 2;
            sample.DefVol = Math.Min((int)header[25], 64) * 255 / 64;
            sample.LoopStart = BinaryPrimitives.ReadUInt16BigEndian(header[26..]) * 2;
            sample.LoopEnd = sample.LoopStart + BinaryPrimitives.ReadUInt16BigEndian(header[28..]) * 2;
            sample.Bits = 8;
            sample.Mode = Bits8 | Mono | Signed | (sample.LoopEnd - sample.LoopStart > 2 ? LoopNormal : LoopOff);
        }
    }

    private static void ReadS3m(Song song, ReadOnlySpan<byte> file)
    {
        song.Name = Latin(file[..28]);
        var orders = BinaryPrimitives.ReadUInt16LittleEndian(file[0x20..]);
        song.Instruments = BinaryPrimitives.ReadUInt16LittleEndian(file[0x22..]);
        song.Samples = song.Instruments;
        song.Patterns = BinaryPrimitives.ReadUInt16LittleEndian(file[0x24..]);
        song.GlobalVolume = file[0x30];
        song.Speed = file[0x31] == 0 ? 6 : file[0x31];
        song.Bpm = file[0x32] < 33 ? 125 : file[0x32];
        song.Channels = 0;
        for (var c = 0; c < 32; c++)
            if (file[0x40 + c] < 16) song.Channels++;
        song.OrderTable = file.Slice(0x60, orders).ToArray().Where(o => o < 254).Select(o => (int)o).ToArray();
        song.Orders = song.OrderTable.Length;
        song.PatternRows = Enumerable.Repeat(64, song.Patterns).ToArray();
    }

    private static void ReadXm(Song song, ReadOnlySpan<byte> file)
    {
        song.Name = Latin(file.Slice(17, 20));
        var headerSize = BinaryPrimitives.ReadInt32LittleEndian(file[60..]);
        song.Orders = BinaryPrimitives.ReadUInt16LittleEndian(file[64..]);
        song.Channels = BinaryPrimitives.ReadUInt16LittleEndian(file[68..]);
        song.Patterns = BinaryPrimitives.ReadUInt16LittleEndian(file[70..]);
        song.Instruments = BinaryPrimitives.ReadUInt16LittleEndian(file[72..]);
        song.Speed = BinaryPrimitives.ReadUInt16LittleEndian(file[76..]);
        song.Bpm = BinaryPrimitives.ReadUInt16LittleEndian(file[78..]);
        song.OrderTable = file.Slice(80, Math.Min(song.Orders, 256)).ToArray().Select(b => (int)b).ToArray();
        var at = 60 + headerSize;
        song.PatternRows = new int[song.Patterns];
        for (var p = 0; p < song.Patterns; p++)
        {
            var length = BinaryPrimitives.ReadInt32LittleEndian(file[at..]);
            song.PatternRows[p] = BinaryPrimitives.ReadUInt16LittleEndian(file[(at + 5)..]);
            at += length + BinaryPrimitives.ReadUInt16LittleEndian(file[(at + 7)..]);
        }
        for (var i = 0; i < song.Instruments; i++)
        {
            var size = BinaryPrimitives.ReadInt32LittleEndian(file[at..]);
            var count = BinaryPrimitives.ReadUInt16LittleEndian(file[(at + 27)..]);
            song.Samples += count;
            var next = at + size;
            if (count > 0)
            {
                var sampleHeader = BinaryPrimitives.ReadInt32LittleEndian(file[(at + 29)..]);
                var data = 0;
                for (var s = 0; s < count; s++) data += BinaryPrimitives.ReadInt32LittleEndian(file[(next + s * sampleHeader)..]);
                next += count * sampleHeader + data;
            }
            at = next;
        }
        song.GlobalVolume = 64;
    }

    private static void ReadIt(Song song, ReadOnlySpan<byte> file)
    {
        song.Name = Latin(file.Slice(4, 26));
        var orders = BinaryPrimitives.ReadUInt16LittleEndian(file[0x20..]);
        var instruments = BinaryPrimitives.ReadUInt16LittleEndian(file[0x22..]);
        song.Samples = BinaryPrimitives.ReadUInt16LittleEndian(file[0x24..]);
        song.Patterns = BinaryPrimitives.ReadUInt16LittleEndian(file[0x26..]);
        var flags = BinaryPrimitives.ReadUInt16LittleEndian(file[0x2C..]);
        song.Instruments = (flags & 4) != 0 ? instruments : 0;
        song.GlobalVolume = file[0x30];
        song.Speed = file[0x32] == 0 ? 6 : file[0x32];
        song.Bpm = file[0x33] < 32 ? 125 : file[0x33];
        song.Channels = 64;
        song.OrderTable = file.Slice(0xC0, orders).ToArray().Where(o => o < 254).Select(o => (int)o).ToArray();
        song.Orders = song.OrderTable.Length;
        song.PatternRows = new int[song.Patterns];
        var table = 0xC0 + orders + instruments * 4 + song.Samples * 4;
        for (var p = 0; p < song.Patterns; p++)
        {
            var offset = BinaryPrimitives.ReadInt32LittleEndian(file[(table + p * 4)..]);
            song.PatternRows[p] = offset == 0 ? 64 : BinaryPrimitives.ReadUInt16LittleEndian(file[(offset + 2)..]);
        }
    }

    private static Song? SongArgument(int handle)
    {
        var song = Get<Song>(handle);
        _error = song is null ? ErrInvalidParam : ErrNone;
        return song;
    }

    private static int SongCall(int handle, Func<Song, int> action, int failure = 0)
    {
        lock (Gate)
        {
            if (!_initialized) { _error = ErrUninitialized; return failure; }
            return SongArgument(handle) is { } song ? action(song) : failure;
        }
    }

    public static int FMUSIC_FreeSong(int mod) => SongCall(mod, song =>
    {
        ReleaseSong(song);
        return 1;
    });

    public static int FMUSIC_PlaySong(int mod) => SongCall(mod, song =>
    {
        StopSong(song);
        if (FMOD_System_PlaySound(_system, song.Sound, _musicGroup, 1, out var channel) != OK) return Fail(ErrPlay);
        song.Channel = channel;
        song.Started = true;
        song.Finished = false;
        song.Paused = false;
        song.LastOrder = song.LastRow = -1;
        song.Decoded.Clear();
        (song.Order, song.Row, song.Pattern, song.MixedPcm) = (0, 0, song.OrderTable.Length > 0 ? song.OrderTable[0] : 0, 0);
        FMOD_Channel_SetVolume(channel, song.MasterVolume / 256f);
        FMOD_Channel_SetLoopCount(channel, song.Looping ? -1 : 0);
        FMOD_Channel_SetMode(channel, song.Looping ? FmodCore.LoopNormal : FmodCore.LoopOff);
        FMOD_Channel_SetPaused(channel, 0);
        PlayingSongs.Add(song);
        return 1;
    });

    public static int FMUSIC_StopSong(int mod) => SongCall(mod, song =>
    {
        if (song.Channel != 0) song.Finished = true;
        StopSong(song);
        return 1;
    });

    public static void FMUSIC_StopAllSongs()
    {
        lock (Gate)
        {
            foreach (var song in PlayingSongs.ToArray())
            {
                song.Finished = true;
                StopSong(song);
            }
            _error = ErrNone;
        }
    }

    public static int FMUSIC_IsPlaying(int mod) => SongCall(mod, song => SongPlaying(song) ? 1 : 0);

    public static int FMUSIC_IsFinished(int mod) => SongCall(mod, song =>
    {
        SongPlaying(song);
        return song.Finished ? 1 : 0;
    });

    public static int FMUSIC_SetPaused(int mod, int pause) => SongCall(mod, song =>
    {
        song.Paused = (sbyte)pause != 0;
        if (song.Channel != 0) FMOD_Channel_SetPaused(song.Channel, song.Paused ? 1 : 0);
        return 1;
    });

    public static int FMUSIC_GetPaused(int mod) => SongCall(mod, song => song.Paused ? 1 : 0);

    public static int FMUSIC_SetMasterVolume(int mod, int volume) => SongCall(mod, song =>
    {
        song.MasterVolume = Math.Clamp(volume, 0, 256);
        if (song.Channel != 0) FMOD_Channel_SetVolume(song.Channel, song.MasterVolume / 256f);
        return 1;
    });

    public static int FMUSIC_GetMasterVolume(int mod) => SongCall(mod, song => song.MasterVolume, -1);

    public static int FMUSIC_SetMasterSpeed(int mode, float speed) => SongCall(mode, song =>
    {
        FMOD_Sound_SetMusicSpeed(song.Sound, Math.Clamp(speed, 0.01f, 100f));
        return 1;
    });

    public static int FMUSIC_SetPanSeperation(int mod, float pansep) => SongCall(mod, song =>
    {
        song.PanSeparation = Math.Clamp(pansep, 0, 1);
        return 1;
    });

    public static int FMUSIC_SetLooping(int mod, int looping) => SongCall(mod, song =>
    {
        song.Looping = (sbyte)looping != 0;
        if (song.Channel != 0)
        {
            FMOD_Channel_SetMode(song.Channel, song.Looping ? FmodCore.LoopNormal : FmodCore.LoopOff);
            FMOD_Channel_SetLoopCount(song.Channel, song.Looping ? -1 : 0);
        }
        return 1;
    });

    public static int FMUSIC_SetOrder(int mod, int order) => SongCall(mod, song =>
    {
        if (song.Channel != 0 && order >= 0 && order < song.Orders)
            FMOD_Channel_SetPosition(song.Channel, (uint)order, TimeUnitModOrder);
        return 1;
    });

    public static int FMUSIC_OptimizeChannels(int mod, int maxchannels, int minvolume) => SongCall(mod, _ => 1);

    /// <summary>Unsupported by the original's software mixer: it returns FALSE with FMOD_ERR_UNINITIALIZED (measured).</summary>
    public static int FMUSIC_SetReverb(int reverb) => Fail(ErrUninitialized);

    public static int FMUSIC_SetSample(int mod, int sampno, int sptr) => SongCall(mod, song =>
        sampno >= 0 && sampno < song.Samples && Get<Sample>(sptr) is not null ? 1 : Fail(ErrInvalidParam));

    public static int FMUSIC_SetUserData(int mod, int userdata) => SongCall(mod, song =>
    {
        song.UserData = userdata;
        return 1;
    });

    public static int FMUSIC_GetUserData(int mod) => SongCall(mod, song => song.UserData);

    public static int FMUSIC_SetRowCallback(int mod, int callback, int rowstep) => SongCall(mod, song =>
    {
        song.RowCallback = callback;
        song.RowStep = rowstep;
        return 1;
    });

    public static int FMUSIC_SetOrderCallback(int mod, int callback, int orderstep) => SongCall(mod, song =>
    {
        song.OrderCallback = callback;
        song.OrderStep = orderstep;
        return 1;
    });

    public static int FMUSIC_SetInstCallback(int mod, int callback, int instrument) => SongCall(mod, song =>
    {
        song.InstCallback = callback;
        song.Instrument = instrument;
        return 1;
    });

    public static int FMUSIC_SetZxxCallback(int mod, int callback) => SongCall(mod, song =>
    {
        song.ZxxCallback = callback;
        return 1;
    });

    public static string? FMUSIC_GetName(int mod)
    {
        lock (Gate)
        {
            if (!_initialized) { _error = ErrUninitialized; return null; }
            return SongArgument(mod)?.Name;
        }
    }

    /// <summary>The song's type; FMUSIC_TYPE_NONE without an error for anything that is not a song (measured).</summary>
    public static int FMUSIC_GetType(int mod)
    {
        lock (Gate)
        {
            _error = ErrNone;
            return Get<Song>(mod)?.Type ?? MusicNone;
        }
    }
    public static int FMUSIC_GetNumOrders(int mod) => SongCall(mod, song => song.Orders);
    /// <summary>An invalid module answers 0 and clears the error (measured), unlike the other counts.</summary>
    public static int FMUSIC_GetNumPatterns(int mod)
    {
        lock (Gate)
        {
            if (!_initialized) { _error = ErrUninitialized; return 0; }
            var song = Get<Song>(mod);
            _error = ErrNone;
            return song?.Patterns ?? 0;
        }
    }
    public static int FMUSIC_GetNumInstruments(int mod) => SongCall(mod, song => song.Instruments);
    public static int FMUSIC_GetNumSamples(int mod) => SongCall(mod, song => song.Samples);
    public static int FMUSIC_GetNumChannels(int mod) => SongCall(mod, song => song.Channels);
    public static int FMUSIC_GetOpenState(int mod) => SongCall(mod, _ => 0, -1);

    public static int FMUSIC_GetPatternLength(int mod, int orderno) => SongCall(mod, song =>
    {
        var pattern = orderno >= 0 && orderno < song.OrderTable.Length ? song.OrderTable[orderno] : 0;
        return pattern < song.PatternRows.Length ? song.PatternRows[pattern] : 64;
    });

    /// <summary>Speed and tempo read 0 until the song first plays, as in the original.</summary>
    public static int FMUSIC_GetSpeed(int mod) => SongCall(mod, song => song.Started ? song.Speed : 0, -1);

    public static int FMUSIC_GetBPM(int mod) => SongCall(mod, song => song.Started ? song.Bpm : 0, -1);

    public static int FMUSIC_GetGlobalVolume(int mod) => SongCall(mod, song =>
        song.Started || song.Type != MusicMod ? song.GlobalVolume : 0, -1);

    /// <summary>The last position mixed; a stopped song keeps reporting where it stopped (measured).</summary>
    public static int FMUSIC_GetOrder(int mod) => SongCall(mod, song => song.Order, -1);
    public static int FMUSIC_GetPattern(int mod) => SongCall(mod, song => song.Pattern, -1);
    public static int FMUSIC_GetRow(int mod) => SongCall(mod, song => song.Row, -1);

    /// <summary>
    /// Milliseconds heard: the mixed position less the four mixer blocks 3.75 keeps between the player and the
    /// output (measured under FSOUND_OUTPUT_NOSOUND_NONREALTIME: 10 blocks of 1024 at 44.1 kHz report 139 ms).
    /// </summary>
    public static int FMUSIC_GetTime(int mod) => SongCall(mod, song =>
    {
        if (!SongPlaying(song) || FMOD_Channel_GetPosition(song.Channel, out var pcm, TimeUnitPcm) != OK) return 0;
        FMOD_Sound_GetDefaults(song.Sound, out var frequency, out _);
        double rate = frequency > 0 ? frequency : _outputRate;
        var heard = pcm - 4.0 * _blockLength * rate / _outputRate;
        return heard <= 0 ? 0 : (int)(heard * 1000 / rate);
    }, -1);

    /// <summary>Core plays modules on its own voices, so a module channel has no FSOUND channel: -1, as before playback.</summary>
    public static int FMUSIC_GetRealChannel(int mod, int modchannel) => SongCall(mod, song =>
        modchannel >= 0 && modchannel < song.Channels ? -1 : FailWith(ErrInvalidParam, -1), -1);

    private static int FailWith(int code, int value)
    {
        _error = code;
        return value;
    }

    public static int FMUSIC_GetSample(int mod, int sampno) => SongCall(mod, song =>
        sampno >= 0 && sampno < song.SampleObjects.Length ? song.SampleObjects[sampno].Handle : Fail(ErrInvalidParam));
}
