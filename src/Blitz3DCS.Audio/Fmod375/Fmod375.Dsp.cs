using System.Runtime.InteropServices;
using Blitz3DCS.Audio.Fmod;
using static Blitz3DCS.Audio.Fmod.FmodCore;

namespace Blitz3DCS.Audio;

/// <summary>A DSP unit callback: process <paramref name="stereo16"/> (interleaved 16-bit stereo) in place.</summary>
public delegate void Fmod375DspCallback(Span<short> stereo16, int userdata);

/// <summary>
/// DSP units. The original runs units by priority over a 16-bit stereo mix: clear (0), sound effects (100),
/// music (200), user units, FFT (900), clip and copy (1000). Here a Core DSP at the head of the master group
/// hands user units the same 16-bit stereo block; the built-in units switch the Core groups they stand for.
/// </summary>
public static unsafe partial class Fmod375
{
    internal sealed class DspUnit
    {
        public int Handle;
        public int Callback;
        public int Priority;
        public bool Active;
        public int UserData;
        public string Kind = "user";
        public Stream? Stream;
        public Channel? Channel;
        public nint Voice;
    }

    private static DspUnit? _clearUnit, _sfxUnit, _musicUnit, _fftUnit, _clipUnit;
    private static nint _mixDsp, _fftDsp;
    private static GCHandle _mixState;
    private static short[] _mixScratch = [];
    private static int _spectrumToken;

    private static DspUnit NewDsp(int callback, int priority, int userdata, string kind = "user", bool active = false)
    {
        var unit = new DspUnit { Callback = callback, Priority = Math.Max(priority, 0), UserData = userdata, Kind = kind, Active = active };
        unit.Handle = NewHandle(unit);
        return unit;
    }

    private static void CreateMixDsps(nint master)
    {
        _clearUnit = NewDsp(0, 0, 0, "clear", true);
        _sfxUnit = NewDsp(0, 100, 0, "sfx", true);
        _musicUnit = NewDsp(0, 200, 0, "music", true);
        _fftUnit = NewDsp(0, 900, 0, "fft", false);
        _clipUnit = NewDsp(0, 1000, 0, "clipandcopy", true);
        _spectrumToken = _nextHandle++;
        _mixState = GCHandle.Alloc(new object());
        var description = MixDescription("fsound mix", &ProcessMix);
        description.userdata = GCHandle.ToIntPtr(_mixState);
        if (FMOD_System_CreateDSP(_system, in description, out _mixDsp) == OK)
            FMOD_ChannelGroup_AddDSP(master, DspHead, _mixDsp);
    }

    private static void ReleaseMixDsps()
    {
        if (_mixDsp != 0)
        {
            if (FMOD_System_GetMasterChannelGroup(_system, out var master) == OK) FMOD_ChannelGroup_RemoveDSP(master, _mixDsp);
            FMOD_DSP_Release(_mixDsp);
        }
        if (_fftDsp != 0)
        {
            if (FMOD_System_GetMasterChannelGroup(_system, out var master) == OK) FMOD_ChannelGroup_RemoveDSP(master, _fftDsp);
            FMOD_DSP_Release(_fftDsp);
        }
        _mixDsp = _fftDsp = 0;
        if (_mixState.IsAllocated) _mixState.Free();
        _clearUnit = _sfxUnit = _musicUnit = _fftUnit = _clipUnit = null;
    }

    private static DspDescription MixDescription(string name, delegate* unmanaged[Stdcall]<DspState*, uint, DspBuffer*, DspBuffer*, int> process)
    {
        var description = new DspDescription { pluginsdkversion = 204, process = process };
        var bytes = System.Text.Encoding.ASCII.GetBytes(name);
        for (var i = 0; i < Math.Min(bytes.Length, 31); i++) description.name[i] = bytes[i];
        return description;
    }

    private static void CopyThrough(DspBuffer* input, DspBuffer* output, uint length)
    {
        var samples = (int)length * Math.Min(input->numchannels, output->numchannels);
        if (input->buffer != output->buffer)
            new Span<float>(input->buffer, samples).CopyTo(new Span<float>(output->buffer, samples));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static int ProcessMix(DspState* state, uint length, DspBuffer* input, DspBuffer* output)
    {
        CopyThrough(input, output, length);
        DspUnit[] units;
        lock (DspGate) units = _activeUnits;
        if (units.Length == 0 || output->numchannels < 1) return OK;
        RunUnits(units, output, length);
        return OK;
    }

    /// <summary>Converts a float block to 16-bit stereo, runs the units in priority order and converts back.</summary>
    private static void RunUnits(DspUnit[] units, DspBuffer* buffer, uint length)
    {
        var channels = buffer->numchannels;
        var frames = (int)length;
        var scratch = _mixScratch.Length >= frames * 2 ? _mixScratch : _mixScratch = new short[frames * 2];
        var pcm = scratch.AsSpan(0, frames * 2);
        for (var i = 0; i < frames; i++)
        {
            var left = buffer->buffer[i * channels];
            var right = channels > 1 ? buffer->buffer[i * channels + 1] : left;
            pcm[i * 2] = (short)Math.Clamp(left * 32767f, -32768f, 32767f);
            pcm[i * 2 + 1] = (short)Math.Clamp(right * 32767f, -32768f, 32767f);
        }
        foreach (var unit in units)
            if (Callback<Fmod375DspCallback>(unit.Callback) is { } callback) callback(pcm, unit.UserData);
        for (var i = 0; i < frames; i++)
        {
            buffer->buffer[i * channels] = pcm[i * 2] / 32768f;
            if (channels > 1) buffer->buffer[i * channels + 1] = pcm[i * 2 + 1] / 32768f;
        }
    }

    private static readonly object DspGate = new();
    private static DspUnit[] _activeUnits = [];

    private static void RefreshUnits()
    {
        var units = Objects.Values.OfType<DspUnit>()
            .Where(unit => unit.Kind == "user" && unit.Active && unit.Channel is null && unit.Stream is null && unit.Callback != 0)
            .OrderBy(unit => unit.Priority)
            .ToArray();
        lock (DspGate) _activeUnits = units;
        if (_sfxGroup != 0) FMOD_ChannelGroup_SetMute(_sfxGroup, _sfxUnit is { Active: false } ? 1 : 0);
        if (_musicGroup != 0) FMOD_ChannelGroup_SetMute(_musicGroup, _musicUnit is { Active: false } ? 1 : 0);
        if (FMOD_System_GetMasterChannelGroup(_system, out var master) == OK)
            FMOD_ChannelGroup_SetMute(master, _clipUnit is { Active: false } ? 1 : 0);
        if (_fftUnit is { Active: true } && _fftDsp == 0 && FMOD_System_CreateDSPByType(_system, DspType.Fft, out _fftDsp) == OK)
            FMOD_ChannelGroup_AddDSP(master, DspHead, _fftDsp);
        if (_fftDsp != 0) FMOD_DSP_SetBypass(_fftDsp, _fftUnit is { Active: true } ? 0 : 1);
    }

    /// <summary>Runs a unit on one voice (FSOUND_PlaySoundEx's dsp, FSOUND_Stream_CreateDSP).</summary>
    private static void AttachDsp(DspUnit unit, Channel channel)
    {
        unit.Channel = channel;
        if (unit.Voice == 0)
        {
            var self = GCHandle.Alloc(unit);
            var description = MixDescription("fsound unit", &ProcessVoice);
            description.userdata = GCHandle.ToIntPtr(self);
            if (FMOD_System_CreateDSP(_system, in description, out unit.Voice) != OK)
            {
                self.Free();
                return;
            }
        }
        if (channel.Core != 0) FMOD_Channel_AddDSP(channel.Core, DspHead, unit.Voice);
        FMOD_DSP_SetBypass(unit.Voice, unit.Active ? 0 : 1);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static int ProcessVoice(DspState* state, uint length, DspBuffer* input, DspBuffer* output)
    {
        CopyThrough(input, output, length);
        if (FMOD_DSP_GetUserData(state->instance, out var user) != OK || user == 0) return OK;
        if (GCHandle.FromIntPtr(user).Target is DspUnit { Active: true } unit) RunUnits([unit], output, length);
        return OK;
    }

    private static void ReleaseDsp(DspUnit unit)
    {
        if (unit.Voice != 0)
        {
            if (unit.Channel is { Core: not 0 } channel) FMOD_Channel_RemoveDSP(channel.Core, unit.Voice);
            if (FMOD_DSP_GetUserData(unit.Voice, out var user) == OK && user != 0) GCHandle.FromIntPtr(user).Free();
            FMOD_DSP_Release(unit.Voice);
            unit.Voice = 0;
        }
        Objects.Remove(unit.Handle);
    }

    private static int BuiltIn(DspUnit? unit)
    {
        lock (Gate)
        {
            if (!_initialized || unit is null) return Fail(ErrUninitialized);
            _error = ErrNone;
            return unit.Handle;
        }
    }

    public static int FSOUND_DSP_GetClearUnit() => BuiltIn(_clearUnit);
    public static int FSOUND_DSP_GetSFXUnit() => BuiltIn(_sfxUnit);
    public static int FSOUND_DSP_GetMusicUnit() => BuiltIn(_musicUnit);
    public static int FSOUND_DSP_GetFFTUnit() => BuiltIn(_fftUnit);
    public static int FSOUND_DSP_GetClipAndCopyUnit() => BuiltIn(_clipUnit);

    public static int FSOUND_DSP_Create(int callback, int priority, int userdata)
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            var unit = NewDsp(callback, priority, userdata);
            _error = ErrNone;
            return unit.Handle;
        }
    }

    public static void FSOUND_DSP_Free(int unit)
    {
        lock (Gate)
        {
            if (Get<DspUnit>(unit) is { Kind: "user" } dsp)
            {
                ReleaseDsp(dsp);
                RefreshUnits();
            }
            _error = ErrNone;
        }
    }

    public static void FSOUND_DSP_SetActive(int unit, int active)
    {
        lock (Gate)
        {
            if (Get<DspUnit>(unit) is not { } dsp) return;
            dsp.Active = (sbyte)active != 0;
            if (dsp.Voice != 0) FMOD_DSP_SetBypass(dsp.Voice, dsp.Active ? 0 : 1);
            RefreshUnits();
            _error = ErrNone;
        }
    }

    public static int FSOUND_DSP_GetActive(int unit)
    {
        lock (Gate) return Get<DspUnit>(unit) is { Active: true } ? 1 : 0;
    }

    public static void FSOUND_DSP_SetPriority(int unit, int priority)
    {
        lock (Gate)
        {
            if (Get<DspUnit>(unit) is not { } dsp) return;
            dsp.Priority = Math.Max(priority, 0);
            RefreshUnits();
            _error = ErrNone;
        }
    }

    public static int FSOUND_DSP_GetPriority(int unit)
    {
        lock (Gate) return Get<DspUnit>(unit)?.Priority ?? -1;
    }

    public static int FSOUND_DSP_GetBufferLength()
    {
        if (!_initialized) return Fail(ErrUninitialized);
        _error = ErrNone;
        return _blockLength;
    }

    public static int FSOUND_DSP_GetBufferLengthTotal()
    {
        if (!_initialized) return Fail(ErrUninitialized);
        _error = ErrNone;
        return _blockLength * _blockCount;
    }

    public static void FSOUND_DSP_ClearMixBuffer() => _error = ErrNone;

    /// <summary>
    /// Returns a token for the 512-band spectrum (BlitzCS has no raw memory); FSOUND_DSP_ReadSpectrum copies the bands.
    /// </summary>
    public static int FSOUND_DSP_GetSpectrum()
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            _error = ErrNone;
            return _spectrumToken;
        }
    }

    /// <summary>Copies the FFT unit's 512 bands (0..1, left and right averaged) into <paramref name="bands"/>.</summary>
    public static int FSOUND_DSP_ReadSpectrum(Span<float> bands)
    {
        lock (Gate)
        {
            bands.Clear();
            if (_fftDsp == 0 || _fftUnit is not { Active: true }) return 0;
            if (FMOD_DSP_GetParameterData(_fftDsp, 4, out var data, out _, null, 0) != OK || data == 0) return 0;
            // FMOD_DSP_PARAMETER_FFT: int length; int numchannels; float *spectrum[32].
            var length = ((int*)data)[0];
            var channels = ((int*)data)[1];
            var spectrum = (float**)((byte*)data + 8);
            var count = Math.Min(Math.Min(length, 512), bands.Length);
            for (var c = 0; c < channels; c++)
                for (var i = 0; i < count; i++)
                    bands[i] += spectrum[c][i] / channels;
            return count;
        }
    }

    /// <summary>Mixes srcbuffer (described by mode) into destbuffer (16-bit stereo) at freq, vol and pan.</summary>
    public static int FSOUND_DSP_MixBuffers(Span<byte> destbuffer, Span<byte> srcbuffer, int len, int freq, int vol, int pan, int mode)
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            if (len < 0) return Fail(ErrInvalidParam);
            var flags = (uint)mode;
            var bits = (flags & Bits8) != 0 ? 8 : 16;
            var channels = (flags & Stereo) != 0 ? 2 : 1;
            var source = MemoryMarshal.Cast<byte, short>(RawToPcm16(srcbuffer, flags, bits).AsSpan());
            var dest = MemoryMarshal.Cast<byte, short>(destbuffer);
            var frames = Math.Min(len, dest.Length / 2);
            var step = freq / (double)Math.Max(_outputRate, 1);
            var sourceFrames = source.Length / channels;
            var p = pan == StereoPan ? 127.5f : Math.Clamp(pan, 0, 255);
            var left = PanGain(255 - p) * Clamp255(vol) / 255f;
            var right = PanGain(p) * Clamp255(vol) / 255f;
            for (var i = 0; i < frames; i++)
            {
                var at = (int)(i * step);
                if (at >= sourceFrames) break;
                var l = source[at * channels];
                var r = channels == 2 ? source[at * channels + 1] : l;
                dest[i * 2] = (short)Math.Clamp(dest[i * 2] + l * left, short.MinValue, short.MaxValue);
                dest[i * 2 + 1] = (short)Math.Clamp(dest[i * 2 + 1] + r * right, short.MinValue, short.MaxValue);
            }
            return Ok();
        }
    }
}
