using System.Numerics;
using Blitz3DCS.Audio;
using Blitz3DCS.Engine;

namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    private static readonly SceneAudio Spatial = new();
    public static int Load3DSound(string file) => NativeAudio.LoadSound(file);
    public static int CreateListener(int parent, float rolloff = 1, float doppler = 1, float distance = 1) =>
        Spatial.Create(LegacyScene.CreatePivot, parent, rolloff, doppler, distance);

    private static void UpdateListener(SceneTransform t, Vector3 v) =>
        FSOUND.SetListener3D(t.Position.X, t.Position.Y, t.Position.Z, v.X, v.Y, v.Z,
            t.BasisZ.X, t.BasisZ.Y, t.BasisZ.Z, t.BasisY.X, t.BasisY.Y, t.BasisY.Z);

    public static int EmitSound(int sound, int entity)
    {
        var p = Spatial.Source(entity);
        FSOUND.SetSpatialSettings(Spatial.Rolloff, Spatial.Doppler, Spatial.Distance, 343.3f);
        UpdateListener(LegacyScene.Current.GetWorldTransform(Spatial.Listener), Vector3.Zero);
        int channel = FSOUND.PlaySample3D(sound, p.X, p.Y, p.Z, 0, 0, 0);
        Spatial.Track(channel, entity, p);
        return NativeAudio.AdoptChannel(channel);
    }
}
