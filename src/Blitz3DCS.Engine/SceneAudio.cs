using System.Numerics;

namespace Blitz3DCS.Engine;

/// <summary>Tracks listener and emitter poses for the lifetime of their scene entities.</summary>
public sealed class SceneAudio
{
    private sealed class Emitter(int entity, Vector3 position)
    {
        public readonly int Entity = entity;
        public Vector3 Position = position;
    }

    private readonly Dictionary<int, Emitter> channels = [];
    private Vector3 previous;
    public int Listener { get; private set; }
    public float Rolloff { get; private set; }
    public float Doppler { get; private set; }
    public float Distance { get; private set; }
    public bool Active => channels.Count > 0;

    public static Vector3 Vector(SceneVector3 v) => new(v.X, v.Y, v.Z);
    private static Vector3 Position(int id) => Vector(LegacyScene.Current.GetWorldTransform(id).Position);

    public int Create(Func<int, int> pivot, int parent, float rolloff, float doppler, float distance)
    {
        if (Listener != 0) throw new InvalidOperationException("Listener already created.");
        if (!float.IsFinite(rolloff) || rolloff < 0 || !float.IsFinite(doppler) || doppler < 0 ||
            !float.IsFinite(distance) || distance <= 0) throw new ArgumentException("Invalid 3D audio factors.");
        Listener = pivot(parent);
        previous = Position(Listener);
        Rolloff = rolloff;
        Doppler = doppler;
        Distance = distance;
        return Listener;
    }

    public Vector3 Source(int entity)
    {
        if (Listener == 0) throw new InvalidOperationException("No listener created.");
        return Position(entity);
    }

    public void Track(int channel, int entity, Vector3 position)
    {
        if (channel > 0) channels[channel] = new Emitter(entity, position);
    }

    public void Forget(int entity)
    {
        if (entity == Listener) { Clear(); return; }
        foreach (var (id, emitter) in channels)
            if (emitter.Entity == entity) channels.Remove(id);
    }

    public void Clear()
    {
        Listener = 0;
        channels.Clear();
    }

    public void Update(Action<SceneTransform, Vector3> listener, Func<int, Vector3, Vector3, bool> emit)
    {
        if (!Active) return;
        var transform = LegacyScene.Current.GetWorldTransform(Listener);
        var current = Vector(transform.Position);
        listener(transform, current - previous);
        previous = current;
        foreach (var (id, emitter) in channels)
        {
            var p = Position(emitter.Entity);
            if (!emit(id, p, p - emitter.Position)) channels.Remove(id);
            emitter.Position = p;
        }
    }
}
