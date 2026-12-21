using Blitz3DCS.Audio.Fmod;
using static Blitz3DCS.Audio.Fmod.FmodCore;

namespace Blitz3DCS.Audio;

public static unsafe partial class Fmod375
{
    public static float FSOUND_GetVersion() => 3.75f;

    /// <summary>The last error. Reading it does not clear it.</summary>
    public static int FSOUND_GetError() => _error;

    public static int FSOUND_SetOutput(int outputtype)
    {
        lock (Gate)
        {
            if (_initialized) return Fail(ErrBusy);
            _output = outputtype == -1 ? DefaultOutput : outputtype;
            return 1;
        }
    }

    public static int FSOUND_GetOutput() => _output;

    public static int FSOUND_SetDriver(int driver)
    {
        lock (Gate)
        {
            if (_initialized) return Fail(ErrBusy);
            if (driver >= 0 && driver < FSOUND_GetNumDrivers()) _driver = driver;
            return Ok();
        }
    }

    public static int FSOUND_GetDriver() => _driver;

    public static int FSOUND_GetNumDrivers()
    {
        lock (Gate)
        {
            if (NoSoundOutput || !EnsureSystem()) return 1;
            FMOD_System_SetOutput(_system, CoreOutput(_output == -1 ? DefaultOutput : _output));
            return FMOD_System_GetNumDrivers(_system, out var count) == OK ? Math.Max(count, 1) : 1;
        }
    }

    public static string? FSOUND_GetDriverName(int id)
    {
        lock (Gate)
        {
            var count = FSOUND_GetNumDrivers();
            if (id >= count) { _error = ErrInvalidParam; return null; }
            if (id < 0) id = 0;
            if (NoSoundOutput || !EnsureSystem()) return "No Sound Driver";
            var name = CoreName(id, record: false);
            return name.Length == 0 ? "No Sound Driver" : name;
        }
    }

    public static int FSOUND_GetDriverCaps(int id, Span<byte> caps)
    {
        lock (Gate)
        {
            if (_initialized) return Fail(ErrBusy);
            if (id < 0 || id >= FSOUND_GetNumDrivers()) return Fail(ErrInvalidParam);
            WriteInt(caps, 0);
            return Ok();
        }
    }

    public static int FSOUND_SetMixer(int mixer)
    {
        lock (Gate)
        {
            if (_initialized) return Fail(ErrBusy);
            if (mixer is < 5 or > 7) return Fail(ErrInvalidParam);
            _mixer = mixer;
            return Ok();
        }
    }

    public static int FSOUND_GetMixer() => _mixer;

    public static int FSOUND_SetBufferSize(int len_ms)
    {
        lock (Gate)
        {
            if (_initialized) return Fail(ErrBusy);
            _bufferMs = len_ms;
            return Ok();
        }
    }

    public static int FSOUND_SetHWND(int hwnd) => Ok();

    public static int FSOUND_SetMinHardwareChannels(int min) => _initialized ? Fail(ErrBusy) : Ok();

    public static int FSOUND_SetMaxHardwareChannels(int max) => _initialized ? Fail(ErrBusy) : Ok();

    /// <summary>Before Init it answers TRUE without touching the error (measured); after Init, FMOD_ERR_BUSY.</summary>
    public static int FSOUND_SetMemorySystem(int pool, int poollen, int useralloc, int userrealloc, int userfree) =>
        _initialized ? Fail(ErrBusy) : 1;

    public static void FSOUND_File_SetCallbacks(int useropen, int userclose, int userread, int userseek, int usertell) =>
        _error = ErrNone;

    public static void FSOUND_GetMemoryStats(Span<byte> currentalloced, Span<byte> maxalloced)
    {
        var current = (int)Math.Min(GC.GetTotalMemory(false), int.MaxValue);
        WriteInt(currentalloced, current);
        WriteInt(maxalloced, current);
    }

    public static void FSOUND_SetSpeakerMode(int speakermode)
    {
        lock (Gate) _speakerMode = speakermode;
    }

    public static int FSOUND_GetSpeakerMode() => _speakerMode;

    public static void FSOUND_SetPanSeperation(float pansep)
    {
        lock (Gate)
        {
            _panSeparation = Math.Clamp(pansep, 0, 1);
            foreach (var channel in _channels) ApplyMix(channel);
        }
    }

    public static void FSOUND_SetSFXMasterVolume(int volume)
    {
        lock (Gate)
        {
            _error = ErrNone;
            _sfxVolume = Clamp255(volume);
            if (_sfxGroup != 0) FMOD_ChannelGroup_SetVolume(_sfxGroup, _sfxVolume / 255f);
        }
    }

    public static int FSOUND_GetSFXMasterVolume() => _sfxVolume;

    public static int FSOUND_GetOutputRate() => _outputRate;

    public static int FSOUND_GetMaxChannels() => _maxChannels;

    public static int FSOUND_GetMaxSamples()
    {
        if (!_initialized) return Fail(ErrUninitialized);
        _error = ErrNone;
        return _samples.Length;
    }

    /// <summary>The output's native handle (a DirectSound object in the original); here the Core system as a handle.</summary>
    public static int FSOUND_GetOutputHandle() => _initialized && !NoSoundOutput ? 1 : 0;

    public static int FSOUND_GetNumHWChannels(Span<byte> num2d, Span<byte> num3d, Span<byte> total)
    {
        WriteInt(num2d, 0);
        WriteInt(num3d, 0);
        WriteInt(total, 0);
        return Ok();
    }

    public static int FSOUND_GetNumHardwareChannels() => 0;

    public static float FSOUND_GetCPUUsage()
    {
        lock (Gate)
        {
            _error = ErrNone;
            if (!_initialized) return 0;
            return FMOD_System_GetCPUUsage(_system, out var usage) == OK ? usage.dsp + usage.stream : 0;
        }
    }

    public static int FSOUND_Init(int mixrate, int maxsoftwarechannels, int flags)
    {
        lock (Gate)
        {
            if (mixrate is < 4000 or > 65535 || maxsoftwarechannels is < 0 or > 1024) return Fail(ErrInvalidParam);
            if (_initialized) CloseSystem();
            if (_output == -1) _output = DefaultOutput;
            if (!EnsureSystem()) return Fail(ErrInit);

            var blockLength = BlockLength(mixrate);
            var blockCount = _output == OutputNoSoundNonRealtime
                ? 4
                : Math.Max(2, _bufferMs * mixrate / 1000 / blockLength) * 2;
            var system = _system;
            var ok = FMOD_System_SetOutput(system, CoreOutput(_output)) == OK;
            if (ok && !NoSoundOutput && _driver > 0) FMOD_System_SetDriver(system, _driver);
            ok = ok
                && FMOD_System_SetSoftwareFormat(system, mixrate, SpeakerModeStereo, 0) == OK
                && FMOD_System_SetSoftwareChannels(system, Math.Clamp(maxsoftwarechannels + 32, 64, 4095)) == OK
                && FMOD_System_SetDSPBufferSize(system, (uint)blockLength, blockCount) == OK;
            var settings = new AdvancedSettings
            {
                cbSize = sizeof(AdvancedSettings),
                resamplerMethod = ResamplerLinear,
                randomSeed = 1,
            };
            if (ok) FMOD_System_SetAdvancedSettings(system, ref settings);
            // Non-realtime output decodes streams inside FSOUND_Update, as the original does, so each update is one block.
            var initFlags = _output == OutputNoSoundNonRealtime ? InitStreamFromUpdate : 0;
            if (!ok || FMOD_System_Init(system, 4095, initFlags, 0) != OK)
            {
                // The requested device failed: the original then fails Init with FMOD_ERR_INIT.
                return Fail(ErrInit);
            }

            FMOD_System_GetMasterChannelGroup(system, out var master);
            fixed (byte* sfx = "sfx\0"u8) FMOD_System_CreateChannelGroup(system, sfx, out _sfxGroup);
            fixed (byte* music = "music\0"u8) FMOD_System_CreateChannelGroup(system, music, out _musicGroup);
            FMOD_System_Set3DSettings(system, _dopplerFactor == 0 ? 1f : _dopplerFactor, _distanceFactor, _rolloffFactor);
            _initialized = true;
            _session++;
            _outputRate = mixrate;
            _maxChannels = maxsoftwarechannels;
            _blockLength = blockLength;
            _blockCount = blockCount;
            _mixer = _mixer is >= 5 and <= 7 ? _mixer : 7;
            _sfxVolume = 255;
            _panSeparation = 1;
            _speakerMode = 4;
            _samples = new Sample?[256];
            _channels = new Channel[maxsoftwarechannels + 16];
            for (var i = 0; i < _channels.Length; i++) _channels[i] = new Channel(i);
            _nextFree = -1;
            CreateMixDsps(master);
            StartPump();
            _error = ErrNone;
            return 1;
        }
    }

    public static void FSOUND_Close()
    {
        lock (Gate)
        {
            if (_initialized) CloseSystem();
            _bufferMs = 50;
        }
        StopPump();
    }

    private static void CloseSystem()
    {
        var pump = _pump;
        _pump = null;
        pump?.Dispose();
        ReleaseCdDrives();
        FMUSIC_StopAllSongs();
        foreach (var value in Objects.Values.ToArray())
            switch (value)
            {
                case Stream stream: ReleaseStream(stream); break;
                case Song song: ReleaseSong(song); break;
                case DspUnit unit: ReleaseDsp(unit); break;
            }
        foreach (var sample in Objects.Values.OfType<Sample>().ToArray()) ReleaseSample(sample);
        Objects.Clear();
        Effects.Clear();
        ChannelReverb.Clear();
        lock (DspGate) _activeUnits = [];
        _recording = null;
        _listenerChanged = true;
        ReleaseMixDsps();
        if (_sfxGroup != 0) FMOD_ChannelGroup_Release(_sfxGroup);
        if (_musicGroup != 0) FMOD_ChannelGroup_Release(_musicGroup);
        _sfxGroup = _musicGroup = 0;
        FMOD_System_Close(_system);
        _initialized = false;
        _channels = [];
        _samples = [];
        _error = ErrNone;
    }

    public static void FSOUND_Update()
    {
        lock (Gate)
        {
            if (!_initialized) return;
            ApplyListener();
            UpdateSystem(mix: true);
        }
    }

    public static int FSOUND_GetChannelsPlaying()
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            _error = ErrNone;
            PollChannels();
            var count = 0;
            for (var i = 0; i < _maxChannels; i++)
                if (_channels[i].Playing) count++;
            foreach (var song in PlayingSongs.ToArray())
                if (SongPlaying(song) && song.MixedPcm > 0) count++;
            return count;
        }
    }
}
