using Blitz3DCS.Engine;
using Xunit;

namespace Blitz3DCS.Engine.Tests;

public sealed class SceneGraphTweenTests
{
    [Fact]
    public void Render_transform_interpolates_captured_local_poses_through_the_parent_chain()
    {
        var scene = new SceneGraph();
        var parent = scene.CreatePivot();
        var child = scene.CreatePivot(parent);
        scene.PositionEntity(child, 0, 0, 1);
        scene.CaptureWorld();
        scene.PositionEntity(parent, 10, 0, 0);
        scene.RotateEntity(parent, 0, 90, 0);

        scene.BeginRenderTween(.5f);
        var halfway = scene.GetRenderTransform(child);
        // Parent halfway: x=5, yaw 45 degrees; the child's local +Z offset follows the tweened rotation.
        Assert.Equal(5 - MathF.Sqrt(.5f), halfway.Position.X, 4);
        Assert.Equal(MathF.Sqrt(.5f), halfway.Position.Z, 4);

        scene.BeginRenderTween(0);
        Assert.Equal(0, scene.GetRenderTransform(child).Position.X, 4);
        Assert.Equal(1, scene.GetRenderTransform(child).Position.Z, 4);

        scene.BeginRenderTween(1);
        Assert.Equal(scene.GetWorldTransform(child), scene.GetRenderTransform(child));
    }

    [Fact]
    public void Hidden_and_new_entities_are_not_captured_and_render_at_their_world_transform()
    {
        var scene = new SceneGraph();
        var hidden = scene.CreatePivot();
        scene.HideEntity(hidden);
        scene.CaptureWorld();
        scene.PositionEntity(hidden, 8, 0, 0);
        var created = scene.CreatePivot();
        scene.PositionEntity(created, 4, 0, 0);

        scene.BeginRenderTween(.25f);
        Assert.Equal(8, scene.GetRenderTransform(hidden).Position.X);
        Assert.Equal(4, scene.GetRenderTransform(created).Position.X);
    }
}
