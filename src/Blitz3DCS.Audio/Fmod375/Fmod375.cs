using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Blitz3DCS.Audio.Fmod;
using static Blitz3DCS.Audio.Fmod.FmodCore;

namespace Blitz3DCS.Audio;

/// <summary>
/// The FMOD 3.75 API (the fmod.dll Blitz3D shipped) implemented on FMOD Core 2.04, identically on x86 and x64.
/// Every export keeps its name and parameter order; pointers to objects (samples, streams, DSP units, songs,
/// sync points) and callbacks become Int32 handles and pointers to data become banks.
/// Behaviour follows measurements of the original DLL: see tests/Blitz3DCS.Audio.Tests/Fmod375.
/// </summary>
public static unsafe partial class Fmod375
{
    internal const int ErrNone = 0, ErrBusy = 1, ErrUninitialized = 2, ErrInit = 3, ErrAllocated = 4, ErrPlay = 5,
        ErrOutputFormat = 6, ErrCooperativeLevel = 7, ErrCreateBuffer = 8, ErrFileNotFound = 9, ErrFileFormat = 10,
        ErrFileBad = 11, ErrMemory = 12, ErrVersion = 13, ErrInvalidParam = 14, ErrNoEax = 15, ErrChannelAlloc = 16,
        ErrRecord = 17, ErrMediaPlayer = 18, ErrCdDevice = 19;

    internal const int Free = -1, Unmanaged = -2, All = -3, StereoPan = -1;

    internal const uint LoopOff = 1, LoopNormal = 2, LoopBidi = 4, Bits8 = 8, Bits16 = 0x10, Mono = 0x20, Stereo = 0x40,
        Unsigned = 0x80, Signed = 0x100, Delta = 0x200, It214 = 0x400, It215 = 0x800, Hw3D = 0x1000, Mode2D = 0x2000,
        Streamable = 0x4000, LoadMemory = 0x8000, LoadRaw = 0x10000, MpegAccurate = 0x20000, ForceMono = 0x40000,
        Hw2D = 0x80000, EnableFx = 0x100000, MpegHalfRate = 0x200000, ImaAdpcm = 0x400000, Vag = 0x800000,
        NonBlocking = 0x1000000, GcAdpcm = 0x2000000, MultiChannel = 0x4000000, IgnoreTags = 0x40000000,
        StreamNet = 0x80000000;

    internal const int OutputNoSound = 0, OutputWinMM = 1, OutputDSound = 2, OutputA3D = 3, OutputOss = 4, OutputEsd = 5,
        OutputAlsa = 6, OutputAsio = 7, OutputNoSoundNonRealtime = 13;

    private static readonly object Gate = new();
    private static int _error;
    private static nint _system;
    private static bool _initialized;
    private static long _session;
    internal static bool IsInitialized => _initialized;
    internal static long Session => _session;
    internal static int ObjectCountForTesting { get { lock (Gate) return Objects.Count; } }
    internal static int CdDriveCountForTesting { get { lock (Gate) return CdDrives.Count; } }
    internal static int ActiveEffectCountForTesting { get { lock (Gate) return Effects.Count; } }
    internal static int ActiveCallbackCountForTesting { get { lock (Gate) return Callbacks.Count; } }
    public static bool IsExport(string name) => Exports.ContainsKey(name);
    private static int _output = -1;
    private static int _driver;
    private static int _mixer = 4;
    private static int _outputRate = 44100;
    private static int _maxChannels;
    private static int _sfxVolume = 255;
    private static int _speakerMode = 4;
    private static int _bufferMs = 50;
    private static int _blockLength = 1024;
    private static int _blockCount = 4;
    private static float _panSeparation = 1;
    private static nint _sfxGroup;
    private static nint _musicGroup;
    private static Timer? _pump;

    private static readonly Dictionary<int, object> Objects = [];
    private static int _nextHandle = 0x10000;

    /// <summary>Managed callbacks a host registered for the callback parameters (DSP, stream and music callbacks).</summary>
    private static readonly Dictionary<int, Delegate> Callbacks = [];
    private static int _nextCallback = 0x7000_0000;

    /// <summary>Registers a managed callback and returns the Int32 to pass where FMOD 3.75 takes a callback pointer.</summary>
    public static int RegisterCallback(Delegate callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        lock (Gate)
        {
            var id = _nextCallback++;
            Callbacks[id] = callback;
            return id;
        }
    }

    internal static T? Callback<T>(int id) where T : Delegate
    {
        lock (Gate) return Callbacks.TryGetValue(id, out var d) ? d as T : null;
    }

    private static int NewHandle(object value)
    {
        var handle = _nextHandle++;
        Objects[handle] = value;
        return handle;
    }

    private static T? Get<T>(int handle) where T : class =>
        handle != 0 && Objects.TryGetValue(handle, out var value) ? value as T : null;

    private static int Fail(int code)
    {
        _error = code;
        return 0;
    }

    private static int Ok()
    {
        _error = ErrNone;
        return 1;
    }

    /// <summary>The Core system exists from the first call that needs it; FSOUND_Close keeps it for the next Init.</summary>
    private static bool EnsureSystem()
    {
        if (_system != 0) return true;
        try
        {
            NativeAudioImportResolver.EnsureInstalled();
            if (FMOD_System_Create(out var system, FmodCore.Version) != OK) return false;
            _system = system;
            return true;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    private static OutputType CoreOutput(int output) => output switch
    {
        OutputNoSound => OutputType.NoSound,
        OutputNoSoundNonRealtime => OutputType.NoSoundNrt,
        OutputAsio => OutputType.Asio,
        OutputAlsa => OperatingSystem.IsLinux() ? OutputType.Alsa : OutputType.AutoDetect,
        _ => OutputType.AutoDetect,
    };

    private static bool NoSoundOutput => _output is OutputNoSound or OutputNoSoundNonRealtime;

    private static int DefaultOutput => OperatingSystem.IsWindows() ? OutputDSound : OperatingSystem.IsLinux() ? OutputAlsa : OutputOss;

    private static int BlockLength(int rate) => Math.Max(256, rate * 25 / 1000 / 256 * 256);

    private static byte[] Utf8Z(string text)
    {
        var bytes = new byte[Encoding.UTF8.GetByteCount(text) + 1];
        Encoding.UTF8.GetBytes(text, bytes);
        return bytes;
    }

    private static string CoreName(int id, bool record)
    {
        var name = stackalloc byte[256];
        var result = record
            ? FMOD_System_GetRecordDriverInfo(_system, id, name, 256, 0, out _, out _, out _, out _)
            : FMOD_System_GetDriverInfo(_system, id, name, 256, 0, out _, out _, out _);
        return result == OK ? Text(name) : "";
    }

    private static void StartPump()
    {
        if (_output == OutputNoSoundNonRealtime) return;
        _pump = new Timer(_ =>
        {
            lock (Gate)
            {
                if (!_initialized) return;
                UpdateSystem(mix: false);
            }
        }, null, 10, 10);
    }

    private static void StopPump()
    {
        var pump = _pump;
        _pump = null;
        if (pump is null) return;
        using var done = new ManualResetEvent(false);
        pump.Dispose(done);
        done.WaitOne(1000);
    }

    /// <summary>Runs the per-update work: channels that ended, stream callbacks, music rows and Core's own update.</summary>
    private static void UpdateSystem(bool mix)
    {
        if (mix || _output != OutputNoSoundNonRealtime) FMOD_System_Update(_system);
        PollChannels();
        PollStreams();
        PollMusic();
    }

    private static Vector3 ReadVector(ReadOnlySpan<byte> bank, Vector3 fallback) =>
        bank.Length >= 12 ? MemoryMarshal.Read<Vector3>(bank) : fallback;

    private static void WriteVector(Span<byte> bank, Vector3 value)
    {
        if (bank.Length >= 12) MemoryMarshal.Write(bank, in value);
    }

    private static void WriteInt(Span<byte> bank, int value)
    {
        if (bank.Length >= 4) MemoryMarshal.Write(bank, in value);
    }

    private static void WriteFloat(Span<byte> bank, float value)
    {
        if (bank.Length >= 4) MemoryMarshal.Write(bank, in value);
    }

    private static int Clamp255(int value) => Math.Clamp(value, 0, 255);

    private static int FileError(int core) => core switch
    {
        FmodCore.ErrFileNotFound => ErrFileNotFound,
        FmodCore.ErrFileBad => ErrFileBad,
        FmodCore.ErrMemory => ErrMemory,
        _ => ErrFileFormat,
    };
}
