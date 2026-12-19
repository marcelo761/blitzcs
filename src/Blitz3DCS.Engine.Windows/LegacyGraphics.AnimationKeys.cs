using System.Numerics;
using System.Runtime.CompilerServices;
using Blitz3DCS.Engine;

namespace Blitz3DCS.Engine.Windows;

/// <summary>
/// Keyframe sequences built at run time: SetAnimKey, AddAnimSeq and LoadAnimSeq (bbblitz3d.cpp:1423-1486,
/// animator.cpp:18-66). Blitz3D keeps one key set per sequence. Here every new sequence receives its own frame
/// range on the model's key timeline, beyond all existing keys, and playback clips keys to that range exactly as
/// Animation(keys, first, last) does, so sequences never see each other's keys.
/// </summary>
public static partial class LegacyGraphics
{
    // Keys recorded by SetAnimKey wait in the object's current Animation until AddAnimSeq captures them.
    private static readonly Dictionary<int, List<B3dAnimationKey>> PendingAnimationKeys = [];
    private static readonly ConditionalWeakTable<B3dModel, StrongBox<int>> NextFreeAnimationFrame = new();

    /// <summary>Records the entity's current local position, rotation and/or scale as keys at a frame.</summary>
    public static void SetAnimKey(int entity, int frame, int positionKey = 1, int rotationKey = 1, int scaleKey = 1)
    {
        CheckThreadIfStarted();
        var pose = RequireScene().GetLocalPose(entity);
        if (!PendingAnimationKeys.TryGetValue(entity, out var keys)) PendingAnimationKeys[entity] = keys = [];
        keys.Add(new B3dAnimationKey(0, frame,
            positionKey != 0 ? new B3dVector3(pose.Position.X, pose.Position.Y, pose.Position.Z) : null,
            scaleKey != 0 ? new B3dVector3(pose.Scale.X, pose.Scale.Y, pose.Scale.Z) : null,
            rotationKey != 0 ? new B3dQuaternion(pose.RotationW, pose.RotationX, pose.RotationY, pose.RotationZ) : null));
    }

    /// <summary>
    /// Adds a sequence of the given length made from the keys each object of the hierarchy recorded with SetAnimKey,
    /// creating an animator for the entity and its descendants when it has none. Returns the new sequence index.
    /// </summary>
    public static int AddAnimSeq(int entity, int length)
    {
        CheckThreadIfStarted();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        var scene = RequireScene();
        if (!AnimatedModels.TryGetValue(entity, out var model))
        {
            model = CreateKeyframeAnimator(scene, entity);
            AnimatedModels.Add(entity, model);
        }
        var offset = ReserveAnimationFrames(model.Model, length);
        var nodes = model.Pose.SourceNodes;
        for (var index = 0; index < model.Entities.Length; index++)
        {
            if (!PendingAnimationKeys.Remove(model.Entities[index], out var keys)) continue;
            foreach (var key in keys) nodes[index].Keys.Add(key with { Frame = checked(offset + key.Frame) });
        }
        return AppendSequence(model, offset, length);
    }

    /// <summary>
    /// Appends the animation sequences of a model file to an animated entity, matching objects by name.
    /// Returns the index of the last sequence, or -1 when the entity has no animation.
    /// </summary>
    public static int LoadAnimSeq(int entity, string file)
    {
        CheckThreadIfStarted();
        ArgumentNullException.ThrowIfNull(file);
        if (!AnimatedModels.TryGetValue(entity, out var model)) return -1;
        var path = Path.GetFullPath(Blitz3DCS.Runtime.LegacyFiles.AssetPath(file));
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".b3d" or ".x" or ".3ds")) return model.Playback.SequenceCount - 1;
        B3dModel source;
        try
        {
            using var stream = File.OpenRead(path);
            source = ReadModelData(stream, path, preserveAnimation: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return model.Playback.SequenceCount - 1;
        }
        var frames = (source.Animation ?? source.FileAnimation)?.FrameCount ?? 0;
        if (frames <= 0) return model.Playback.SequenceCount - 1;

        var sourcePose = new B3dPose(source);
        var sourceNodes = sourcePose.SourceNodes;
        var offset = ReserveAnimationFrames(model.Model, frames);
        var scene = RequireScene();
        var nodes = model.Pose.SourceNodes;
        for (var index = 0; index < model.Entities.Length; index++)
        {
            var name = scene.EntityName(model.Entities[index]);
            var match = Array.Find(sourceNodes, node => node.Name == name);
            if (match is null) continue;
            foreach (var key in match.Keys)
                if (key.Frame >= 0 && key.Frame <= frames)
                    nodes[index].Keys.Add(key with { Frame = checked(offset + key.Frame) });
        }
        return AppendSequence(model, offset, frames);
    }

    private static int AppendSequence(AnimatedModel model, int offset, int length)
    {
        // Copies made by CopyEntity share the key timeline; the new range lies beyond all of their sequences.
        foreach (var other in AnimatedModels.Values)
            if (ReferenceEquals(other.Model, model.Model)) other.Pose.RebuildTracks();
        return model.Playback.AddSequenceRange(offset, checked(offset + length));
    }

    private static int ReserveAnimationFrames(B3dModel model, int length)
    {
        var next = NextFreeAnimationFrame.GetValue(model, static m =>
        {
            var last = (m.Animation ?? m.FileAnimation)?.FrameCount ?? 0;
            void Visit(B3dNode node)
            {
                foreach (var key in node.Keys) last = Math.Max(last, key.Frame);
                foreach (var child in node.Children) Visit(child);
            }
            Visit(m.Root);
            return new StrongBox<int>(checked(last + 1));
        });
        var offset = next.Value;
        // Leave one empty frame so neighbouring ranges never share a boundary key.
        next.Value = checked(offset + length + 1);
        return offset;
    }

    /// <summary>An animator over an entity and its descendants in child order, like Animator::addObjs.</summary>
    private static AnimatedModel CreateKeyframeAnimator(SceneGraph scene, int entity)
    {
        var entities = new List<int>();
        var root = AddNode(entity);
        var model = new B3dModel(0, root, [], [], null, null);
        var pose = new B3dPose(model);
        var locals = new SceneLocalPose[entities.Count];
        var current = new Matrix4x4[entities.Count];
        var previous = new Matrix4x4[entities.Count];
        for (var index = 0; index < entities.Count; index++)
        {
            locals[index] = scene.GetLocalPose(entities[index]);
            current[index] = previous[index] = ToWorldMatrix(scene.GetWorldTransform(entities[index]));
        }
        var playback = new B3dAnimationPlayback(model);
        return new AnimatedModel(model, entities.ToArray(), pose, playback, locals, current, previous, []);

        B3dNode AddNode(int id)
        {
            entities.Add(id);
            var local = scene.GetLocalPose(id);
            var node = new B3dNode
            {
                Name = scene.EntityName(id),
                Position = new(local.Position.X, local.Position.Y, local.Position.Z),
                Scale = new(local.Scale.X, local.Scale.Y, local.Scale.Z),
                Rotation = new(local.RotationW, local.RotationX, local.RotationY, local.RotationZ)
            };
            for (var child = 1; child <= scene.CountChildren(id); child++)
                node.Children.Add(AddNode(scene.GetChild(id, child)));
            return node;
        }
    }

    private static void ResetAnimationKeys() => PendingAnimationKeys.Clear();
}
