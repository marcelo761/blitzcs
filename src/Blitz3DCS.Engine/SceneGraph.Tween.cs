namespace Blitz3DCS.Engine;

/// <summary>
/// CaptureWorld/RenderWorld tween (object.cpp:80-135, world.cpp:530-560): CaptureWorld stores the local pose of
/// every visible entity, and a RenderWorld tween below one renders each captured entity at the local pose
/// interpolated between that capture and its current pose, composed with its parent's render transform.
/// </summary>
public sealed partial class SceneGraph
{
    private const float SlerpEpsilon = .000001f;
    private float _renderTween = 1;
    private int _renderStamp;

    /// <summary>Captures the local pose of every entity that is visible with all of its ancestors.</summary>
    public void CaptureWorld()
    {
        foreach (var root in _roots) Capture(root);

        static void Capture(Node node)
        {
            if (!node.Visible) return;
            node.CapturedPosition = node.LocalPosition;
            node.CapturedScale = node.LocalScale;
            node.CapturedRotation = node.LocalRotation;
            node.Captured = true;
            foreach (var child in node.Children) Capture(child);
        }
    }

    /// <summary>Selects the tween that <see cref="GetRenderTransform"/> applies until the next call.</summary>
    public void BeginRenderTween(float tween)
    {
        _renderTween = tween;
        _renderStamp++;
    }

    /// <summary>The tween selected by <see cref="BeginRenderTween"/>.</summary>
    public float RenderTween => _renderTween;

    /// <summary>Whether render transforms currently differ from world transforms.</summary>
    public bool IsTweening => _renderTween != 1;

    /// <summary>The transform an entity is drawn with: its world transform unless a tween is active.</summary>
    public SceneTransform GetRenderTransform(int entity) =>
        _renderTween == 1 ? GetWorldTransform(entity) : GetRenderTransform(GetNode(entity));

    private SceneTransform GetRenderTransform(Node node)
    {
        if (!node.Captured) return GetWorldTransform(node);
        if (node.RenderStamp == _renderStamp) return node.RenderTransform;
        var tween = _renderTween;
        var position = Lerp(node.CapturedPosition, node.LocalPosition, tween);
        var scale = Lerp(node.CapturedScale, node.LocalScale, tween);
        var matrix = Slerp(node.CapturedRotation, node.LocalRotation, tween).ToMatrix();
        var local = new SceneTransform(
            Multiply(matrix.I, scale.X), Multiply(matrix.J, scale.Y), Multiply(matrix.K, scale.Z), position);
        node.RenderTransform = node.Parent is null ? local : Compose(GetRenderTransform(node.Parent), local);
        node.RenderStamp = _renderStamp;
        return node.RenderTransform;
    }

    private static SceneVector3 Lerp(SceneVector3 from, SceneVector3 to, float amount) => new(
        (to.X - from.X) * amount + from.X, (to.Y - from.Y) * amount + from.Y, (to.Z - from.Z) * amount + from.Z);

    // Quat::slerpTo (geom.h:221): the blend is not renormalised.
    private static Rotation Slerp(Rotation from, Rotation to, float amount)
    {
        var target = to;
        var dot = from.W * to.W + from.X * to.X + from.Y * to.Y + from.Z * to.Z;
        var rest = 1 - amount;
        if (dot < 0)
        {
            target = new Rotation(-to.W, -to.X, -to.Y, -to.Z);
            dot = -dot;
        }
        if (dot < 1 - SlerpEpsilon)
        {
            var omega = MathF.Acos(dot);
            var sine = MathF.Sin(omega);
            amount = MathF.Sin(amount * omega) / sine;
            rest = MathF.Sin(rest * omega) / sine;
        }
        return new Rotation(
            from.W * rest + target.W * amount, from.X * rest + target.X * amount,
            from.Y * rest + target.Y * amount, from.Z * rest + target.Z * amount);
    }
}
