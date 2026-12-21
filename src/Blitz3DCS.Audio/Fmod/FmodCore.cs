using System.Numerics;
using System.Runtime.InteropServices;

namespace Blitz3DCS.Audio.Fmod;

/// <summary>
/// The FMOD Core 2.04 C API used to implement FMOD 3.75. The library is packaged as <c>fmodcore.dll</c> so it never
/// collides with a game's own FMOD 3.75 <c>fmod.dll</c>; on Linux it is <c>libfmod.so</c>.
/// </summary>
internal static unsafe partial class FmodCore
{
    internal const string Library = "fmodcore";
    internal const uint Version = 0x00020401;

    internal const int OK = 0;
    internal const int ErrChannelStolen = 3;
    internal const int ErrFileBad = 13;
    internal const int ErrFileCouldNotSeek = 14;
    internal const int ErrFileEof = 16;
    internal const int ErrFileEndOfData = 17;
    internal const int ErrFileNotFound = 18;
    internal const int ErrFormat = 19;
    internal const int ErrInvalidHandle = 30;
    internal const int ErrInvalidParam = 31;
    internal const int ErrMemory = 38;
    internal const int ErrOutputInit = 51;

    internal const uint Default = 0, LoopOff = 1, LoopNormal = 2, LoopBidi = 4, Mode2D = 8, Mode3D = 0x10,
        CreateStream = 0x80, CreateSample = 0x100, CreateCompressedSample = 0x200, OpenUser = 0x400,
        OpenMemory = 0x800, OpenRaw = 0x1000, OpenOnly = 0x2000, AccurateTime = 0x4000, MpegSearch = 0x8000,
        NonBlocking = 0x10000, Unique = 0x20000, Software = 0, IgnoreTags = 0x2000000, LowMem = 0x8000000,
        OpenMemoryPoint = 0x10000000, VirtualPlayFromStart = 0x80000000;

    internal const uint TimeUnitMs = 1, TimeUnitPcm = 2, TimeUnitPcmBytes = 4, TimeUnitRawBytes = 8, TimeUnitModOrder = 0x100,
        TimeUnitModRow = 0x200, TimeUnitModPattern = 0x400;

    internal enum OutputType { AutoDetect, Unknown, NoSound, WavWriter, NoSoundNrt, WavWriterNrt, Wasapi, Asio, PulseAudio, Alsa, CoreAudio }
    internal enum SoundType { Unknown, Aiff, Asf, Dls, Flac, Fsb, It, Midi, Mod, Mpeg, OggVorbis, Playlist, Raw, S3m, User, Wav, Xm, Xma, AudioQueue, At9, Vorbis, MediaCodec, FAdpcm, Opus }
    internal enum SoundFormat { None, Pcm8, Pcm16, Pcm24, Pcm32, PcmFloat, Bitstream }
    internal enum OpenState { Ready, Loading, Error, Connecting, Buffering, Seeking, Playing, SetPosition }
    internal enum DspType { Unknown, Mixer, Oscillator, Lowpass, ItLowpass, Highpass, Echo, Fader, Flange, Distortion, Normalize, Limiter, ParamEq, PitchShift, Chorus, ItEcho, Compressor, SfxReverb, LowpassSimple, Delay, Tremolo, Send, Return, HighpassSimple, Pan, ThreeEq, Fft }
    internal const int SpeakerModeStereo = 3;
    internal const int ResamplerLinear = 2;
    internal const uint InitStreamFromUpdate = 0x00000001;
    internal const int DspHead = -1, DspTail = -3;

    [StructLayout(LayoutKind.Sequential)]
    internal struct AdvancedSettings
    {
        public int cbSize, maxMPEGCodecs, maxADPCMCodecs, maxXMACodecs, maxVorbisCodecs, maxAT9Codecs, maxFADPCMCodecs, maxOpusCodecs, ASIONumChannels;
        public nint ASIOChannelList, ASIOSpeakerList;
        public float vol0virtualvol;
        public uint defaultDecodeBufferSize;
        public ushort profilePort;
        public uint geometryMaxFadeTime;
        public float distanceFilterCenterFreq;
        public int reverb3Dinstance, DSPBufferPoolSize, resamplerMethod;
        public uint randomSeed;
        public int maxConvolutionThreads, maxSpatialObjects;
    }

    /// <summary>FMOD_CREATESOUNDEXINFO (2.04).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct CreateSoundExInfo
    {
        public int cbsize;
        public uint length, fileoffset;
        public int numchannels, defaultfrequency, format;
        public uint decodebuffersize;
        public int initialsubsound, numsubsounds;
        public nint inclusionlist;
        public int inclusionlistnum;
        public nint pcmreadcallback, pcmsetposcallback, nonblockcallback;
        public nint dlsname, encryptionkey;
        public int maxpolyphony;
        public nint userdata;
        public int suggestedsoundtype;
        public nint fileuseropen, fileuserclose, fileuserread, fileuserseek, fileuserasyncread, fileuserasynccancel, fileuserdata;
        public int filebuffersize, channelorder;
        public nint initialsoundgroup;
        public uint initialseekposition;
        public int initialseekpostype, ignoresetfilesystem;
        public uint audioqueuepolicy, minmidigranularity;
        public int nonblockthreadid;
        public nint fsbguid;
        public int resamplermethod;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DspBuffer
    {
        public int numchannels;
        public float* buffer;
        public int speakermode;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DspState
    {
        public nint instance;
        public nint plugindata;
    }

    /// <summary>FMOD_DSP_DESCRIPTION (plugin SDK 204): a filter whose process callback sees every mixed block.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct DspDescription
    {
        public uint pluginsdkversion;
        public fixed byte name[32];
        public uint version;
        public int mode;
        public uint defaultcooldown;
        public int inchannels, outchannels;
        public nint create, release, reset;
        public delegate* unmanaged[Stdcall]<DspState*, uint, DspBuffer*, DspBuffer*, int> process;
        public nint setposition;
        public int numparameters;
        public nint paramdesc, setparameterfloat, setparameterint, setparameterbool, setparameterdata,
            getparameterfloat, getparameterint, getparameterbool, getparameterdata;
        public nint userdata;
        public nint sys_register, sys_deregister, sys_mix;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Tag
    {
        public int type, datatype;
        public nint name, data;
        public uint datalen;
        public int updated;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ReverbProperties
    {
        public float DecayTime, EarlyDelay, LateDelay, HFReference, HFDecayRatio, Diffusion, Density,
            LowShelfFrequency, LowShelfGain, HighCut, EarlyLateMix, WetLevel;
    }

    private const CallingConvention Api = CallingConvention.StdCall;

    // ---- System ----
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_Create(out nint system, uint headerVersion);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_Release(nint system);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_SetOutput(nint system, OutputType output);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_GetNumDrivers(nint system, out int count);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_GetDriverInfo(nint system, int id, byte* name, int nameLength, nint guid, out int systemRate, out int speakerMode, out int speakerModeChannels);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_SetDriver(nint system, int driver);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_SetSoftwareChannels(nint system, int count);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_SetSoftwareFormat(nint system, int rate, int speakerMode, int rawSpeakers);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_SetDSPBufferSize(nint system, uint length, int buffers);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_SetAdvancedSettings(nint system, ref AdvancedSettings settings);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_Init(nint system, int maxChannels, uint flags, nint extra);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_Close(nint system);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_Update(nint system);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_Set3DSettings(nint system, float doppler, float distance, float rolloff);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_Set3DNumListeners(nint system, int count);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_Set3DListenerAttributes(nint system, int listener, in Vector3 position, in Vector3 velocity, in Vector3 forward, in Vector3 up);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_GetCPUUsage(nint system, out CpuUsage usage);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_CreateSound(nint system, byte* nameOrData, uint mode, CreateSoundExInfo* info, out nint sound);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_CreateDSP(nint system, in DspDescription description, out nint dsp);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_CreateDSPByType(nint system, DspType type, out nint dsp);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_PlaySound(nint system, nint sound, nint group, int paused, out nint channel);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_GetMasterChannelGroup(nint system, out nint group);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_CreateChannelGroup(nint system, byte* name, out nint group);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_SetReverbProperties(nint system, int instance, in ReverbProperties properties);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_GetRecordNumDrivers(nint system, out int drivers, out int connected);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_GetRecordDriverInfo(nint system, int id, byte* name, int nameLength, nint guid, out int systemRate, out int speakerMode, out int speakerModeChannels, out uint state);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_GetRecordPosition(nint system, int id, out uint position);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_RecordStart(nint system, int id, nint sound, int loop);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_RecordStop(nint system, int id);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_SetNetworkProxy(nint system, byte* proxy);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_SetNetworkTimeout(nint system, int timeout);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_System_SetStreamBufferSize(nint system, uint size, uint sizeType);

    [StructLayout(LayoutKind.Sequential)]
    internal struct CpuUsage { public float dsp, stream, geometry, update, convolution1, convolution2; }

    // ---- Sound ----
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_Release(nint sound);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_SetDefaults(nint sound, float frequency, int priority);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_GetDefaults(nint sound, out float frequency, out int priority);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_Set3DMinMaxDistance(nint sound, float min, float max);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_GetLength(nint sound, out uint length, uint unit);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_GetFormat(nint sound, out SoundType type, out SoundFormat format, out int channels, out int bits);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_GetNumSubSounds(nint sound, out int count);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_GetSubSound(nint sound, int index, out nint subSound);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_GetNumTags(nint sound, out int tags, out int updated);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_GetTag(nint sound, byte* name, int index, out Tag tag);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_GetOpenState(nint sound, out OpenState state, out uint percentBuffered, out int starving, out int diskBusy);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_Lock(nint sound, uint offset, uint length, out nint ptr1, out nint ptr2, out uint len1, out uint len2);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_Unlock(nint sound, nint ptr1, nint ptr2, uint len1, uint len2);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_SetMode(nint sound, uint mode);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_SetLoopCount(nint sound, int count);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_SetLoopPoints(nint sound, uint start, uint startUnit, uint end, uint endUnit);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_GetLoopPoints(nint sound, out uint start, uint startUnit, out uint end, uint endUnit);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_GetMusicNumChannels(nint sound, out int channels);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_SetMusicChannelVolume(nint sound, int channel, float volume);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_SetMusicSpeed(nint sound, float speed);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_GetName(nint sound, byte* name, int length);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_GetUserData(nint sound, out nint userData);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_SetSubSoundSentence(nint sound, int* subsoundList, int count);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Sound_SetSoundGroup(nint sound, nint group);

    // ---- Channel ----
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_Stop(nint channel);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_SetPaused(nint channel, int paused);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_SetVolume(nint channel, float volume);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_SetVolumeRamp(nint channel, int ramp);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_GetAudibility(nint channel, out float audibility);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_SetMute(nint channel, int mute);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_IsPlaying(nint channel, out int playing);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_SetMode(nint channel, uint mode);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_SetMixMatrix(nint channel, float* matrix, int outChannels, int inChannels, int hop);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_Set3DAttributes(nint channel, in Vector3 position, in Vector3 velocity);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_Set3DMinMaxDistance(nint channel, float min, float max);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_Set3DLevel(nint channel, float level);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_SetReverbProperties(nint channel, int instance, float wet);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_AddDSP(nint channel, int index, nint dsp);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_RemoveDSP(nint channel, nint dsp);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_GetDSP(nint channel, int index, out nint dsp);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_SetFrequency(nint channel, float frequency);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_SetPriority(nint channel, int priority);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_SetPosition(nint channel, uint position, uint unit);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_GetPosition(nint channel, out uint position, uint unit);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_SetChannelGroup(nint channel, nint group);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_SetLoopCount(nint channel, int count);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_SetLoopPoints(nint channel, uint start, uint startUnit, uint end, uint endUnit);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_Channel_GetCurrentSound(nint channel, out nint sound);

    // ---- ChannelGroup ----
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_ChannelGroup_SetVolume(nint group, float volume);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_ChannelGroup_SetPaused(nint group, int paused);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_ChannelGroup_AddDSP(nint group, int index, nint dsp);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_ChannelGroup_Release(nint group);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_ChannelGroup_SetMute(nint group, int mute);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_ChannelGroup_RemoveDSP(nint group, nint dsp);

    // ---- DSP ----
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_DSP_Release(nint dsp);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_DSP_SetActive(nint dsp, int active);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_DSP_SetBypass(nint dsp, int bypass);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_DSP_SetUserData(nint dsp, nint userData);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_DSP_GetUserData(nint dsp, out nint userData);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_DSP_SetParameterFloat(nint dsp, int index, float value);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_DSP_SetParameterInt(nint dsp, int index, int value);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_DSP_SetParameterBool(nint dsp, int index, int value);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_DSP_GetParameterData(nint dsp, int index, out nint data, out uint length, byte* valueString, int valueStringLength);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_DSP_SetMeteringEnabled(nint dsp, int input, int output);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_DSP_GetMeteringInfo(nint dsp, MeteringInfo* input, out MeteringInfo output);
    [DllImport(Library, CallingConvention = Api, ExactSpelling = true)] internal static extern int FMOD_DSP_GetParameterFloat(nint dsp, int index, out float value, byte* valueString, int valueStringLength);

    [StructLayout(LayoutKind.Sequential)]
    internal struct MeteringInfo
    {
        public int numsamples;
        public fixed float peaklevel[32];
        public fixed float rmslevel[32];
        public short numchannels;
    }

    internal static string Text(byte* text) => text == null ? "" : Marshal.PtrToStringUTF8((nint)text) ?? "";
}
