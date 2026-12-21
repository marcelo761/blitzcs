using System.Runtime.InteropServices;
using System.Text;
using Blitz3DCS.Audio.Fmod;
using static Blitz3DCS.Audio.Fmod.FmodCore;

namespace Blitz3DCS.Audio;

public static unsafe partial class Fmod375
{
    internal sealed class Sample
    {
        public int Handle;
        public int Index = -1;
        public nint Sound;
        public uint Mode;
        public int Length;
        public int Channels = 1;
        public int Bits = 16;
        public int DefFreq = 44100, DefVol = 255, DefPan = 128, DefPri = 255, VarFreq, VarVol, VarPan;
        public int LoopStart, LoopEnd;
        public float MinDistance = 1, MaxDistance = 1_000_000;
        public int MaxPlaybacks;
        public string Name = "";
        public nint Lock1, Lock2;
        public uint LockLength1, LockLength2;
        public Stream? Stream;
        public Song? Song;
        public int Bytes => Length * Channels * (Bits / 8);
    }

    private static Sample?[] _samples = [];

    private static readonly HashSet<SoundType> SampleTypes =
        [SoundType.Wav, SoundType.Aiff, SoundType.Mpeg, SoundType.OggVorbis, SoundType.Raw, SoundType.Fsb, SoundType.Asf];

    private static uint CoreLoop(uint mode) =>
        (mode & LoopNormal) != 0 ? FmodCore.LoopNormal : (mode & LoopBidi) != 0 ? FmodCore.LoopBidi : FmodCore.LoopOff;

    private static uint LoopBits(uint mode) =>
        (mode & LoopNormal) != 0 ? LoopNormal : (mode & LoopBidi) != 0 ? LoopBidi : LoopOff;

    private static uint CoreDimension(uint mode) => (mode & Mode2D) != 0 ? FmodCore.Mode2D : FmodCore.Mode3D;

    /// <summary>The text of a name_or_data argument: a file name, or the bytes of a bank passed as a string.</summary>
    private static byte[] NameOrData(string text, uint mode) =>
        (mode & LoadMemory) != 0 ? Encoding.Latin1.GetBytes(text) : Utf8Z(text);

    private static bool PlaceSample(Sample sample, int index)
    {
        if (index == Unmanaged) return true;
        if (index == Free)
        {
            index = Array.IndexOf(_samples, null);
            if (index < 0) index = _samples.Length;
        }
        if (index < 0) return false;
        if (index >= _samples.Length) Array.Resize(ref _samples, (index / 256 + 1) * 256);
        if (_samples[index] is { } previous) ReleaseSample(previous);
        _samples[index] = sample;
        sample.Index = index;
        return true;
    }

    /// <summary>Creates the Core sound of a sample from a file, a bank, or raw PCM.</summary>
    private static int CreateSampleSound(string nameOrData, uint mode, int offset, int length, out nint sound, out int bits, out int channels)
    {
        sound = 0;
        bits = 16;
        channels = 1;
        var coreMode = CreateSample | CoreDimension(mode) | CoreLoop(mode) | AccurateTime;
        var info = new CreateSoundExInfo { cbsize = sizeof(CreateSoundExInfo) };
        FileTrackingState? fileTracker = null;
        byte[] data;
        if ((mode & LoadRaw) != 0)
        {
            byte[] raw;
            if ((mode & LoadMemory) != 0)
            {
                raw = Encoding.Latin1.GetBytes(nameOrData);
            }
            else if (TryReadAllBytesWithCallbacks(nameOrData, offset, length, out raw, out var callbackError))
            {
                if (callbackError != ErrNone) return callbackError;
            }
            else
            {
                try
                {
                    raw = File.ReadAllBytes(nameOrData);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    return error is FileNotFoundException or DirectoryNotFoundException or ArgumentException ? ErrFileNotFound : ErrFileBad;
                }
            }
            if ((mode & LoadMemory) != 0 && length > 0) raw = raw.AsSpan(0, Math.Min(length, raw.Length)).ToArray();
            if ((mode & LoadMemory) == 0 && offset > 0 && SnapshotFileCallbacks() is null) raw = offset < raw.Length ? raw[offset..] : [];
            channels = (mode & Stereo) != 0 ? 2 : 1;
            bits = (mode & Bits8) != 0 ? 8 : 16;
            data = RawToPcm16(raw, mode, bits);
            if (data.Length == 0) return ErrFileFormat;
            coreMode |= OpenMemory | OpenRaw;
            info.length = (uint)data.Length;
            info.numchannels = channels;
            info.defaultfrequency = 44100;
            info.format = (int)SoundFormat.Pcm16;
        }
        else if ((mode & LoadMemory) != 0)
        {
            data = Encoding.Latin1.GetBytes(nameOrData);
            if (length > 0 && length < data.Length) data = data[..length];
            coreMode |= OpenMemory;
            info.length = (uint)data.Length;
        }
        else
        {
            var callbacks = SnapshotFileCallbacks();
            if (callbacks is { Invalid: true }) return ErrInvalidParam;
            if (callbacks is null && !File.Exists(nameOrData)) return ErrFileNotFound;
            data = Utf8Z(nameOrData);
            info.fileoffset = (uint)Math.Max(offset, 0);
            if (callbacks is { IsCustom: true })
                fileTracker = AttachFileCallbacks(ref info, callbacks, offset, length);
        }

        int result;
        try
        {
            fixed (byte* bytes = data) result = FMOD_System_CreateSound(_system, bytes, coreMode, &info, out sound);
        }
        finally
        {
            fileTracker?.Release();
        }
        if (result != OK) return FileError(result);
        FMOD_Sound_GetFormat(sound, out var type, out var format, out channels, out var formatBits);
        if (!SampleTypes.Contains(type) || channels is < 1 or > 2)
        {
            FMOD_Sound_Release(sound);
            sound = 0;
            return ErrFileFormat;
        }
        if ((mode & LoadRaw) == 0) bits = format == SoundFormat.Pcm8 ? 8 : 16;
        return ErrNone;
    }

    /// <summary>Converts raw PCM as the FSOUND mode describes it (8/16 bits, signed/unsigned, delta) to signed 16-bit.</summary>
    private static byte[] RawToPcm16(ReadOnlySpan<byte> raw, uint mode, int bits)
    {
        var count = bits == 8 ? raw.Length : raw.Length / 2;
        var output = new byte[count * 2];
        var pcm = MemoryMarshal.Cast<byte, short>(output.AsSpan());
        var unsigned = (mode & Unsigned) != 0;
        var delta = (mode & Delta) != 0;
        int previous = 0;
        for (var i = 0; i < count; i++)
        {
            int value = bits == 8
                ? (unsigned ? raw[i] - 128 : (sbyte)raw[i]) << 8
                : unsigned ? BitConverter.ToUInt16(raw.Slice(i * 2, 2)) - 32768 : BitConverter.ToInt16(raw.Slice(i * 2, 2));
            if (delta)
            {
                previous = (short)(previous + value);
                value = previous;
            }
            pcm[i] = (short)value;
        }
        return output;
    }

    /// <summary>A sample loaded with FSOUND_ENABLEFX reports FSOUND_ENABLEFX | FSOUND_STREAMABLE | FSOUND_2D (measured).</summary>
    private static uint FxFlags(uint mode) => (mode & EnableFx) != 0 ? mode | Streamable | Mode2D : mode;

    private static Sample NewSample(nint sound, uint mode, int bits, int channels)
    {
        FMOD_Sound_GetLength(sound, out var length, TimeUnitPcm);
        FMOD_Sound_GetDefaults(sound, out var frequency, out _);
        var sample = new Sample
        {
            Sound = sound,
            Bits = bits,
            Channels = channels,
            Length = (int)length,
            DefFreq = (int)frequency,
            DefPan = channels == 2 ? StereoPan : 128,
            LoopEnd = Math.Max((int)length - 1, 0),
            Mode = LoopBits(mode) | (bits == 8 ? Bits8 : Bits16) | (channels == 2 ? Stereo : Mono) | Signed
                | (mode & (LoadRaw | LoadMemory | Mode2D | EnableFx | Streamable)),
        };
        sample.Handle = NewHandle(sample);
        return sample;
    }

    private static void ReleaseSample(Sample sample)
    {
        foreach (var channel in _channels)
            if (channel.Sample == sample) StopChannel(channel);
        if (sample.Index >= 0 && sample.Index < _samples.Length && _samples[sample.Index] == sample) _samples[sample.Index] = null;
        if (sample.Sound != 0) FMOD_Sound_Release(sample.Sound);
        sample.Sound = 0;
        Objects.Remove(sample.Handle);
    }

    public static int FSOUND_Sample_Load(int index, string name_or_data, int mode, int offset, int length)
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            if (index < Unmanaged) return Fail(ErrInvalidParam);
            var flags = FxFlags((uint)mode);
            if (string.IsNullOrEmpty(name_or_data)) return Fail(ErrFileNotFound);
            var result = CreateSampleSound(name_or_data, flags, offset, length, out var sound, out var bits, out var channels);
            if (result != ErrNone) return Fail(result);
            var sample = NewSample(sound, flags, bits, channels);
            PlaceSample(sample, index);
            _error = ErrNone;
            return sample.Handle;
        }
    }

    public static int FSOUND_Sample_Alloc(int index, int length, int mode, int deffreq, int defvol, int defpan, int defpri)
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            if (length <= 0 || index < Unmanaged) return Fail(ErrInvalidParam);
            var flags = FxFlags((uint)mode);
            var bits = (flags & Bits16) != 0 ? 16 : 8;
            var channels = (flags & Stereo) != 0 ? 2 : 1;
            var info = new CreateSoundExInfo
            {
                cbsize = sizeof(CreateSoundExInfo),
                length = (uint)(length * channels * bits / 8),
                numchannels = channels,
                defaultfrequency = deffreq > 0 ? deffreq : 44100,
                format = (int)(bits == 8 ? SoundFormat.Pcm8 : SoundFormat.Pcm16),
            };
            var coreMode = OpenUser | CreateSample | CoreDimension(flags) | CoreLoop(flags);
            if (FMOD_System_CreateSound(_system, null, coreMode, &info, out var sound) != OK) return Fail(ErrMemory);
            var sample = NewSample(sound, flags & ~(LoadRaw | LoadMemory), bits, channels);
            sample.DefFreq = deffreq;
            sample.DefVol = defvol;
            sample.DefPan = defpan;
            sample.DefPri = defpri;
            PlaceSample(sample, index);
            _error = ErrNone;
            return sample.Handle;
        }
    }

    public static void FSOUND_Sample_Free(int sptr)
    {
        lock (Gate)
        {
            if (Get<Sample>(sptr) is { Stream: null, Song: null } sample) ReleaseSample(sample);
            _error = ErrNone;
        }
    }

    public static int FSOUND_Sample_Get(int sampno)
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            if (sampno < 0) return Fail(ErrInvalidParam);
            _error = ErrNone;
            return sampno < _samples.Length && _samples[sampno] is { } sample ? sample.Handle : 0;
        }
    }

    private static Sample? SampleArgument(int sptr)
    {
        var sample = Get<Sample>(sptr);
        _error = sample is null ? ErrInvalidParam : ErrNone;
        return sample;
    }

    public static string? FSOUND_Sample_GetName(int sptr)
    {
        lock (Gate) return SampleArgument(sptr)?.Name;
    }

    public static int FSOUND_Sample_GetLength(int sptr)
    {
        lock (Gate) return SampleArgument(sptr)?.Length ?? 0;
    }

    public static int FSOUND_Sample_GetMode(int sptr)
    {
        lock (Gate) return (int)(SampleArgument(sptr)?.Mode ?? 0);
    }

    public static int FSOUND_Sample_GetDefaults(int sptr, Span<byte> deffreq, Span<byte> defvol, Span<byte> defpan, Span<byte> defpri)
    {
        lock (Gate)
        {
            if (SampleArgument(sptr) is not { } sample) return 0;
            WriteInt(deffreq, sample.DefFreq);
            WriteInt(defvol, sample.DefVol);
            WriteInt(defpan, sample.DefPan);
            WriteInt(defpri, sample.DefPri);
            return 1;
        }
    }

    public static int FSOUND_Sample_GetDefaultsEx(int sptr, Span<byte> deffreq, Span<byte> defvol, Span<byte> defpan, Span<byte> defpri,
        Span<byte> varfreq, Span<byte> varvol, Span<byte> varpan)
    {
        lock (Gate)
        {
            if (FSOUND_Sample_GetDefaults(sptr, deffreq, defvol, defpan, defpri) == 0) return 0;
            var sample = Get<Sample>(sptr)!;
            WriteInt(varfreq, sample.VarFreq);
            WriteInt(varvol, sample.VarVol);
            WriteInt(varpan, sample.VarPan);
            return 1;
        }
    }

    public static int FSOUND_Sample_SetDefaults(int sptr, int deffreq, int defvol, int defpan, int defpri)
    {
        lock (Gate)
        {
            if (SampleArgument(sptr) is not { } sample) return 0;
            if (deffreq > 0) sample.DefFreq = deffreq;
            if (defvol != -1) sample.DefVol = Clamp255(defvol);
            if (defpan != -1) sample.DefPan = Clamp255(defpan);
            if (defpri != -1) sample.DefPri = Clamp255(defpri);
            return 1;
        }
    }

    public static int FSOUND_Sample_SetDefaultsEx(int sptr, int deffreq, int defvol, int defpan, int defpri, int varfreq, int varvol, int varpan)
    {
        lock (Gate)
        {
            if (FSOUND_Sample_SetDefaults(sptr, deffreq, defvol, defpan, defpri) == 0) return 0;
            var sample = Get<Sample>(sptr)!;
            if (varfreq != -1) sample.VarFreq = varfreq;
            if (varvol != -1) sample.VarVol = varvol;
            if (varpan != -1) sample.VarPan = varpan;
            return 1;
        }
    }

    /// <summary>Replaces the loop bits and the FSOUND_2D bit (3.75 keeps the format bits and ignores hardware flags).</summary>
    public static int FSOUND_Sample_SetMode(int sptr, int mode)
    {
        lock (Gate)
        {
            if (SampleArgument(sptr) is not { } sample) return 0;
            var flags = (uint)mode;
            var loop = (flags & (LoopOff | LoopNormal | LoopBidi)) != 0 ? LoopBits(flags) : sample.Mode & (LoopOff | LoopNormal | LoopBidi);
            sample.Mode = (sample.Mode & ~(LoopOff | LoopNormal | LoopBidi | Mode2D)) | loop | (flags & Mode2D);
            if (sample.Sound != 0) FMOD_Sound_SetMode(sample.Sound, CoreLoop(sample.Mode) | CoreDimension(sample.Mode));
            return 1;
        }
    }

    internal static int LoopSample(int handle)
    {
        lock (Gate)
        {
            if (SampleArgument(handle) is not { } sample) return 0;
            // FSOUND_Sample_SetMode replaces the dimension bit. gxAudio's LoopSound only changes looping.
            return FSOUND_Sample_SetMode(handle, (int)(LoopNormal | (sample.Mode & Mode2D)));
        }
    }

    public static int FSOUND_Sample_SetLoopPoints(int sptr, int loopstart, int loopend)
    {
        lock (Gate)
        {
            if (SampleArgument(sptr) is not { } sample) return 0;
            if (loopstart < 0 || loopstart >= loopend) return Fail(ErrInvalidParam);
            sample.LoopStart = loopstart;
            sample.LoopEnd = Math.Min(loopend, Math.Max(sample.Length - 1, 0));
            if (sample.LoopStart >= sample.LoopEnd) sample.LoopStart = 0;
            if (sample.Sound != 0)
                FMOD_Sound_SetLoopPoints(sample.Sound, (uint)sample.LoopStart, TimeUnitPcm, (uint)sample.LoopEnd, TimeUnitPcm);
            return 1;
        }
    }

    public static int FSOUND_Sample_GetLoopPoints(int sptr, Span<byte> loopstart, Span<byte> loopend)
    {
        lock (Gate)
        {
            if (SampleArgument(sptr) is not { } sample) return 0;
            WriteInt(loopstart, sample.LoopStart);
            WriteInt(loopend, sample.LoopEnd);
            return 1;
        }
    }

    public static int FSOUND_Sample_SetMinMaxDistance(int sptr, float min, float max)
    {
        lock (Gate)
        {
            if (SampleArgument(sptr) is not { } sample) return 0;
            if (min < 0 || max < min) return Fail(ErrInvalidParam);
            sample.MinDistance = min;
            sample.MaxDistance = max;
            if (sample.Sound != 0) FMOD_Sound_Set3DMinMaxDistance(sample.Sound, min, max);
            return 1;
        }
    }

    public static int FSOUND_Sample_GetMinMaxDistance(int sptr, Span<byte> min, Span<byte> max)
    {
        lock (Gate)
        {
            if (SampleArgument(sptr) is not { } sample) return 0;
            WriteFloat(min, sample.MinDistance);
            WriteFloat(max, sample.MaxDistance);
            return 1;
        }
    }

    public static int FSOUND_Sample_SetMaxPlaybacks(int sptr, int max)
    {
        lock (Gate)
        {
            if (SampleArgument(sptr) is not { } sample) return 0;
            sample.MaxPlaybacks = max;
            return 1;
        }
    }

    /// <summary>
    /// Locks a byte range of the sample. ptr1 and ptr2 receive tokens rather than addresses (BlitzCS has no raw memory);
    /// pass them back to FSOUND_Sample_Unlock, and write the data with FSOUND_Sample_Upload.
    /// </summary>
    public static int FSOUND_Sample_Lock(int sptr, int offset, int length, Span<byte> ptr1, Span<byte> ptr2, Span<byte> len1, Span<byte> len2)
    {
        lock (Gate)
        {
            if (SampleArgument(sptr) is not { } sample) return 0;
            if (offset < 0 || length <= 0 || offset + length > sample.Bytes || sample.Sound == 0)
            {
                WriteInt(ptr1, 0);
                WriteInt(ptr2, 0);
                WriteInt(len1, 0);
                WriteInt(len2, 0);
                return Fail(ErrInvalidParam);
            }
            if (FMOD_Sound_Lock(sample.Sound, (uint)offset, (uint)length, out var p1, out var p2, out var l1, out var l2) != OK)
                return Fail(ErrInvalidParam);
            sample.Lock1 = p1;
            sample.Lock2 = p2;
            sample.LockLength1 = l1;
            sample.LockLength2 = l2;
            WriteInt(ptr1, p1 != 0 ? sample.Handle : 0);
            WriteInt(ptr2, p2 != 0 ? sample.Handle + 1 : 0);
            WriteInt(len1, (int)l1);
            WriteInt(len2, (int)l2);
            return 1;
        }
    }

    public static int FSOUND_Sample_Unlock(int sptr, int ptr1, int ptr2, int len1, int len2)
    {
        lock (Gate)
        {
            if (SampleArgument(sptr) is not { } sample) return 0;
            if (sample.Lock1 == 0) return Fail(ErrInvalidParam);
            FMOD_Sound_Unlock(sample.Sound, sample.Lock1, sample.Lock2, sample.LockLength1, sample.LockLength2);
            sample.Lock1 = sample.Lock2 = 0;
            return 1;
        }
    }

    /// <summary>Copies PCM data described by mode (8/16 bits, signed/unsigned, mono/stereo) into the whole sample.</summary>
    public static int FSOUND_Sample_Upload(int sptr, Span<byte> srcdata, int mode)
    {
        lock (Gate)
        {
            if (SampleArgument(sptr) is not { } sample || sample.Sound == 0) return Fail(ErrInvalidParam);
            var flags = (uint)mode;
            var sourceBits = (flags & Bits16) != 0 ? 16 : (flags & Bits8) != 0 ? 8 : sample.Bits;
            var sourceChannels = (flags & Stereo) != 0 ? 2 : (flags & Mono) != 0 ? 1 : sample.Channels;
            var needed = sample.Length * sourceChannels * sourceBits / 8;
            if (srcdata.Length < needed) return Fail(ErrInvalidParam);
            var pcm = MemoryMarshal.Cast<byte, short>(RawToPcm16(srcdata[..needed], flags, sourceBits).AsSpan());
            if (FMOD_Sound_Lock(sample.Sound, 0, (uint)sample.Bytes, out var p1, out var p2, out var l1, out var l2) != OK)
                return Fail(ErrInvalidParam);
            var target = new Span<byte>((void*)p1, (int)l1);
            for (var frame = 0; frame < sample.Length; frame++)
                for (var c = 0; c < sample.Channels; c++)
                {
                    var value = pcm[frame * sourceChannels + Math.Min(c, sourceChannels - 1)];
                    var at = frame * sample.Channels + c;
                    if (sample.Bits == 8) target[at] = (byte)(sbyte)(value >> 8);
                    else MemoryMarshal.Write(target[(at * 2)..], in value);
                }
            FMOD_Sound_Unlock(sample.Sound, p1, p2, l1, l2);
            return 1;
        }
    }
}
