namespace Blitz3DCS.Audio;

/// <summary>Convenience audio functions used by the BlitzCS native audio catalog, backed by Fmod375.</summary>
public static partial class NativeAudio
{
    private static bool EnsureAudioInitialized() =>
        Fmod375.IsInitialized || Fmod375.FSOUND_Init(44100, 64, 0) != 0;

    /// <summary>Loads a 2D sound, opening the default 44.1 kHz/64-channel runtime when needed.</summary>
    public static int LoadSound(string path)
    {
        if (!EnsureAudioInitialized()) return 0;
        return HandleOrZero(Fmod375.FSOUND_Sample_Load(Fmod375.Free, path, (int)Fmod375.Mode2D, 0, 0));
    }

    /// <summary>Loads a 3D sound, opening the default 44.1 kHz/64-channel runtime when needed.</summary>
    public static int Load3DSound(string path)
    {
        if (!EnsureAudioInitialized()) return 0;
        return HandleOrZero(Fmod375.FSOUND_Sample_Load(Fmod375.Free, path, 0, 0, 0));
    }

    public static int FreeSound(int handle)
    {
        if (handle <= 0) return 0;
        Fmod375.FSOUND_Sample_Free(handle);
        return 1;
    }

    public static int PlaySound(int handle) => AdoptChannel(Fmod375.FSOUND_PlaySound(Fmod375.Free, handle));

    /// <summary>bbChannelPlaying: 0 for channel 0; the CD channel always reports playing.</summary>
    public static int ChannelPlaying(int channel)
    {
        if (channel == 0) return 0;
        if (channel == CdChannel) return 1;
        if (Music(channel) is { Module: true } music) return Fmod375.FMUSIC_IsPlaying(music.Handle);
        return Fmod375.FSOUND_IsPlaying(ChannelToken(channel));
    }

    public static int StopChannel(int channel)
    {
        if (channel == 0) return 0;
        if (channel == CdChannel)
        {
            StopCd();
            return 1;
        }
        // StreamChannel::stop stops the stream and forgets its FSOUND channel.
        if (Music(channel) is { } music)
        {
            lock (ChannelGate)
            {
                if (music.Module) return Fmod375.FMUSIC_StopSong(music.Handle);
                var result = Fmod375.FSOUND_Stream_Stop(music.Handle);
                music.Token = -1;
                return result;
            }
        }
        return Fmod375.FSOUND_StopSound(ChannelToken(channel));
    }

    /// <summary>Sets channel volume, where 0 is silent and 1 is full volume.</summary>
    public static int ChannelVolume(int channel, float volume)
    {
        if (channel == 0) return 1;
        if (channel == CdChannel) return Fmod375.FSOUND_CD_SetVolume(0, ToByte(volume));
        if (Music(channel) is { Module: true } music) return Fmod375.FMUSIC_SetMasterVolume(music.Handle, ToByte(volume));
        return Fmod375.FSOUND_SetVolume(ChannelToken(channel), ToByte(volume));
    }

    /// <summary>Sets channel pan, where -1 is left, 0 is centered, and 1 is right.</summary>
    public static int ChannelPan(int channel, float pan) =>
        channel == 0 || channel == CdChannel || IsModuleChannel(channel) ? 1 : Fmod375.FSOUND_SetPan(ChannelToken(channel), ToPan(pan));

    public static int ChannelPitch(int channel, int frequency) =>
        channel == 0 || channel == CdChannel || IsModuleChannel(channel) ? 1 : Fmod375.FSOUND_SetFrequency(ChannelToken(channel), frequency);

    public static int PauseChannel(int channel)
    {
        if (channel == 0) return 0;
        if (channel == CdChannel)
        {
            PauseCd(true);
            return 1;
        }
        if (Music(channel) is { Module: true } music) return Fmod375.FMUSIC_SetPaused(music.Handle, 1);
        return Fmod375.FSOUND_SetPaused(ChannelToken(channel), 1);
    }

    public static int ResumeChannel(int channel)
    {
        if (channel == 0) return 0;
        if (channel == CdChannel)
        {
            PauseCd(false);
            return 1;
        }
        if (Music(channel) is { Module: true } music) return Fmod375.FMUSIC_SetPaused(music.Handle, 0);
        return Fmod375.FSOUND_SetPaused(ChannelToken(channel), 0);
    }

    public static int LoopSound(int handle) => Fmod375.FSOUND_Sample_SetMode(handle, (int)Fmod375.LoopNormal);
    public static int SoundVolume(int handle, float volume) => Fmod375.FSOUND_Sample_SetDefaults(handle, -1, ToByte(volume), -1, -1);
    public static int SoundPan(int handle, float pan) => Fmod375.FSOUND_Sample_SetDefaults(handle, -1, -1, ToPan(pan), -1);
    public static int SoundPitch(int handle, int frequency) => Fmod375.FSOUND_Sample_SetDefaults(handle, frequency, -1, -1, -1);

    private static int ToByte(float value)
    {
        if (float.IsNaN(value)) return 0;
        return (int)(Math.Clamp(value, 0f, 1f) * 255f);
    }

    internal static int HandleOrZero(int handle) => handle > 0 ? handle : 0;

    private static int ToPan(float value)
    {
        if (float.IsNaN(value)) return 128;
        return (int)((Math.Clamp(value, -1f, 1f) + 1f) * 127.5f);
    }
}
