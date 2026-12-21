using System.Numerics;
using System.Runtime.InteropServices;
using Blitz3DCS.Audio.Fmod;
using static Blitz3DCS.Audio.Fmod.FmodCore;

namespace Blitz3DCS.Audio;

/// <summary>3D sound, EAX reverb, DirectX 8 effects and recording.</summary>
public static unsafe partial class Fmod375
{
    private static float _dopplerFactor = 1, _distanceFactor = 1, _rolloffFactor = 1;
    private static Vector3 _listenerPosition, _listenerVelocity, _listenerForward = new(0, 0, 1), _listenerUp = new(0, 1, 0);
    private static int _listenerCount = 1, _listenerCurrent;
    private static bool _listenerChanged = true;

    private static Vector3 CoreVelocity(Vector3 velocity) => _dopplerFactor == 0 ? Vector3.Zero : velocity;

    private static void ApplyListener()
    {
        if (!_listenerChanged) return;
        FMOD_System_Set3DNumListeners(_system, Math.Clamp(_listenerCount, 1, 8));
        var velocity = CoreVelocity(_listenerVelocity);
        FMOD_System_Set3DListenerAttributes(_system, Math.Clamp(_listenerCurrent, 0, 7), in _listenerPosition, in velocity,
            in _listenerForward, in _listenerUp);
        _listenerChanged = false;
    }

    public static int FSOUND_3D_SetAttributes(int channel, ReadOnlySpan<byte> pos, ReadOnlySpan<byte> vel)
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            _error = ErrNone;
            if (Resolve(channel) is not { } c) return Fail(ErrInvalidParam);
            c.Position = ReadVector(pos, c.Position);
            c.Velocity = ReadVector(vel, c.Velocity);
            if (c.Core != 0)
            {
                var velocity = CoreVelocity(c.Velocity);
                FMOD_Channel_Set3DAttributes(c.Core, in c.Position, in velocity);
            }
            return 1;
        }
    }

    private static bool Is3D(Channel c) => (c.Sample ?? c.Stream?.Sample) is { } s && (s.Mode & Mode2D) == 0;

    /// <summary>Reads a channel's 3D position and velocity; a 2D voice reports FALSE (measured).</summary>
    public static int FSOUND_3D_GetAttributes(int channel, Span<byte> pos, Span<byte> vel)
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            _error = ErrNone;
            if (Resolve(channel) is not { } c) return Fail(ErrInvalidParam);
            if (!Is3D(c)) return 0;
            WriteVector(pos, c.Position);
            WriteVector(vel, c.Velocity);
            return 1;
        }
    }

    public static int FSOUND_3D_SetMinMaxDistance(int channel, float min, float max) => ForChannel(channel, c =>
    {
        if (min < 0 || max < min) return Fail(ErrInvalidParam);
        c.MinDistance = min;
        c.MaxDistance = max;
        if (c.Core != 0) FMOD_Channel_Set3DMinMaxDistance(c.Core, min, max);
        return 1;
    });

    public static int FSOUND_3D_GetMinMaxDistance(int channel, Span<byte> min, Span<byte> max)
    {
        lock (Gate)
        {
            if (ChannelFor(channel) is not { } c) return 0;
            WriteFloat(min, c.MinDistance);
            WriteFloat(max, c.MaxDistance);
            return 1;
        }
    }

    public static void FSOUND_3D_Listener_SetAttributes(ReadOnlySpan<byte> pos, ReadOnlySpan<byte> vel, float fx, float fy, float fz, float tx, float ty, float tz)
    {
        lock (Gate)
        {
            _listenerPosition = ReadVector(pos, _listenerPosition);
            _listenerVelocity = ReadVector(vel, _listenerVelocity);
            _listenerForward = new Vector3(fx, fy, fz);
            _listenerUp = new Vector3(tx, ty, tz);
            _listenerChanged = true;
            _error = ErrNone;
        }
    }

    public static void FSOUND_3D_Listener_GetAttributes(Span<byte> pos, Span<byte> vel, Span<byte> fx, Span<byte> fy, Span<byte> fz,
        Span<byte> tx, Span<byte> ty, Span<byte> tz)
    {
        lock (Gate)
        {
            WriteVector(pos, _listenerPosition);
            WriteVector(vel, _listenerVelocity);
            WriteFloat(fx, _listenerForward.X);
            WriteFloat(fy, _listenerForward.Y);
            WriteFloat(fz, _listenerForward.Z);
            WriteFloat(tx, _listenerUp.X);
            WriteFloat(ty, _listenerUp.Y);
            WriteFloat(tz, _listenerUp.Z);
            _error = ErrNone;
        }
    }

    public static void FSOUND_3D_Listener_SetCurrent(int current, int numlisteners)
    {
        lock (Gate)
        {
            _listenerCurrent = current;
            _listenerCount = numlisteners;
            _listenerChanged = true;
            _error = ErrNone;
        }
    }

    private static void Apply3DSettings()
    {
        // FMOD Core 2.04 skips updating cached per-channel Doppler pitch when dopplerScale == 0.
        // Keep Core's dopplerScale positive and zero the velocities sent to Core instead, while
        // keeping the caller's real velocities intact for GetAttributes and later factor changes.
        if (_initialized) FMOD_System_Set3DSettings(_system, _dopplerFactor == 0 ? 1f : _dopplerFactor, _distanceFactor, _rolloffFactor);
        _error = ErrNone;
    }

    private static void SyncCoreVelocities()
    {
        if (!_initialized) return;
        _listenerChanged = true;
        foreach (var channel in _channels)
        {
            if (channel.Core == 0 || !Is3D(channel)) continue;
            var velocity = CoreVelocity(channel.Velocity);
            FMOD_Channel_Set3DAttributes(channel.Core, in channel.Position, in velocity);
        }
    }

    public static void FSOUND_3D_SetDistanceFactor(float scale)
    {
        lock (Gate)
        {
            _distanceFactor = scale > 0 ? scale : _distanceFactor;
            Apply3DSettings();
        }
    }

    public static void FSOUND_3D_SetDopplerFactor(float scale)
    {
        lock (Gate)
        {
            var next = Math.Max(scale, 0);
            var crossedZero = (_dopplerFactor == 0) != (next == 0);
            _dopplerFactor = next;
            Apply3DSettings();
            if (crossedZero) SyncCoreVelocities();
        }
    }

    public static void FSOUND_3D_SetRolloffFactor(float scale)
    {
        lock (Gate)
        {
            _rolloffFactor = Math.Max(scale, 0);
            Apply3DSettings();
        }
    }

    // ---- EAX reverb: FSOUND_REVERB_PROPERTIES and FSOUND_REVERB_CHANNELPROPERTIES are kept and mapped onto Core reverb 0.

    private static readonly byte[] ReverbProperties = new byte[4 * 30];
    private static readonly Dictionary<int, byte[]> ChannelReverb = [];

    public static int FSOUND_Reverb_SetProperties(ReadOnlySpan<byte> prop)
    {
        lock (Gate)
        {
            var length = Math.Min(prop.Length, ReverbProperties.Length);
            prop[..length].CopyTo(ReverbProperties);
            if (_initialized && length >= 4 * 29) FMOD_System_SetReverbProperties(_system, 0, CoreReverb(ReverbProperties));
            return Ok();
        }
    }

    public static int FSOUND_Reverb_GetProperties(Span<byte> prop)
    {
        lock (Gate)
        {
            ReverbProperties.AsSpan(0, Math.Min(prop.Length, ReverbProperties.Length)).CopyTo(prop);
            return Ok();
        }
    }

    /// <summary>
    /// Maps FSOUND_REVERB_PROPERTIES (EAX 3: Environment, EnvSize, EnvDiffusion, Room, RoomHF, RoomLF, DecayTime,
    /// DecayHFRatio, DecayLFRatio, Reflections, ReflectionsDelay, ReflectionsPan[3], Reverb, ReverbDelay, ReverbPan[3],
    /// EchoTime, EchoDepth, ModulationTime, ModulationDepth, AirAbsorptionHF, HFReference, LFReference,
    /// RoomRolloffFactor, Diffusion, Density, Flags) to Core's SFX reverb.
    /// </summary>
    private static FmodCore.ReverbProperties CoreReverb(ReadOnlySpan<byte> p)
    {
        var fields = MemoryMarshal.Cast<byte, int>(p[..(29 * 4)]).ToArray();
        int I(int field) => fields[field];
        float F(int field) => BitConverter.Int32BitsToSingle(fields[field]);
        var room = I(3);
        var roomHf = I(4);
        var roomLf = I(5);
        return new FmodCore.ReverbProperties
        {
            DecayTime = Math.Clamp(F(6) * 1000, 100, 20000),
            EarlyDelay = Math.Clamp(F(10) * 1000, 0, 300),
            LateDelay = Math.Clamp(F(15) * 1000, 0, 100),
            HFReference = Math.Clamp(F(24), 20, 20000),
            HFDecayRatio = Math.Clamp(F(7) * 100, 10, 100),
            Diffusion = Math.Clamp(F(27), 0, 100),
            Density = Math.Clamp(F(28), 0, 100),
            LowShelfFrequency = Math.Clamp(F(25), 20, 1000),
            LowShelfGain = Math.Clamp(roomLf / 100f, -36, 12),
            HighCut = Math.Clamp(roomHf >= 0 ? 20000 : F(24) * MathF.Pow(10, roomHf / 2000f), 20, 20000),
            EarlyLateMix = Math.Clamp(50 + (I(9) - I(14)) / 200f, 0, 100),
            WetLevel = room <= -10000 ? -80 : Math.Clamp(room / 100f, -80, 20),
        };
    }

    /// <summary>Keeps FSOUND_REVERB_CHANNELPROPERTIES; its Room field (dB/100) sets the voice's send to Core reverb 0.</summary>
    public static int FSOUND_Reverb_SetChannelProperties(int channel, ReadOnlySpan<byte> prop)
    {
        var stored = prop.ToArray();
        return ForChannel(channel, c =>
        {
            ChannelReverb[c.Index] = stored;
            if (c.Core != 0 && stored.Length >= 12)
            {
                var room = BitConverter.ToInt32(stored, 8);
                FMOD_Channel_SetReverbProperties(c.Core, 0, room <= -10000 ? 0 : MathF.Pow(10, room / 2000f));
            }
            return 1;
        });
    }

    public static int FSOUND_Reverb_GetChannelProperties(int channel, Span<byte> prop)
    {
        lock (Gate)
        {
            if (ChannelFor(channel) is not { } c) return 0;
            prop.Clear();
            if (ChannelReverb.TryGetValue(c.Index, out var stored)) stored.AsSpan(0, Math.Min(stored.Length, prop.Length)).CopyTo(prop);
            return 1;
        }
    }

    // ---- DirectX 8 effects: FSOUND_FX_Enable maps each effect onto a Core DSP of the voice.

    internal sealed class Fx
    {
        public int Id;
        public int Type;
        public nint Dsp;
        public Channel Channel = null!;
        public void Detach()
        {
            if (Channel.Core != 0 && Dsp != 0) FMOD_Channel_RemoveDSP(Channel.Core, Dsp);
            if (Dsp != 0) FMOD_DSP_Release(Dsp);
            Dsp = 0;
        }
    }

    private static readonly Dictionary<int, Fx> Effects = [];
    private static int _nextFx;

    /// <summary>
    /// Enables an effect on a voice started paused from a sample loaded with FSOUND_ENABLEFX. The original needs
    /// DirectSound, so the no-sound outputs refuse every effect with FMOD_ERR_INVALID_PARAM (measured).
    /// </summary>
    public static int FSOUND_FX_Enable(int channel, int fxtype)
    {
        lock (Gate)
        {
            if (!_initialized) { _error = ErrUninitialized; return -1; }
            if (NoSoundOutput || fxtype is < 0 or > 8 || Resolve(channel) is not { FxAllowed: true, Core: not 0 } c)
            {
                _error = ErrInvalidParam;
                return -1;
            }
            var type = fxtype switch
            {
                0 => DspType.Chorus,
                1 => DspType.Compressor,
                2 => DspType.Distortion,
                3 => DspType.Echo,
                4 => DspType.Flange,
                5 => DspType.Tremolo,
                6 or 8 => DspType.SfxReverb,
                _ => DspType.ParamEq,
            };
            if (FMOD_System_CreateDSPByType(_system, type, out var dsp) != OK) { _error = ErrInvalidParam; return -1; }
            FMOD_Channel_AddDSP(c.Core, DspHead, dsp);
            var fx = new Fx { Id = _nextFx++, Type = fxtype, Dsp = dsp, Channel = c };
            Effects[fx.Id] = fx;
            c.Effects.Add(fx);
            _error = ErrNone;
            return fx.Id;
        }
    }

    public static int FSOUND_FX_Disable(int channel) => ForChannel(channel, c =>
    {
        foreach (var fx in c.Effects)
        {
            fx.Detach();
            Effects.Remove(fx.Id);
        }
        c.Effects.Clear();
        return 1;
    });

    private static int FxCall(int fxid, int type, Action<nint> set, bool invalidIsTrue = false)
    {
        lock (Gate)
        {
            if (!Effects.TryGetValue(fxid, out var fx) || fx.Type != type || fx.Dsp == 0)
                return invalidIsTrue ? Ok() : Fail(ErrInvalidParam);
            set(fx.Dsp);
            return Ok();
        }
    }

    /// <summary>The original answers TRUE for a chorus call on an effect id that does not exist (measured).</summary>
    public static int FSOUND_FX_SetChorus(int fxid, float WetDryMix, float Depth, float Feedback, float Frequency, int Waveform, float Delay, int Phase) =>
        FxCall(fxid, 0, dsp =>
        {
            FMOD_DSP_SetParameterFloat(dsp, 0, Math.Clamp(WetDryMix, 0, 100));
            FMOD_DSP_SetParameterFloat(dsp, 1, Math.Clamp(Frequency, 0, 20));
            FMOD_DSP_SetParameterFloat(dsp, 2, Math.Clamp(Depth, 0, 100));
        }, invalidIsTrue: true);

    public static int FSOUND_FX_SetCompressor(int fxid, float Gain, float Attack, float Release, float Threshold, float Ratio, float Predelay) =>
        FxCall(fxid, 1, dsp =>
        {
            FMOD_DSP_SetParameterFloat(dsp, 0, Math.Clamp(Threshold, -60, 0));
            FMOD_DSP_SetParameterFloat(dsp, 1, Math.Clamp(Ratio, 1, 50));
            FMOD_DSP_SetParameterFloat(dsp, 2, Math.Clamp(Attack, 0.1f, 500));
            FMOD_DSP_SetParameterFloat(dsp, 3, Math.Clamp(Release, 10, 5000));
            FMOD_DSP_SetParameterFloat(dsp, 4, Math.Clamp(Gain, -30, 30));
        });

    public static int FSOUND_FX_SetDistortion(int fxid, float Gain, float Edge, float PostEQCenterFrequency, float PostEQBandwidth, float PreLowpassCutoff) =>
        FxCall(fxid, 2, dsp => FMOD_DSP_SetParameterFloat(dsp, 0, Math.Clamp(Edge / 100f, 0, 1)));

    public static int FSOUND_FX_SetEcho(int fxid, float WetDryMix, float Feedback, float LeftDelay, float RightDelay, int PanDelay) =>
        FxCall(fxid, 3, dsp =>
        {
            FMOD_DSP_SetParameterFloat(dsp, 0, Math.Clamp((LeftDelay + RightDelay) / 2, 10, 5000));
            FMOD_DSP_SetParameterFloat(dsp, 1, Math.Clamp(Feedback, 0, 100));
            FMOD_DSP_SetParameterFloat(dsp, 3, WetDryMix <= 0 ? -80 : Math.Clamp(20 * MathF.Log10(WetDryMix / 100f), -80, 10));
        });

    public static int FSOUND_FX_SetFlanger(int fxid, float WetDryMix, float Depth, float Feedback, float Frequency, int Waveform, float Delay, int Phase) =>
        FxCall(fxid, 4, dsp =>
        {
            FMOD_DSP_SetParameterFloat(dsp, 0, Math.Clamp(WetDryMix, 0, 100));
            FMOD_DSP_SetParameterFloat(dsp, 1, Math.Clamp(Depth / 100f, 0.01f, 1));
            FMOD_DSP_SetParameterFloat(dsp, 2, Math.Clamp(Frequency, 0, 20));
        });

    public static int FSOUND_FX_SetGargle(int fxid, int RateHz, int WaveShape) =>
        FxCall(fxid, 5, dsp =>
        {
            FMOD_DSP_SetParameterFloat(dsp, 0, Math.Clamp(RateHz, 1, 1000));
            FMOD_DSP_SetParameterFloat(dsp, 1, 1);
            FMOD_DSP_SetParameterFloat(dsp, 2, WaveShape == 1 ? 1 : 0);
        });

    public static int FSOUND_FX_SetI3DL2Reverb(int fxid, int Room, int RoomHF, float RoomRolloffFactor, float DecayTime, float DecayHFRatio,
        int Reflections, float ReflectionsDelay, int Reverb, float ReverbDelay, float Diffusion, float Density, float HFReference) =>
        FxCall(fxid, 6, dsp =>
        {
            FMOD_DSP_SetParameterFloat(dsp, 0, Math.Clamp(DecayTime * 1000, 100, 20000));
            FMOD_DSP_SetParameterFloat(dsp, 1, Math.Clamp(ReflectionsDelay * 1000, 0, 300));
            FMOD_DSP_SetParameterFloat(dsp, 2, Math.Clamp(ReverbDelay * 1000, 0, 100));
            FMOD_DSP_SetParameterFloat(dsp, 3, Math.Clamp(HFReference, 20, 20000));
            FMOD_DSP_SetParameterFloat(dsp, 4, Math.Clamp(DecayHFRatio * 100, 10, 100));
            FMOD_DSP_SetParameterFloat(dsp, 5, Math.Clamp(Diffusion, 0, 100));
            FMOD_DSP_SetParameterFloat(dsp, 6, Math.Clamp(Density, 0, 100));
            FMOD_DSP_SetParameterFloat(dsp, 11, Room <= -10000 ? -80 : Math.Clamp(Room / 100f, -80, 20));
        });

    public static int FSOUND_FX_SetParamEQ(int fxid, float Center, float Bandwidth, float Gain) =>
        FxCall(fxid, 7, dsp =>
        {
            FMOD_DSP_SetParameterFloat(dsp, 0, Math.Clamp(Center, 20, 22000));
            FMOD_DSP_SetParameterFloat(dsp, 1, Math.Clamp(Bandwidth / 12f, 0.2f, 5));
            FMOD_DSP_SetParameterFloat(dsp, 2, MathF.Pow(10, Math.Clamp(Gain, -15, 15) / 20));
        });

    public static int FSOUND_FX_SetWavesReverb(int fxid, float InGain, float ReverbMix, float ReverbTime, float HighFreqRTRatio) =>
        FxCall(fxid, 8, dsp =>
        {
            FMOD_DSP_SetParameterFloat(dsp, 0, Math.Clamp(ReverbTime, 100, 20000));
            FMOD_DSP_SetParameterFloat(dsp, 4, Math.Clamp(HighFreqRTRatio * 100, 10, 100));
            FMOD_DSP_SetParameterFloat(dsp, 11, Math.Clamp(ReverbMix, -80, 20));
        });

    // ---- Recording through Core's record drivers.

    private static int _recordDriver = -1;
    private static Sample? _recording;

    public static int FSOUND_Record_GetNumDrivers()
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            _error = ErrNone;
            if (NoSoundOutput) return 1;
            return FMOD_System_GetRecordNumDrivers(_system, out var drivers, out _) == OK ? drivers : 0;
        }
    }

    public static string? FSOUND_Record_GetDriverName(int id)
    {
        lock (Gate)
        {
            if (!_initialized) { _error = ErrUninitialized; return null; }
            if (id < 0 || id >= FSOUND_Record_GetNumDrivers()) { _error = ErrInvalidParam; return null; }
            _error = ErrNone;
            return NoSoundOutput ? "No Sound Driver" : CoreName(id, record: true);
        }
    }

    public static int FSOUND_Record_SetDriver(int outputtype)
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            if (NoSoundOutput || outputtype < 0 || outputtype >= FSOUND_Record_GetNumDrivers()) return Fail(ErrRecord);
            _recordDriver = outputtype;
            return Ok();
        }
    }

    public static int FSOUND_Record_GetDriver() => _recordDriver;

    public static int FSOUND_Record_StartSample(int sptr, int loop)
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            if (NoSoundOutput) return Fail(ErrRecord);
            if (Get<Sample>(sptr) is not { Sound: not 0 } sample) return Fail(ErrInvalidParam);
            if (FMOD_System_RecordStart(_system, Math.Max(_recordDriver, 0), sample.Sound, (sbyte)loop != 0 ? 1 : 0) != OK) return Fail(ErrRecord);
            _recording = sample;
            return Ok();
        }
    }

    public static int FSOUND_Record_Stop()
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            if (_recording is not null) FMOD_System_RecordStop(_system, Math.Max(_recordDriver, 0));
            _recording = null;
            return Ok();
        }
    }

    public static int FSOUND_Record_GetPosition()
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            _error = ErrNone;
            return _recording is not null && FMOD_System_GetRecordPosition(_system, Math.Max(_recordDriver, 0), out var position) == OK
                ? (int)position
                : 0;
        }
    }
}
