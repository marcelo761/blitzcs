using Blitz3DCS.Engine;
using Blitz3DCS.Engine.Windows;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

[Collection("LegacyGraphics static state")]
public sealed class LegacyGraphicsAnimationKeyTests
{
    [Fact]
    public void Set_anim_key_and_add_anim_seq_build_independent_sequences_for_a_hierarchy()
    {
        var previous = LegacyScene.Current;
        LegacyGraphics.ResetForTests();
        LegacyScene.Current = new SceneGraph();
        try
        {
            var root = LegacyScene.CreatePivot();
            var child = LegacyScene.CreatePivot(root);

            LegacyScene.PositionEntity(root, 0, 0, 0);
            LegacyScene.PositionEntity(child, 0, 1, 0);
            LegacyGraphics.SetAnimKey(root, 0);
            LegacyGraphics.SetAnimKey(child, 0);
            LegacyScene.PositionEntity(root, 10, 0, 0);
            LegacyScene.PositionEntity(child, 0, 11, 0);
            LegacyGraphics.SetAnimKey(root, 10);
            LegacyGraphics.SetAnimKey(child, 10);
            Assert.Equal(0, LegacyGraphics.AddAnimSeq(root, 10));

            LegacyScene.PositionEntity(root, 100, 0, 0);
            LegacyGraphics.SetAnimKey(root, 0, 1, 0, 0);
            LegacyScene.PositionEntity(root, 200, 0, 0);
            LegacyGraphics.SetAnimKey(root, 4, 1, 0, 0);
            Assert.Equal(1, LegacyGraphics.AddAnimSeq(root, 4));

            LegacyGraphics.Animate(root, mode: (int)B3dAnimationMode.OneShot, speed: 1, sequence: 0);
            Assert.Equal(10, LegacyGraphics.AnimLength(root));
            LegacyGraphics.UpdateWorld(5);
            Assert.Equal(5f, LegacyScene.EntityX(root), 3);
            Assert.Equal(6f, LegacyScene.EntityY(child), 3);

            LegacyGraphics.Animate(root, mode: (int)B3dAnimationMode.OneShot, speed: 1, sequence: 1);
            Assert.Equal(1, LegacyGraphics.AnimSeq(root));
            Assert.Equal(4, LegacyGraphics.AnimLength(root));
            LegacyGraphics.UpdateWorld(2);
            Assert.Equal(150f, LegacyScene.EntityX(root), 3);
            // The second sequence keyed only the root position, so the child keeps its pose.
            Assert.Equal(6f, LegacyScene.EntityY(child), 3);
        }
        finally
        {
            LegacyGraphics.ResetForTests();
            LegacyScene.Current = previous;
        }
    }

    [Fact]
    public void Load_anim_seq_appends_a_files_sequence_and_rejects_entities_without_animation()
    {
        var previous = LegacyScene.Current;
        var file = Path.Combine(Path.GetTempPath(), $"blitz-load-anim-seq-{Guid.NewGuid():N}.b3d");
        LegacyGraphics.ResetForTests();
        LegacyScene.Current = new SceneGraph();
        try
        {
            File.WriteAllBytes(file, LegacyGraphicsAnimatedModelTests.AnimatedModelBytes());
            var root = LegacyGraphics.LoadAnimMesh(file);
            var length = LegacyGraphics.AnimLength(root);

            Assert.Equal(1, LegacyGraphics.LoadAnimSeq(root, file));
            LegacyGraphics.SetAnimTime(root, 0, 0);
            var x0 = LegacyScene.EntityX(root);
            LegacyGraphics.SetAnimTime(root, length / 2f, 0);
            var xMid = LegacyScene.EntityX(root);

            LegacyGraphics.SetAnimTime(root, 0, 1);
            Assert.Equal(length, LegacyGraphics.AnimLength(root));
            Assert.Equal(x0, LegacyScene.EntityX(root), 3);
            LegacyGraphics.SetAnimTime(root, length / 2f, 1);
            Assert.Equal(xMid, LegacyScene.EntityX(root), 3);

            Assert.Equal(-1, LegacyGraphics.LoadAnimSeq(LegacyScene.CreatePivot(), file));
        }
        finally
        {
            LegacyGraphics.ResetForTests();
            LegacyScene.Current = previous;
            File.Delete(file);
        }
    }
}
