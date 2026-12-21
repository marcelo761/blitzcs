using System.Runtime.InteropServices;
using System.Text;
using Blitz3DCS.Audio.Fmod;
using static Blitz3DCS.Audio.Fmod.FmodCore;

namespace Blitz3DCS.Audio;

/// <summary>Called for FSOUND_Stream_Create data (fill <paramref name="buffer"/>), end and sync callbacks.</summary>
public delegate int Fmod375StreamCallback(int stream, Span<byte> buffer, int length, int userdata);

/// <summary>Called for each Shoutcast/Icecast metadata pair of a net stream.</summary>
public delegate int Fmod375MetadataCallback(string name, string value, int userdata);

public static unsafe partial class Fmod375
{
    internal sealed class Stream
    {
        public int Handle;
        public nint Sound;
        public nint Playing;
        public uint Mode;
        public Sample Sample = null!;
        public Song? Song;
        public int LengthBytes;
        public int LengthMs;
        public int Length;
        public int BytesPerFrame = 2;
        /// <summary>Half of the double buffer, in samples: what 3.75 reads from the file at a time.</summary>
        public int Half = 1024;
        /// <summary>Where playback starts (open, seek, or 0 again after a stop), in samples and in ms.</summary>
        public int Base, BaseMs;
        /// <summary>Samples mixed since Base.</summary>
        public long Played;
        public bool RestartOnPlay, Ended;
        public Channel? Channel;
        public readonly List<SyncPoint> SyncPoints = [];
        public int EndCallback, EndUserData, SyncCallback, SyncUserData, MetadataCallback, MetadataUserData, NetDataCallback;
        public int ReadCallback, ReadUserData;
        public int LastPcm;
        public int SubStream;
        public int Pcm;
        public bool IsCompressedFile;
        public FileTrackingState? FileTracker;
        public GCHandle Self;
    }

    internal sealed class SyncPoint
    {
        public int Handle;
        public Stream Stream = null!;
        public int Offset;
        public string Name = "";
    }

    private static readonly HashSet<SoundType> StreamTypes =
        [SoundType.Wav, SoundType.Aiff, SoundType.Mpeg, SoundType.OggVorbis, SoundType.Raw, SoundType.Fsb, SoundType.Asf, SoundType.Playlist];

    private static int _streamBufferMs = 400;
    private static int _netBufferSize = 64000, _netPrebuffer = 95, _netRebuffer = 95;

    private static void ReleaseStream(Stream stream)
    {
        if (stream.Channel is { } channel && channel.Stream == stream) StopChannel(channel);
        foreach (var point in stream.SyncPoints) Objects.Remove(point.Handle);
        stream.SyncPoints.Clear();
        if (stream.Sound != 0) FMOD_Sound_Release(stream.Sound);
        stream.Sound = 0;
        stream.FileTracker?.Release();
        stream.FileTracker = null;
        if (stream.Self.IsAllocated) stream.Self.Free();
        Objects.Remove(stream.Sample.Handle);
        Objects.Remove(stream.Handle);
    }

    /// <summary>Called when a stream's voice ends or is replaced: remembers where it stopped and runs the end callback.</summary>
    private static void StreamEnded(Stream stream)
    {
        var finished = stream.Channel is { Playing: false };
        stream.Channel = null;
        if (finished) stream.Ended = true;
        if (finished && stream.EndCallback != 0 && Callback<Fmod375StreamCallback>(stream.EndCallback) is { } end)
            end(stream.Handle, [], 0, stream.EndUserData);
    }

    private static void PollStreams()
    {
        foreach (var stream in Objects.Values.OfType<Stream>().ToArray())
        {
            if (stream.Channel is not { Playing: true, Core: not 0 } channel) continue;
            if (FMOD_Channel_GetPosition(channel.Core, out var pcm, TimeUnitPcm) != OK) continue;
            var previous = stream.LastPcm;
            stream.LastPcm = (int)pcm;
            stream.Played += pcm >= previous ? pcm - previous : pcm + Math.Max(stream.Length, 1) - previous;
            if (stream.SyncCallback == 0 || Callback<Fmod375StreamCallback>(stream.SyncCallback) is not { } sync) continue;
            foreach (var point in stream.SyncPoints.ToArray())
            {
                var passed = pcm >= previous ? point.Offset > previous && point.Offset <= pcm : point.Offset > previous || point.Offset <= pcm;
                if (!passed) continue;
                var name = Encoding.Latin1.GetBytes(point.Name + "\0");
                sync(stream.Handle, name, point.Offset, stream.SyncUserData);
            }
        }
    }

    private static uint StreamFormatBits(SoundFormat format, int bits, int channels, SoundType type)
    {
        var mode = (bits == 8 ? Bits8 : Bits16) | (channels == 2 ? Stereo : Mono);
        mode |= bits == 8 && type == SoundType.Wav ? Unsigned : Signed;
        return mode;
    }

    public static int FSOUND_Stream_Open(string name_or_data, int mode, int offset, int length = 0)
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            var flags = (uint)mode;
            if (string.IsNullOrEmpty(name_or_data)) return Fail(ErrFileNotFound);
            var isNet = name_or_data.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || name_or_data.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            var callbacks = !isNet && (flags & LoadMemory) == 0 ? SnapshotFileCallbacks() : null;
            if (callbacks is { Invalid: true }) return Fail(ErrInvalidParam);
            if (!isNet && (flags & LoadMemory) == 0 && callbacks is null && !File.Exists(name_or_data)) return Fail(ErrFileNotFound);

            var coreMode = CreateStream | CoreDimension(flags | ((flags & EnableFx) != 0 ? Mode2D : 0)) | CoreLoop(flags)
                | ((flags & NonBlocking) != 0 ? FmodCore.NonBlocking : 0) | ((flags & IgnoreTags) != 0 ? FmodCore.IgnoreTags : 0)
                | ((flags & MpegAccurate) != 0 ? AccurateTime : 0);
            var info = new CreateSoundExInfo { cbsize = sizeof(CreateSoundExInfo) };
            FileTrackingState? fileTracker = null;
            byte[] data;
            if ((flags & LoadMemory) != 0)
            {
                data = Encoding.Latin1.GetBytes(name_or_data);
                if (length > 0 && length < data.Length) data = data[..length];
                info.length = (uint)data.Length;
                coreMode |= OpenMemory;
            }
            else
            {
                data = Utf8Z(name_or_data);
                info.fileoffset = (uint)Math.Max(offset, 0);
                if (length > 0) info.length = (uint)length;
                if (!isNet)
                    fileTracker = AttachFileCallbacks(ref info, callbacks, offset, length);
            }
            if ((flags & LoadRaw) != 0)
            {
                coreMode |= OpenRaw;
                info.numchannels = (flags & Stereo) != 0 ? 2 : 1;
                info.defaultfrequency = 44100;
                info.format = (int)((flags & Bits8) != 0 ? SoundFormat.Pcm8 : SoundFormat.Pcm16);
            }
            FMOD_System_SetStreamBufferSize(_system, (uint)Math.Max(_streamBufferMs, 50), TimeUnitMs);
            int result;
            nint sound;
            fixed (byte* bytes = data) result = FMOD_System_CreateSound(_system, bytes, coreMode, &info, out sound);
            if (result != OK)
            {
                fileTracker?.Release();
                return Fail(FileError(result));
            }
            FMOD_Sound_GetFormat(sound, out var type, out var format, out var channels, out var bits);
            if ((flags & NonBlocking) == 0 && (!StreamTypes.Contains(type) || channels is < 1 or > 2))
            {
                FMOD_Sound_Release(sound);
                fileTracker?.Release();
                return Fail(ErrFileFormat);
            }
            var fileBytes = (flags & LoadMemory) != 0
                ? data.Length
                : fileTracker is { FileLength: > 0 } ? (int)Math.Min(fileTracker.FileLength, int.MaxValue) : FileLength(name_or_data);
            var stream = CreateStreamObject(sound, flags, type, format, channels, bits, name_or_data, fileBytes);
            stream.FileTracker = fileTracker;
            stream.IsCompressedFile = !isNet && (flags & LoadMemory) == 0 && type is SoundType.Mpeg or SoundType.OggVorbis;
            if (type == SoundType.Mpeg && (flags & MpegAccurate) == 0)
            {
                var estimated = EstimateMpegLengthMs(
                    (flags & LoadMemory) != 0 ? data : null,
                    name_or_data,
                    (flags & LoadMemory) != 0 ? 0 : Math.Max(offset, 0),
                    fileBytes,
                    callbacks);
                if (estimated > 0) stream.LengthMs = estimated;
            }
            // fmod 3.75 leaves FMOD_ERR_INVALID_PARAM set after a successful open (measured).
            _error = ErrInvalidParam;
            return stream.Handle;
        }
    }

    private static readonly int[] Mpeg1Layer3Bitrates = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0];
    private static readonly int[] Mpeg2Layer3Bitrates = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0];
    private static readonly int[] Mpeg1SampleRates = [44100, 48000, 32000, 0];
    private static readonly int[] Mpeg2SampleRates = [22050, 24000, 16000, 0];
    private static readonly int[] Mpeg25SampleRates = [11025, 12000, 8000, 0];

    /// <summary>Estimates MPEG Layer III duration from the first audio frame's bitrate (skipping ID3v2 and Xing/Info).</summary>
    private static int EstimateMpegLengthMs(byte[]? memory, string path, int offset, int fileBytes, FileCallbackSet? callbacks = null)
    {
        try
        {
            byte[] header;
            if (memory is not null)
            {
                var len = Math.Min(4096, memory.Length);
                header = memory.AsSpan(0, len).ToArray();
            }
            else if (callbacks is { IsCustom: true })
            {
                var uh = callbacks.Open!(path);
                if (uh == 0) return 0;
                try
                {
                    if (offset > 0 && callbacks.Seek!(uh, offset, SeekSet) != 0) return 0;
                    header = new byte[Math.Min(4096, Math.Max(0, fileBytes - offset))];
                    var got = callbacks.Read!(header, header.Length, uh);
                    if (got <= 0) return 0;
                    if (got < header.Length) header = header[..got];
                }
                finally
                {
                    callbacks.Close!(uh);
                }
            }
            else
            {
                using var fs = File.OpenRead(path);
                if (offset > 0) fs.Seek(offset, SeekOrigin.Begin);
                header = new byte[Math.Min(4096, Math.Max(0, (int)(fs.Length - fs.Position)))];
                _ = fs.Read(header, 0, header.Length);
            }
            var pos = 0;
            if (header.Length >= 10 && header[0] == 'I' && header[1] == 'D' && header[2] == '3')
            {
                var id3Size = ((header[6] & 0x7F) << 21) | ((header[7] & 0x7F) << 14) | ((header[8] & 0x7F) << 7) | (header[9] & 0x7F);
                pos = 10 + id3Size;
            }
            for (var attempt = 0; attempt < 2; attempt++)
            {
                while (pos + 4 <= header.Length && !(header[pos] == 0xFF && (header[pos + 1] & 0xE0) == 0xE0)) pos++;
                if (pos + 4 > header.Length) return 0;
                var b1 = header[pos + 1];
                var b2 = header[pos + 2];
                var version = (b1 >> 3) & 3;
                var layer = (b1 >> 1) & 3;
                var brIdx = (b2 >> 4) & 0xF;
                var srIdx = (b2 >> 2) & 3;
                var pad = (b2 >> 1) & 1;
                if (version == 1 || layer == 0) { pos++; continue; }
                var br = (version == 3 ? Mpeg1Layer3Bitrates : Mpeg2Layer3Bitrates)[brIdx];
                var sr = (version == 3 ? Mpeg1SampleRates : version == 2 ? Mpeg2SampleRates : Mpeg25SampleRates)[srIdx];
                if (br <= 0 || sr <= 0) return 0;
                var frameSize = (version == 3 ? 144000 : 72000) * br / sr + pad;
                if (attempt == 0 && frameSize > 0 && pos + frameSize <= header.Length)
                {
                    var frame = header.AsSpan(pos, frameSize);
                    if (frame.IndexOf("Xing"u8) >= 0 || frame.IndexOf("Info"u8) >= 0)
                    {
                        pos += frameSize;
                        continue;
                    }
                }
                return (int)((long)fileBytes * 8 / br);
            }
            return 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { return 0; }
    }

    private static int FileLength(string path)
    {
        try { return (int)Math.Min(new FileInfo(path).Length, int.MaxValue); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return 0; }
    }

    /// <summary>
    /// Half the stream buffer: FSOUND_Stream_SetBufferSize's ms (400 by default) of source samples, rounded down to
    /// whole mixer blocks, at least one block (measured: 22050 Hz gives 8192, 44100 Hz 17408, 8000 Hz 3072).
    /// </summary>
    private static int StreamHalf(float frequency)
    {
        var block = Math.Max(_blockLength, 256);
        var samples = (long)(frequency * _streamBufferMs / 1000);
        return (int)Math.Max(block, samples / block * block);
    }

    private static Stream CreateStreamObject(nint sound, uint flags, SoundType type, SoundFormat format, int channels, int bits, string name, int fileBytes)
    {
        FMOD_Sound_GetLength(sound, out var pcm, TimeUnitPcm);
        FMOD_Sound_GetLength(sound, out var ms, TimeUnitMs);
        FMOD_Sound_GetDefaults(sound, out var frequency, out _);
        var sourceBits = format == SoundFormat.Pcm8 ? 8 : 16;
        var pcmBytes = (int)pcm * channels * sourceBits / 8;
        var formatBits = (flags & LoadRaw) != 0 ? 0 : StreamFormatBits(format, sourceBits, channels, type);
        var stream = new Stream
        {
            Sound = sound,
            Mode = flags | Streamable | formatBits,
            Length = (int)pcm,
            LengthMs = (int)ms,
            BytesPerFrame = Math.Max(1, channels * sourceBits / 8),
            LengthBytes = type is SoundType.Wav or SoundType.Raw or SoundType.Aiff ? pcmBytes : fileBytes,
        };
        stream.Half = StreamHalf(frequency);
        stream.Handle = NewHandle(stream);
        stream.Sample = new Sample
        {
            Sound = sound,
            Stream = stream,
            Bits = sourceBits,
            Channels = channels,
            Length = 2 * StreamHalf(frequency),
            DefFreq = (int)frequency,
            DefPan = channels == 2 ? StereoPan : 128,
            DefPri = 256,
            LoopEnd = 2 * StreamHalf(frequency) - 1,
            Name = name,
            Mode = Streamable | LoopNormal | (formatBits != 0 ? formatBits : (flags & (Bits8 | Bits16 | Mono | Stereo))) | (flags & Mode2D),
        };
        stream.Sample.Handle = NewHandle(stream.Sample);
        return stream;
    }

    /// <summary>A user stream: Core pulls PCM through FSOUND_Stream_Create's callback.</summary>
    public static int FSOUND_Stream_Create(int callback, int length, int mode, int samplerate, int userdata)
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            if (length <= 0 || samplerate <= 0) return Fail(ErrInvalidParam);
            var flags = (uint)mode;
            var channels = (flags & Stereo) != 0 ? 2 : 1;
            var bits = (flags & Bits8) != 0 ? 8 : 16;
            var stream = new Stream { ReadCallback = callback, ReadUserData = userdata };
            stream.Self = GCHandle.Alloc(stream);
            var info = new CreateSoundExInfo
            {
                cbsize = sizeof(CreateSoundExInfo),
                length = uint.MaxValue,
                numchannels = channels,
                defaultfrequency = samplerate,
                format = (int)(bits == 8 ? SoundFormat.Pcm8 : SoundFormat.Pcm16),
                decodebuffersize = (uint)(length / (channels * bits / 8)),
                pcmreadcallback = (nint)(delegate* unmanaged[Stdcall]<nint, void*, uint, int>)&ReadUserStream,
                userdata = GCHandle.ToIntPtr(stream.Self),
            };
            var coreMode = OpenUser | CreateStream | CoreDimension(flags) | FmodCore.LoopNormal;
            if (FMOD_System_CreateSound(_system, null, coreMode, &info, out var sound) != OK)
            {
                stream.Self.Free();
                return Fail(ErrMemory);
            }
            var created = CreateStreamObject(sound, flags, SoundType.User, bits == 8 ? SoundFormat.Pcm8 : SoundFormat.Pcm16, channels, bits, "", 0);
            Objects.Remove(created.Handle);
            created.Handle = stream.Handle = NewHandle(stream);
            CopyStream(created, stream);
            Objects[stream.Sample.Handle] = stream.Sample;
            _error = ErrNone;
            return stream.Handle;
        }
    }

    private static void CopyStream(Stream from, Stream to)
    {
        to.Sound = from.Sound;
        to.Mode = from.Mode;
        to.Length = from.Length;
        to.LengthMs = from.LengthMs;
        to.LengthBytes = from.LengthBytes;
        to.BytesPerFrame = from.BytesPerFrame;
        to.Half = from.Half;
        to.Sample = from.Sample;
        to.Sample.Stream = to;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static int ReadUserStream(nint sound, void* data, uint length)
    {
        var buffer = new Span<byte>(data, (int)length);
        buffer.Clear();
        nint user = 0;
        FMOD_Sound_GetUserData(sound, out user);
        if (user == 0 || GCHandle.FromIntPtr(user).Target is not Stream stream) return OK;
        if (Callback<Fmod375StreamCallback>(stream.ReadCallback) is { } read && read(stream.Handle, buffer, (int)length, stream.ReadUserData) == 0)
            return FmodCore.ErrFileEndOfData;
        return OK;
    }

    private static Stream? StreamArgument(int handle)
    {
        var stream = Get<Stream>(handle);
        _error = stream is null ? ErrInvalidParam : ErrNone;
        return stream;
    }

    private static Stream? StreamFor(int handle)
    {
        if (!_initialized) { _error = ErrUninitialized; return null; }
        return StreamArgument(handle);
    }

    private static int StreamCall(int handle, Func<Stream, int> action)
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            return StreamArgument(handle) is { } stream ? action(stream) : 0;
        }
    }

    public static int FSOUND_Stream_Play(int channel, int stream) => FSOUND_Stream_PlayEx(channel, stream, 0, 0);

    public static int FSOUND_Stream_PlayEx(int channel, int stream, int dsp, int startpaused)
    {
        lock (Gate)
        {
            if (!_initialized) { _error = ErrUninitialized; return -1; }
            if (Get<Stream>(stream) is not { Sound: not 0 } s) { _error = ErrInvalidParam; return -1; }
            PollChannels();
            if (s.Channel is { Playing: true } playing) { _error = ErrNone; return playing.Handle; }
            var handle = StartVoice(channel, s.Sound, null, s, Get<DspUnit>(dsp), (sbyte)startpaused != 0);
            if (handle == -1) return -1;
            var voice = _channels[handle & 0xFFF];
            s.Channel = voice;
            // A stopped stream starts over; one opened or seeked while stopped starts where it was put (measured).
            if (s.RestartOnPlay) (s.Base, s.BaseMs, s.RestartOnPlay) = (0, 0, false);
            s.Played = 0;
            s.Ended = false;
            s.LastPcm = s.Base;
            if (s.Base > 0) FMOD_Channel_SetPosition(voice.Core, (uint)s.Base, TimeUnitPcm);
            if ((s.Mode & (LoopNormal | LoopBidi)) == 0) FMOD_Channel_SetLoopCount(voice.Core, 0);
            return handle;
        }
    }

    public static int FSOUND_Stream_Stop(int stream) => StreamCall(stream, s =>
    {
        if (s.Channel is not { } channel) { _error = ErrInvalidParam; return 1; }
        PollStreams();
        s.Channel = null;
        s.RestartOnPlay = true;
        if (channel.Stream == s) StopChannel(channel);
        return 1;
    });

    public static int FSOUND_Stream_Close(int stream) => StreamCall(stream, s =>
    {
        ReleaseStream(s);
        return 1;
    });

    public static int FSOUND_Stream_GetLength(int stream) => StreamCall(stream, s => s.LengthBytes);

    public static int FSOUND_Stream_GetLengthMs(int stream) => StreamCall(stream, s => s.LengthMs);

    public static int FSOUND_Stream_GetMode(int stream) => StreamCall(stream, s => (int)s.Mode);

    public static int FSOUND_Stream_SetMode(int stream, int mode) => StreamCall(stream, s =>
    {
        var flags = (uint)mode;
        if ((flags & (LoopOff | LoopNormal | LoopBidi)) != 0) s.Mode = (s.Mode & ~(LoopOff | LoopNormal | LoopBidi)) | LoopBits(flags);
        FMOD_Sound_SetMode(s.Sound, CoreLoop(s.Mode));
        if (s.Channel is { Core: not 0 } c) FMOD_Channel_SetMode(c.Core, CoreLoop(s.Mode));
        return 1;
    });

    /// <summary>
    /// How far the file has been read, in bytes. For compressed MP3/OGG streams backed by a file, returns the real
    /// byte offset read by FMOD Core's file reader (matching 3.75's usertell semantics). For PCM streams, tracks the
    /// 3.75 double-buffer read advance (measured).
    /// </summary>
    public static int FSOUND_Stream_GetPosition(int stream) => StreamCall(stream, s =>
    {
        PollStreams();
        if (s.Ended) return s.LengthBytes;
        if (s.IsCompressedFile && s.FileTracker is { } tracker)
            return (int)Math.Clamp(tracker.BytePosition, 0, s.LengthBytes);
        var read = s.Base + (long)s.Half * (s.Played > 0 ? 2 + (s.Played - 1) / s.Half : 1);
        if (read >= s.Length) return s.LengthBytes;
        return (int)(s.LengthBytes == (long)s.Length * s.BytesPerFrame ? read * s.BytesPerFrame : read * s.LengthBytes / Math.Max(s.Length, 1));
    });

    private static int SeekStream(Stream s, int frame, int ms)
    {
        (s.Base, s.BaseMs, s.Played, s.LastPcm, s.RestartOnPlay, s.Ended) = (frame, ms, 0, frame, false, false);
        if (s.Channel is { Core: not 0 } c)
        {
            FMOD_Channel_SetPosition(c.Core, (uint)frame, TimeUnitPcm);
            return Ok();
        }
        // On a stream that is not playing, the original succeeds but leaves FMOD_ERR_INVALID_PARAM set (measured).
        _error = ErrInvalidParam;
        return 1;
    }

    public static int FSOUND_Stream_SetPosition(int stream, int position) => StreamCall(stream, s =>
    {
        if ((uint)position >= (uint)Math.Max(s.LengthBytes, 1)) return Fail(ErrInvalidParam);
        if (s.IsCompressedFile && s.Channel is { Core: not 0 } c)
        {
            if (FMOD_Channel_SetPosition(c.Core, (uint)position, TimeUnitRawBytes) == OK)
            {
                var pcm = 0u;
                FMOD_Channel_GetPosition(c.Core, out pcm, TimeUnitPcm);
                var ms = s.LengthBytes > 0 ? (int)((long)position * s.LengthMs / s.LengthBytes) : 0;
                (s.Base, s.BaseMs, s.Played, s.LastPcm, s.RestartOnPlay, s.Ended) = ((int)pcm, ms, 0, (int)pcm, false, false);
                return Ok();
            }
        }
        var frame = s.LengthBytes == s.Length * s.BytesPerFrame
            ? position / s.BytesPerFrame
            : (int)((long)position * s.Length / Math.Max(s.LengthBytes, 1));
        var targetMs = s.LengthBytes == s.Length * s.BytesPerFrame
            ? (int)((long)frame * 1000 / Math.Max(s.Sample.DefFreq, 1))
            : (int)((long)position * s.LengthMs / Math.Max(s.LengthBytes, 1));
        if (s.IsCompressedFile && s.Channel is null && s.FileTracker is { } tracker)
            tracker.SetBytePosition(position);
        return SeekStream(s, frame, targetMs);
    });

    /// <summary>
    /// The time heard: where playback started plus what has been mixed since, less the three mixer blocks 3.75
    /// keeps queued for the output (measured); the stream's length once it has played to the end.
    /// </summary>
    public static int FSOUND_Stream_GetTime(int stream) => StreamCall(stream, s =>
    {
        PollStreams();
        if (s.Ended) return s.LengthMs;
        double rate = Math.Max(s.Sample.DefFreq, 1);
        var heard = s.Played - 3.0 * _blockLength * rate / Math.Max(_outputRate, 1);
        return s.BaseMs + (heard <= 0 ? 0 : (int)(heard * 1000 / rate));
    });

    public static int FSOUND_Stream_SetTime(int stream, int ms) => StreamCall(stream, s =>
    {
        if (ms < 0 || ms >= s.LengthMs) return Fail(ErrInvalidParam);
        return SeekStream(s, (int)((long)ms * s.Sample.DefFreq / 1000), ms);
    });

    public static int FSOUND_Stream_GetOpenState(int stream) => StreamCall(stream, s =>
    {
        if (FMOD_Sound_GetOpenState(s.Sound, out var state, out _, out _, out _) != OK) return -3;
        return state switch
        {
            OpenState.Ready or OpenState.Playing or OpenState.SetPosition or OpenState.Seeking => 0,
            OpenState.Error => -3,
            OpenState.Connecting or OpenState.Buffering => -2,
            _ => -1,
        };
    });

    public static int FSOUND_Stream_GetSample(int stream) => StreamCall(stream, s => s.Sample.Handle);

    public static int FSOUND_Stream_CreateDSP(int stream, int callback, int priority, int userdata) => StreamCall(stream, s =>
    {
        var unit = NewDsp(callback, priority, userdata);
        unit.Stream = s;
        if (s.Channel is { } channel) AttachDsp(unit, channel);
        return unit.Handle;
    });

    public static int FSOUND_Stream_SetBufferSize(int ms)
    {
        lock (Gate)
        {
            if (ms is < 25 or > 10000) return Fail(ErrInvalidParam);
            _streamBufferMs = ms;
            return Ok();
        }
    }

    public static int FSOUND_Stream_SetEndCallback(int stream, int callback, int userdata) => StreamCall(stream, s =>
    {
        s.EndCallback = callback;
        s.EndUserData = userdata;
        return 1;
    });

    public static int FSOUND_Stream_SetSyncCallback(int stream, int callback, int userdata) => StreamCall(stream, s =>
    {
        s.SyncCallback = callback;
        s.SyncUserData = userdata;
        return 1;
    });

    public static int FSOUND_Stream_SetLoopCount(int stream, int count) => StreamCall(stream, s =>
    {
        FMOD_Sound_SetLoopCount(s.Sound, count);
        if (s.Channel is { Core: not 0 } c) FMOD_Channel_SetLoopCount(c.Core, count);
        return 1;
    });

    /// <summary>Sets PCM loop points; the original returns TRUE yet reports FMOD_ERR_INVALID_PARAM (measured).</summary>
    public static int FSOUND_Stream_SetLoopPoints(int stream, int loopstartpcm, int loopendpcm) => StreamCall(stream, s =>
    {
        var start = (uint)loopstartpcm;
        var end = (uint)loopendpcm;
        if (start >= end) return Fail(ErrInvalidParam);
        FMOD_Sound_SetLoopPoints(s.Sound, start, TimeUnitPcm, Math.Min(end, (uint)Math.Max(s.Length - 1, 0)), TimeUnitPcm);
        _error = ErrInvalidParam;
        return 1;
    });

    public static int FSOUND_Stream_AddSyncPoint(int stream, int pcmoffset, string name) => StreamCall(stream, s =>
    {
        var point = new SyncPoint { Stream = s, Offset = pcmoffset, Name = name ?? "" };
        point.Handle = NewHandle(point);
        s.SyncPoints.Add(point);
        return point.Handle;
    });

    public static int FSOUND_Stream_DeleteSyncPoint(int point)
    {
        lock (Gate)
        {
            if (Get<SyncPoint>(point) is not { } p) return Fail(ErrInvalidParam);
            p.Stream.SyncPoints.Remove(p);
            Objects.Remove(p.Handle);
            return Ok();
        }
    }

    public static int FSOUND_Stream_GetNumSyncPoints(int stream) => StreamCall(stream, s => s.SyncPoints.Count);

    /// <summary>Returns the sync points stored in the file; points added at run time are not listed (as in 3.75).</summary>
    public static int FSOUND_Stream_GetSyncPoint(int stream, int index) => StreamCall(stream, _ => 0);

    public static string? FSOUND_Stream_GetSyncPointInfo(int point, Span<byte> pcmoffset)
    {
        lock (Gate)
        {
            if (Get<SyncPoint>(point) is not { } p) { _error = ErrInvalidParam; return null; }
            _error = ErrNone;
            WriteInt(pcmoffset, p.Offset);
            return p.Name;
        }
    }

    public static int FSOUND_Stream_GetNumSubStreams(int stream) => StreamCall(stream, s =>
        FMOD_Sound_GetNumSubSounds(s.Sound, out var count) == OK && count > 0 ? count : Fail(ErrInvalidParam));

    public static int FSOUND_Stream_SetSubStream(int stream, int index) => StreamCall(stream, s =>
    {
        if (FMOD_Sound_GetNumSubSounds(s.Sound, out var count) != OK || index < 0 || index >= count) return Fail(ErrInvalidParam);
        s.SubStream = index;
        return 1;
    });

    public static int FSOUND_Stream_SetSubStreamSentence(int stream, ReadOnlySpan<byte> sentencelist, int numitems)
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            if (StreamArgument(stream) is not { } s) return 0;
            if (numitems < 0 || sentencelist.Length < numitems * 4) return Fail(ErrInvalidParam);
            var list = MemoryMarshal.Cast<byte, int>(sentencelist[..(numitems * 4)]).ToArray();
            fixed (int* items = list)
                return FMOD_Sound_SetSubSoundSentence(s.Sound, items, numitems) == OK ? 1 : Fail(ErrInvalidParam);
        }
    }

    /// <summary>Undocumented export of fmod.dll 3.75 (stream, int); kept as a stored setting.</summary>
    public static int FSOUND_Stream_SetPCM(int stream, int pcm) => StreamCall(stream, s =>
    {
        s.Pcm = pcm;
        return 1;
    });

    private static int MapTagType(int coreType) => coreType switch
    {
        3 => 0, // FMOD_TAGTYPE_VORBISCOMMENT -> FSOUND_TAGFIELD_VORBISCOMMENT
        1 => 1, // FMOD_TAGTYPE_ID3V1 -> FSOUND_TAGFIELD_ID3V1
        2 => 2, // FMOD_TAGTYPE_ID3V2 -> FSOUND_TAGFIELD_ID3V2
        4 => 3, // FMOD_TAGTYPE_SHOUTCAST -> FSOUND_TAGFIELD_SHOUTCAST
        5 => 4, // FMOD_TAGTYPE_ICECAST -> FSOUND_TAGFIELD_ICECAST
        6 => 5, // FMOD_TAGTYPE_ASF -> FSOUND_TAGFIELD_ASF
        _ => -1,
    };

    private static int MapTag(in Tag tag)
    {
        var mapped = MapTagType(tag.type);
        if (mapped == 0 && string.Equals(Marshal.PtrToStringUTF8(tag.name), "NONAME", StringComparison.Ordinal)) return -1;
        return mapped;
    }

    public static int FSOUND_Stream_GetNumTagFields(int stream, Span<byte> num)
    {
        lock (Gate)
        {
            if (StreamFor(stream) is not { } s) return 0;
            FMOD_Sound_GetNumTags(s.Sound, out var total, out _);
            var count = 0;
            for (var i = 0; i < total; i++)
                if (FMOD_Sound_GetTag(s.Sound, null, i, out var tag) == OK && MapTag(in tag) >= 0)
                    count++;
            WriteInt(num, count);
            return 1;
        }
    }

    private static readonly Dictionary<int, byte[]> TagText = [];

    private static int TagToken(byte[] bytes)
    {
        var token = _nextHandle++;
        TagText[token] = bytes;
        return token;
    }

    /// <summary>Reads a tag. name and value receive tokens (BlitzCS has no raw memory); FSOUND_TagText reads them.</summary>
    public static int FSOUND_Stream_GetTagField(int stream, int num, Span<byte> type, Span<byte> name, Span<byte> value, Span<byte> length)
    {
        lock (Gate)
        {
            if (StreamFor(stream) is not { } s) return 0;
            if (num < 0) return Fail(ErrInvalidParam);
            FMOD_Sound_GetNumTags(s.Sound, out var total, out _);
            var matched = 0;
            for (var i = 0; i < total; i++)
            {
                if (FMOD_Sound_GetTag(s.Sound, null, i, out var tag) != OK || MapTag(in tag) < 0) continue;
                if (matched++ == num)
                {
                    WriteTag(tag, type, name, value, length);
                    return 1;
                }
            }
            return Fail(ErrInvalidParam);
        }
    }

    public static int FSOUND_Stream_FindTagField(int stream, int type, string name, Span<byte> value, Span<byte> length)
    {
        lock (Gate)
        {
            if (StreamFor(stream) is not { } s) return 0;
            var key = Utf8Z(name ?? "");
            fixed (byte* text = key)
                for (var index = 0; FMOD_Sound_GetTag(s.Sound, text, index, out var tag) == OK; index++)
                {
                    if (MapTag(in tag) != type) continue;
                    WriteTag(tag, [], [], value, length);
                    return 1;
                }
            return Fail(ErrInvalidParam);
        }
    }

    private static void WriteTag(Tag tag, Span<byte> type, Span<byte> name, Span<byte> value, Span<byte> length)
    {
        WriteInt(type, Math.Max(MapTagType(tag.type), 0));
        var nameText = Encoding.UTF8.GetBytes(Marshal.PtrToStringUTF8(tag.name) ?? "");
        WriteInt(name, TagToken(nameText));
        var data = new byte[tag.datalen];
        if (tag.data != 0 && tag.datalen > 0) Marshal.Copy(tag.data, data, 0, data.Length);
        WriteInt(value, TagToken(data));
        WriteInt(length, (int)tag.datalen);
    }

    /// <summary>The bytes behind a token from FSOUND_Stream_GetTagField or FindTagField.</summary>
    public static byte[] FSOUND_TagText(int token)
    {
        lock (Gate) return TagText.TryGetValue(token, out var bytes) ? bytes : [];
    }

    public static int FSOUND_Stream_Net_SetProxy(string proxy)
    {
        lock (Gate)
        {
            if (EnsureSystem())
            {
                var bytes = Utf8Z(proxy ?? "");
                fixed (byte* text = bytes) FMOD_System_SetNetworkProxy(_system, text);
            }
            return Ok();
        }
    }

    /// <summary>Sets the net timeout; the original returns TRUE and reports FMOD_ERR_INVALID_PARAM (measured).</summary>
    public static int FSOUND_Stream_Net_SetTimeout(int timeout)
    {
        lock (Gate)
        {
            if (EnsureSystem()) FMOD_System_SetNetworkTimeout(_system, timeout);
            _error = ErrInvalidParam;
            return 1;
        }
    }

    public static string? FSOUND_Stream_Net_GetLastServerStatus()
    {
        _error = ErrNone;
        return null;
    }

    public static int FSOUND_Stream_Net_SetBufferProperties(int buffersize, int prebuffer_percent, int rebuffer_percent)
    {
        lock (Gate)
        {
            if (buffersize <= 0 || prebuffer_percent is < 1 or > 99 || rebuffer_percent is < 1 or > 99) return Fail(ErrInvalidParam);
            _netBufferSize = buffersize;
            _netPrebuffer = prebuffer_percent;
            _netRebuffer = rebuffer_percent;
            return Ok();
        }
    }

    public static int FSOUND_Stream_Net_GetBufferProperties(Span<byte> buffersize, Span<byte> prebuffer_percent, Span<byte> rebuffer_percent)
    {
        lock (Gate)
        {
            WriteInt(buffersize, _netBufferSize);
            WriteInt(prebuffer_percent, _netPrebuffer);
            WriteInt(rebuffer_percent, _netRebuffer);
            return Ok();
        }
    }

    public static int FSOUND_Stream_Net_GetStatus(int stream, Span<byte> status, Span<byte> bufferpercentused, Span<byte> bitrate, Span<byte> flags)
    {
        lock (Gate)
        {
            if (StreamFor(stream) is not { } s) return 0;
            FMOD_Sound_GetOpenState(s.Sound, out var state, out var percent, out _, out _);
            WriteInt(status, state switch
            {
                OpenState.Connecting => 2,
                OpenState.Buffering => 3,
                OpenState.Error => 4,
                OpenState.Ready or OpenState.Playing => 1,
                _ => 0,
            });
            WriteInt(bufferpercentused, (int)percent);
            WriteInt(bitrate, 0);
            WriteInt(flags, 0);
            return 1;
        }
    }

    public static int FSOUND_Stream_Net_SetMetadataCallback(int stream, int callback, int userdata) => StreamCall(stream, s =>
    {
        s.MetadataCallback = callback;
        s.MetadataUserData = userdata;
        return 1;
    });

    /// <summary>Undocumented export of fmod.dll 3.75 (stream, callback); the callback is stored.</summary>
    public static int FSOUND_Stream_Net_SetNetDataCallback(int stream, int callback) => StreamCall(stream, s =>
    {
        s.NetDataCallback = callback;
        return 1;
    });
}
