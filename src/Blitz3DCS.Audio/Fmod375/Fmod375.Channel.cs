using System.Numerics;
using static Blitz3DCS.Audio.Fmod.FmodCore;

namespace Blitz3DCS.Audio;

/// <summary>
/// Channels as fmod.dll 3.75 numbers them: a handle is serial &lt;&lt; 12 | index, the serial grows on every play
/// and stop, and an index below 4096 addresses the channel whatever its serial. After the software channels
/// come 16 slots the original keeps for hardware voices: they hold settings but cannot play.
/// </summary>
public static unsafe partial class Fmod375
{
    internal sealed class Channel(int index)
    {
        public readonly int Index = index;
        public int Serial;
        public nint Core;
        public Sample? Sample;
        public Stream? Stream;
        public int Volume, Pan, Frequency, Priority;
        public bool VolumeAbsolute;
        public int LoopMode;
        public bool Mute, Paused, Reserved, Surround, Playing;
        public Vector3 Position, Velocity;
        public float MinDistance = 1, MaxDistance = 1_000_000;
        public readonly List<Fx> Effects = [];
        public bool FxAllowed;
        public int Handle => (Serial << 12) | Index;
    }

    private static Channel[] _channels = [];
    private static int _nextFree = -1;

    private static bool IsDead(Channel channel) => channel.Index >= _maxChannels;

    /// <summary>Resolves a channel argument (index or handle), setting FMOD_ERR_INVALID_PARAM when it names nothing.</summary>
    private static Channel? Resolve(int id)
    {
        if (id < 0) return null;
        var index = id & 0xFFF;
        if (index >= _channels.Length) return null;
        var channel = _channels[index];
        if (id >= 0x1000 && (id >> 12) != channel.Serial) return null;
        return channel;
    }

    /// <summary>The common start of a channel call: Init, then the argument, then FSOUND_ALL fan-out.</summary>
    private static int ForChannel(int id, Func<Channel, int> action, bool includeDead = true)
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            _error = ErrNone;
            if (id == All)
            {
                var result = 1;
                var count = includeDead ? _channels.Length : _maxChannels;
                for (var i = 0; i < count; i++)
                {
                    _error = ErrNone;
                    result = action(_channels[i]);
                }
                return result;
            }
            PollChannels();
            if (Resolve(id) is not { } channel) return Fail(ErrInvalidParam);
            return action(channel);
        }
    }

    /// <summary>For calls with bank parameters (no lambdas over spans): Init and argument checks under the lock.</summary>
    private static Channel? ChannelFor(int id)
    {
        if (!_initialized) { _error = ErrUninitialized; return null; }
        _error = ErrNone;
        PollChannels();
        var channel = Resolve(id);
        if (channel is null) _error = ErrInvalidParam;
        return channel;
    }

    private static int ChannelValue(int id, Func<Channel, int> read)
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            _error = ErrNone;
            PollChannels();
            if (Resolve(id) is not { } channel) return Fail(ErrInvalidParam);
            return read(channel);
        }
    }

    /// <summary>Marks channels whose Core voice ended as stopped.</summary>
    private static void PollChannels()
    {
        foreach (var channel in _channels)
        {
            if (!channel.Playing || channel.Core == 0) continue;
            if (FMOD_Channel_IsPlaying(channel.Core, out var playing) == OK && playing != 0) continue;
            channel.Playing = false;
            channel.Core = 0;
            if (channel.Stream is { } stream) StreamEnded(stream);
        }
    }

    private static void StopChannel(Channel channel)
    {
        if (channel.Core != 0)
        {
            foreach (var fx in channel.Effects) fx.Detach();
            FMOD_Channel_Stop(channel.Core);
        }
        channel.Core = 0;
        channel.Playing = false;
        channel.Sample = null;
        channel.Stream = null;
        channel.Effects.Clear();
        channel.Priority = 0;
        channel.Serial++;
    }

    /// <summary>Picks the channel FSOUND_FREE plays on: the next idle one after the last pick, else the lowest priority.</summary>
    private static Channel? FreeChannel()
    {
        Channel? best = null;
        for (var step = 1; step <= _maxChannels; step++)
        {
            var channel = _channels[(_nextFree + step + _maxChannels) % _maxChannels];
            if (channel.Reserved) continue;
            if (!channel.Playing) return channel;
            if (best is null || channel.Priority < best.Priority) best = channel;
        }
        return best;
    }

    private static readonly Random Variation = new(1);

    /// <summary>Starts a sample or stream voice on the channel the argument names, as FSOUND_PlaySoundEx does.</summary>
    private static int StartVoice(int id, nint sound, Sample? sample, Stream? stream, DspUnit? dsp, bool paused)
    {
        if (!_initialized) { _error = ErrUninitialized; return -1; }
        PollChannels();
        if (id == All)
        {
            var last = -1;
            for (var i = 0; i < _maxChannels; i++)
                if (!_channels[i].Reserved) last = StartVoiceOn(_channels[i], sound, sample, stream, dsp, paused);
            return last;
        }
        Channel? channel;
        if (id == Free)
        {
            channel = FreeChannel();
            if (channel is null) { _error = ErrChannelAlloc; return -1; }
            _nextFree = channel.Index;
        }
        else
        {
            var index = id & 0xFFF;
            if (id < 0 || index >= _maxChannels) { _error = ErrInvalidParam; return -1; }
            channel = _channels[index];
        }
        return StartVoiceOn(channel, sound, sample, stream, dsp, paused);
    }

    private static int StartVoiceOn(Channel channel, nint sound, Sample? sample, Stream? stream, DspUnit? dsp, bool paused)
    {
        if (channel.Core != 0)
        {
            foreach (var fx in channel.Effects) fx.Detach();
            FMOD_Channel_Stop(channel.Core);
            if (channel.Stream is { } previous && previous != stream) StreamEnded(previous);
        }
        channel.Effects.Clear();
        channel.Serial++;
        channel.Sample = sample;
        channel.Stream = stream;
        var defaults = sample ?? stream!.Sample;
        channel.Volume = Clamp255(defaults.DefVol + (defaults.VarVol > 0 ? Variation.Next(-defaults.VarVol, defaults.VarVol + 1) : 0));
        channel.VolumeAbsolute = false;
        channel.Pan = defaults.DefPan == StereoPan
            ? StereoPan
            : Clamp255(defaults.DefPan + (defaults.VarPan > 0 ? Variation.Next(-defaults.VarPan, defaults.VarPan + 1) : 0));
        channel.Frequency = defaults.DefFreq + (defaults.VarFreq > 0 ? Variation.Next(-defaults.VarFreq, defaults.VarFreq + 1) : 0);
        channel.Priority = defaults.DefPri;
        channel.LoopMode = (int)LoopBits(defaults.Mode);
        channel.Paused = paused;
        channel.Mute = false;
        channel.Surround = false;
        channel.FxAllowed = paused && (defaults.Mode & EnableFx) != 0;
        channel.Playing = true;
        var group = stream is null || stream.Song is null ? _sfxGroup : _musicGroup;
        if (FMOD_System_PlaySound(_system, sound, group, 1, out var core) != OK)
        {
            channel.Playing = false;
            _error = ErrPlay;
            return -1;
        }
        channel.Core = core;
        if (FMOD_Channel_GetDSP(core, DspHead, out var head) == OK) FMOD_DSP_SetMeteringEnabled(head, 0, 1);
        FMOD_Channel_SetVolumeRamp(core, 1);
        if ((defaults.Mode & Mode2D) == 0)
        {
            var velocity = CoreVelocity(channel.Velocity);
            FMOD_Channel_Set3DAttributes(core, in channel.Position, in velocity);
            FMOD_Channel_Set3DMinMaxDistance(core, defaults.MinDistance, defaults.MaxDistance);
            channel.MinDistance = defaults.MinDistance;
            channel.MaxDistance = defaults.MaxDistance;
        }
        ApplyFrequency(channel);
        ApplyMix(channel);
        if (dsp is not null) AttachDsp(dsp, channel);
        if (!paused) FMOD_Channel_SetPaused(core, 0);
        _error = ErrNone;
        return channel.Handle;
    }

    /// <summary>fmod 3.75 pans with gains ⌊√(256·x)⌋/256 for x = 255 − pan (left) and pan (right).</summary>
    private static float PanGain(float x) => MathF.Floor(MathF.Sqrt(256 * Math.Clamp(x, 0, 255))) / 256f;

    private static void ApplyMix(Channel channel)
    {
        if (channel.Core == 0) return;
        FMOD_Channel_SetVolume(channel.Core, channel.Volume / 255f);
        FMOD_Channel_SetMute(channel.Core, channel.Mute ? 1 : 0);
        var inputs = channel.Sample?.Channels ?? channel.Stream?.Sample.Channels ?? 1;
        float left, right;
        if (channel.Pan == StereoPan)
        {
            left = right = 255 / 256f;
        }
        else
        {
            var pan = 127.5f + (Math.Clamp(channel.Pan, 0, 255) - 127.5f) * _panSeparation;
            left = PanGain(255 - pan);
            right = PanGain(pan);
            if (inputs == 2)
            {
                // A stereo voice pans like a balance control: the louder side stays at full level.
                var scale = 255 / 256f / Math.Max(left, right);
                left *= scale;
                right *= scale;
            }
        }
        if (channel.Surround) right = -right;
        var matrix = stackalloc float[4];
        if (inputs == 2)
        {
            matrix[0] = left; matrix[1] = 0;
            matrix[2] = 0; matrix[3] = right;
        }
        else
        {
            matrix[0] = left;
            matrix[1] = right;
        }
        FMOD_Channel_SetMixMatrix(channel.Core, matrix, 2, inputs, inputs);
    }

    private static void ApplyFrequency(Channel channel)
    {
        if (channel.Core != 0) FMOD_Channel_SetFrequency(channel.Core, channel.Frequency);
    }

    private static void ApplyLoop(Channel channel)
    {
        if (channel.Core == 0) return;
        var mode = (uint)channel.LoopMode;
        FMOD_Channel_SetMode(channel.Core, CoreLoop(mode));
        if ((mode & (LoopNormal | LoopBidi)) != 0) FMOD_Channel_SetLoopCount(channel.Core, -1);
    }

    public static int FSOUND_PlaySound(int channel, int sptr) => FSOUND_PlaySoundEx(channel, sptr, 0, 0);

    public static int FSOUND_PlaySoundEx(int channel, int sptr, int dsp, int startpaused)
    {
        lock (Gate)
        {
            if (!_initialized) { _error = ErrUninitialized; return -1; }
            if (Get<Sample>(sptr) is not { Sound: not 0 } sample) { _error = ErrInvalidParam; return -1; }
            return StartVoice(channel, sample.Sound, sample, null, Get<DspUnit>(dsp), (sbyte)startpaused != 0);
        }
    }

    public static int FSOUND_StopSound(int channel) => ForChannel(channel, c =>
    {
        if (IsDead(c)) return Fail(ErrMediaPlayer);
        StopChannel(c);
        return 1;
    });

    public static int FSOUND_IsPlaying(int channel) => ChannelValue(channel, c => IsDead(c) ? Fail(ErrMediaPlayer) : c.Playing ? 1 : 0);

    public static int FSOUND_SetVolume(int channel, int vol) => ForChannel(channel, c =>
    {
        c.Volume = Clamp255(vol);
        c.VolumeAbsolute = false;
        if (IsDead(c)) return Fail(ErrMediaPlayer);
        ApplyMix(c);
        return 1;
    });

    public static int FSOUND_SetVolumeAbsolute(int channel, int vol) => ForChannel(channel, c =>
    {
        c.Volume = Clamp255(vol);
        c.VolumeAbsolute = true;
        ApplyMix(c);
        return 1;
    });

    public static int FSOUND_GetVolume(int channel) => ChannelValue(channel, c => c.Volume);

    public static int FSOUND_SetPan(int channel, int pan) => ForChannel(channel, c =>
    {
        c.Pan = pan == StereoPan ? StereoPan : Clamp255(pan);
        if (IsDead(c)) return Fail(ErrMediaPlayer);
        ApplyMix(c);
        return 1;
    });

    public static int FSOUND_GetPan(int channel) => ChannelValue(channel, c => c.Pan);

    public static int FSOUND_SetSurround(int channel, int surround) => ForChannel(channel, c =>
    {
        c.Surround = (sbyte)surround != 0;
        ApplyMix(c);
        return 1;
    });

    public static int FSOUND_GetSurround(int channel) => ChannelValue(channel, c => c.Surround ? 1 : 0);

    public static int FSOUND_SetFrequency(int channel, int freq) => ForChannel(channel, c =>
    {
        c.Frequency = freq;
        ApplyFrequency(c);
        return 1;
    });

    /// <summary>Undocumented export of fmod.dll 3.75; it sets the frequency like FSOUND_SetFrequency.</summary>
    public static int FSOUND_SetFrequencyEx(int channel, int freq) => FSOUND_SetFrequency(channel, freq);

    public static int FSOUND_GetFrequency(int channel) => ChannelValue(channel, c => c.Frequency);

    public static int FSOUND_SetPaused(int channel, int paused) => ForChannel(channel, c =>
    {
        c.Paused = (sbyte)paused != 0;
        if (IsDead(c)) return Fail(ErrMediaPlayer);
        if (c.Core != 0) FMOD_Channel_SetPaused(c.Core, c.Paused ? 1 : 0);
        return 1;
    });

    public static int FSOUND_GetPaused(int channel) => ChannelValue(channel, c => c.Paused ? 1 : 0);

    public static int FSOUND_SetMute(int channel, int mute) => ForChannel(channel, c =>
    {
        c.Mute = (sbyte)mute != 0;
        if (IsDead(c)) { _error = ErrMediaPlayer; return 1; }
        ApplyMix(c);
        return 1;
    }, includeDead: false);

    public static int FSOUND_GetMute(int channel) => ChannelValue(channel, c => c.Mute ? 1 : 0);

    public static int FSOUND_SetPriority(int channel, int priority) => ForChannel(channel, c =>
    {
        c.Priority = priority;
        return 1;
    });

    public static int FSOUND_GetPriority(int channel) => ChannelValue(channel, c => c.Priority);

    public static int FSOUND_SetReserved(int channel, int reserved) => ForChannel(channel, c =>
    {
        c.Reserved = (sbyte)reserved != 0;
        return 1;
    });

    public static int FSOUND_GetReserved(int channel) => ChannelValue(channel, c => c.Reserved ? 1 : 0);

    public static int FSOUND_SetLoopMode(int channel, int loopmode) => ForChannel(channel, c =>
    {
        c.LoopMode = loopmode;
        ApplyLoop(c);
        return 1;
    });

    public static int FSOUND_GetLoopMode(int channel) => ChannelValue(channel, c => c.LoopMode);

    private static int VoiceLength(Channel c) => c.Sample?.Length ?? c.Stream?.Length ?? 0;

    public static int FSOUND_SetCurrentPosition(int channel, int offset) => ForChannel(channel, c =>
    {
        if (IsDead(c) || (uint)offset >= (uint)Math.Max(VoiceLength(c), 0)) return Fail(ErrInvalidParam);
        if (c.Core != 0) FMOD_Channel_SetPosition(c.Core, (uint)offset, TimeUnitPcm);
        return 1;
    });

    /// <summary>A stream voice plays the stream's ring buffer: its position is in that buffer, counted from the play or seek.</summary>
    public static int FSOUND_GetCurrentPosition(int channel) => ChannelValue(channel, c =>
    {
        if (c.Core == 0 || FMOD_Channel_GetPosition(c.Core, out var position, TimeUnitPcm) != OK) return 0;
        if (c.Stream is not { } stream) return (int)position;
        PollStreams();
        return (int)(stream.Played % Math.Max(stream.Sample.Length, 1));
    });

    public static int FSOUND_GetCurrentSample(int channel) => ChannelValue(channel, c =>
        c.Playing ? c.Sample?.Handle ?? c.Stream?.Sample.Handle ?? 0 : 0);

    public static int FSOUND_GetNumSubChannels(int channel) => ChannelValue(channel, _ => 1);

    public static int FSOUND_GetSubChannel(int channel, int subchannel) =>
        ChannelValue(channel, c => subchannel == 0 ? (channel >= 0x1000 ? channel : c.Index) : Fail(ErrInvalidParam));

    /// <summary>The voice's peak output levels over the last mixed block, 0..1 per side.</summary>
    public static int FSOUND_GetCurrentLevels(int channel, Span<byte> l, Span<byte> r)
    {
        lock (Gate)
        {
            if (!_initialized) return Fail(ErrUninitialized);
            _error = ErrNone;
            if (Resolve(channel) is not { } c) return Fail(ErrInvalidParam);
            var (left, right) = Levels(c);
            WriteFloat(l, left);
            WriteFloat(r, right);
            return 1;
        }
    }

    private static (float Left, float Right) ChannelGains(Channel c)
    {
        if (!c.Playing || c.Mute) return (0, 0);
        var inputs = c.Sample?.Channels ?? c.Stream?.Sample.Channels ?? 1;
        float left, right;
        if (c.Pan == StereoPan)
        {
            left = right = 1f;
        }
        else
        {
            var effectivePan = c.Pan;
            if (c.Core != 0 && Is3D(c) && inputs == 1
                && FMOD_Channel_GetDSP(c.Core, DspHead, out var head) == OK
                && FMOD_DSP_GetMeteringInfo(head, null, out var info) == OK && info.numsamples > 0)
                effectivePan = 128;
            var pan = effectivePan == 128 ? 127.5f : 127.5f + (Math.Clamp(effectivePan, 0, 255) - 127.5f) * _panSeparation;
            left = PanGain(255 - pan) * (256f / 255f);
            right = PanGain(pan) * (256f / 255f);
            if (inputs == 2)
            {
                var max = Math.Max(left, right);
                if (max > 0) { left /= max; right /= max; }
            }
        }
        var volScale = (c.Volume / 255f) * (c.VolumeAbsolute ? 1f : _sfxVolume / 255f);
        if (c.Core != 0 && Is3D(c) && FMOD_Channel_GetAudibility(c.Core, out var audibility) == OK)
        {
            var baseScale = Math.Max(0.0001f, (c.Volume / 255f) * (c.VolumeAbsolute ? 1f : _sfxVolume / 255f));
            volScale *= Math.Clamp(audibility / baseScale, 0f, 1f);
        }
        return (left * volScale, right * volScale);
    }

    public static int FSOUND_GetAmplitude(int channel) => ChannelValue(channel, c =>
    {
        if (IsDead(c)) return Fail(ErrMediaPlayer);
        if (!c.Playing || c.Mute) return 0;
        var (leftGain, rightGain) = ChannelGains(c);
        return Math.Clamp((int)((leftGain + rightGain) * 0.5f * 255f), 0, 255);
    });

    private static (float Left, float Right) Levels(Channel c)
    {
        if (c.Core == 0 || !c.Playing || c.Paused || c.Mute) return (0, 0);
        if (FMOD_Channel_GetDSP(c.Core, DspHead, out var head) == OK)
        {
            FMOD_DSP_SetMeteringEnabled(head, 0, 1);
            if (FMOD_DSP_GetMeteringInfo(head, null, out var output) == OK
                && output.numsamples > 0
                && (output.peaklevel[0] > 0 || (output.numchannels > 1 && output.peaklevel[1] > 0)))
                return (output.peaklevel[0], output.numchannels > 1 ? output.peaklevel[1] : output.peaklevel[0]);
        }
        if (c.Sample is not { Sound: not 0 } sample || c.Stream is not null) return (0, 0);
        if (FMOD_Channel_GetPosition(c.Core, out var pos, TimeUnitPcm) != OK) pos = 0;
        var bytesPerSample = sample.Bits == 8 ? 1 : 2;
        var frameBytes = Math.Max(1, sample.Channels * bytesPerSample);
        var framesToRead = Math.Min(512, Math.Max(0, sample.Length - (int)pos));
        if (framesToRead == 0) return (0, 0);
        var byteOffset = (uint)((int)pos * frameBytes);
        var byteLength = (uint)(framesToRead * frameBytes);
        if (FMOD_Sound_Lock(sample.Sound, byteOffset, byteLength, out var ptr1, out var ptr2, out var len1, out var len2) != OK) return (0, 0);
        float peakL = 0, peakR = 0;
        try
        {
            void Scan(nint ptr, uint len)
            {
                if (ptr == 0 || len < (uint)frameBytes) return;
                var frames = (int)(len / frameBytes);
                if (sample.Bits == 8)
                {
                    var isUnsigned = (sample.Mode & Unsigned) != 0;
                    var data = (byte*)ptr;
                    for (var i = 0; i < frames; i++)
                    {
                        var l = isUnsigned ? MathF.Abs((data[i * sample.Channels] - 128) / 128f) : MathF.Abs((sbyte)data[i * sample.Channels] / 128f);
                        var r = sample.Channels > 1
                            ? (isUnsigned ? MathF.Abs((data[i * sample.Channels + 1] - 128) / 128f) : MathF.Abs((sbyte)data[i * sample.Channels + 1] / 128f))
                            : l;
                        if (l > peakL) peakL = l;
                        if (r > peakR) peakR = r;
                    }
                }
                else
                {
                    var data = (short*)ptr;
                    for (var i = 0; i < frames; i++)
                    {
                        var l = MathF.Abs(data[i * sample.Channels] / 32768f);
                        var r = sample.Channels > 1 ? MathF.Abs(data[i * sample.Channels + 1] / 32768f) : l;
                        if (l > peakL) peakL = l;
                        if (r > peakR) peakR = r;
                    }
                }
            }
            Scan(ptr1, len1);
            Scan(ptr2, len2);
        }
        finally
        {
            FMOD_Sound_Unlock(sample.Sound, ptr1, ptr2, len1, len2);
        }
        var (gainL, gainR) = ChannelGains(c);
        return (peakL * gainL, peakR * gainR);
    }
}
