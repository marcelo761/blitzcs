using System.Numerics;
using System.Runtime.InteropServices;
using Blitz3DCS.Audio;
using Blitz3DCS.Engine;

namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    private static readonly SceneAudio Spatial = new();
    public static int Load3DSound(string file) => NativeAudio.Load3DSound(file);
    public static int CreateListener(int parent, float rolloff = 1, float doppler = 1, float distance = 1) =>
        Spatial.Create(LegacyScene.CreatePivot, parent, rolloff, doppler, distance);

    private static void WriteVec3(Span<byte> buffer, Vector3 value) => MemoryMarshal.Write(buffer, in value);

    private static void UpdateListener(SceneTransform t, Vector3 v)
    {
        Span<byte> pos = stackalloc byte[12];
        Span<byte> vel = stackalloc byte[12];
        WriteVec3(pos, new Vector3(t.Position.X, t.Position.Y, t.Position.Z));
        WriteVec3(vel, v);
        Fmod375.FSOUND_3D_Listener_SetAttributes(pos, vel,
            t.BasisZ.X, t.BasisZ.Y, t.BasisZ.Z, t.BasisY.X, t.BasisY.Y, t.BasisY.Z);
        Fmod375.FSOUND_Update();
    }

    private static bool SetChannel3D(int channel, Vector3 p, Vector3 v)
    {
        if (Fmod375.FSOUND_IsPlaying(channel) == 0) return false;
        Span<byte> pos = stackalloc byte[12];
        Span<byte> vel = stackalloc byte[12];
        WriteVec3(pos, p);
        WriteVec3(vel, v);
        return Fmod375.FSOUND_3D_SetAttributes(channel, pos, vel) != 0;
    }

    public static int EmitSound(int sound, int entity)
    {
        var p = Spatial.Source(entity);
        Fmod375.FSOUND_3D_SetRolloffFactor(Spatial.Rolloff);
        Fmod375.FSOUND_3D_SetDopplerFactor(Spatial.Doppler);
        Fmod375.FSOUND_3D_SetDistanceFactor(Spatial.Distance);
        UpdateListener(LegacyScene.Current.GetWorldTransform(Spatial.Listener), Vector3.Zero);
        int channel = Fmod375.FSOUND_PlaySoundEx(-1, sound, 0, 1);
        if (channel >= 0)
        {
            Span<byte> pos = stackalloc byte[12];
            Span<byte> vel = stackalloc byte[12];
            WriteVec3(pos, p);
            WriteVec3(vel, Vector3.Zero);
            Fmod375.FSOUND_3D_SetAttributes(channel, pos, vel);
            Fmod375.FSOUND_SetPaused(channel, 0);
            Fmod375.FSOUND_Update();
        }
        Spatial.Track(channel, entity, p);
        return NativeAudio.AdoptChannel(channel);
    }
}
