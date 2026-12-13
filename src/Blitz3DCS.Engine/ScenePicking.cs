namespace Blitz3DCS.Engine;

/// <summary>Legacy pick results retained by a scene until the next pick query.</summary>
public sealed partial class SceneGraph
{
    private readonly List<Node> _enabledPickingNodes = [];
    private int _pickedEntity;
    private SceneVector3 _pickedPosition;
    private SceneVector3 _pickedNormal;

    /// <summary>Sets pick geometry (0 none, 1 sphere, 2 polygon, 3 box) and LOS obstruction behavior.</summary>
    public void EntityPickMode(int entity, int mode, bool obscurer = true)
    {
        var state = GetCollisionState(entity);
        EngineStats.Add(EngineStats.SelBumpPick);
        if (state.PickMode != mode) NoteSelectionChanged(entity);
        state.PickMode = mode;
        state.PickObscurer = obscurer;
        PickTrack(GetNode(entity), state);
    }

    /// <summary>Whether this entity needs polygon geometry for collision or picking queries.</summary>
    public bool RequiresPolygonCollisionOrPicking(int entity)
    {
        CollisionEntityState state;
        if (!_collisionEntities.TryGetValue(entity, out state!)) return false; // stateless: type 0, no pick mode
        if (state.PickMode == CollisionMethodPolygon) return true;
        if (state.Type == 0) return false;
        foreach (var rule in _collisionRules)
            if (rule.DestinationType == state.Type && rule.Method == CollisionMethodPolygon) return true;
        return false;
    }

    /// <summary>Returns the closest enabled entity intersected by a finite segment and stores legacy picked fields.</summary>
    public int LinePick(float x, float y, float z, float dx, float dy, float dz, float radius = 0)
    {
        var start = new SceneVector3(x, y, z);
        var direction = new SceneVector3(dx, dy, dz);
        if (PickAccelActive && IsFinite(start) && IsFinite(direction) && float.IsFinite(radius))
            return LinePickAccelerated(start, direction, radius);
        var bestTime = 1f;
        SweepHit? nearest = null;

        _enabledPickingNodes.Clear();
        foreach (var node in _nodes.Values)
            if (node.Parent is null) CollectEnabled(node, _enabledPickingNodes);

        foreach (var target in _enabledPickingNodes)
        {
            var state = GetCollisionState(target.Id);
            if (state.PickMode == 0) continue;
            var rule = new CollisionRule(0, 0, state.PickMode, CollisionResponseNone);
            if (!TryHit(rule, target, state, start, direction, radius, 1, bestTime, false, out var hit)) continue;
            bestTime = hit.Time;
            nearest = hit;
        }

        return StorePick(nearest, start, direction, radius);
    }

    /// <summary>Projects a finite pick segment along an entity's world forward axis.</summary>
    public int EntityPick(int entity, float range)
    {
        var transform = GetWorldTransform(GetNode(entity));
        return LinePick(transform.Position.X, transform.Position.Y, transform.Position.Z,
            transform.BasisZ.X * range, transform.BasisZ.Y * range, transform.BasisZ.Z * range);
    }

    /// <summary>Returns whether the segment between two world positions has no enabled pick-obscurer hit.</summary>
    public bool EntityVisible(int source, int destination)
    {
        var start = GetWorldTransform(GetNode(source)).Position;
        var end = GetWorldTransform(GetNode(destination)).Position;
        var direction = Subtract(end, start);
        if (PickAccelActive && IsFinite(start) && IsFinite(direction))
            return EntityVisibleAccelerated(source, destination, start, direction);

        _enabledPickingNodes.Clear();
        foreach (var node in _nodes.Values)
            if (node.Parent is null) CollectEnabled(node, _enabledPickingNodes);

        foreach (var target in _enabledPickingNodes)
        {
            if (target.Id == source || target.Id == destination) continue;
            var state = GetCollisionState(target.Id);
            if (state.PickMode == 0 || !state.PickObscurer) continue;
            var rule = new CollisionRule(0, 0, state.PickMode, CollisionResponseNone);
            if (TryHit(rule, target, state, start, direction, 0, 1, 1, false, out _)) return false;
        }
        return true;
    }

    // Both paths must report the exact triangle chosen by the collision sweep.
    private int StorePick(SweepHit? nearest, SceneVector3 start, SceneVector3 direction, float radius)
    {
        if (nearest is not { } hit)
        {
            _pickedEntity = 0;
            return 0;
        }

        _pickedEntity = hit.Target.Id;
        _pickedNormal = hit.Normal;
        _pickedPosition = Subtract(Add(start, Multiply(direction, hit.Time)), Multiply(hit.Normal, radius));
        _pickedTime = hit.Time;
        _pickedSurface = hit.Surface;
        _pickedTriangle = hit.Triangle;
        return _pickedEntity;
    }

    private float _pickedTime;
    private int _pickedSurface;
    private int _pickedTriangle;

    public int PickedEntity => _pickedEntity;
    public float PickedTime => _pickedEntity == 0 ? 0 : _pickedTime;
    public int PickedSurface => _pickedEntity == 0 ? 0 : _pickedSurface;
    public int PickedTriangle => _pickedEntity == 0 ? 0 : _pickedTriangle;
    public float PickedX => _pickedPosition.X;
    public float PickedY => _pickedPosition.Y;
    public float PickedZ => _pickedPosition.Z;
    public float PickedNX => _pickedNormal.X;
    public float PickedNY => _pickedNormal.Y;
    public float PickedNZ => _pickedNormal.Z;
}
