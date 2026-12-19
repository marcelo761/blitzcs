using System.Numerics;
using Blitz3DCS.Engine;
using Blitz3DCS.Graphics.D3D11;

namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    public static void Animate(int entity, int mode = 1, float speed = 1, int sequence = 0, float transition = 0)
    {
        CheckThreadIfStarted();
        var model = RequireAnimation(entity);
        if (mode == 0 && speed == 0)
        {
            model.Playback.Animate(B3dAnimationMode.Stopped, 0);
            return;
        }
        var scene = RequireScene();
        if (transition > 0)
            for (var index = 0; index < model.Entities.Length; index++)
                model.TransitionFrom[index] = scene.GetLocalPose(model.Entities[index]);
        model.Playback.Animate((B3dAnimationMode)mode, speed, sequence, transition);
        model.Playback.EvaluateInto(model.Pose);
        if (model.Playback.IsTransitioning)
            model.Pose.Nodes.CopyTo(model.TransitionDest!);
        else
            ApplyAnimatedPose(model, scene);
    }

    public static void SetAnimTime(int entity, float time, int sequence = 0)
    {
        CheckThreadIfStarted();
        var model = RequireAnimation(entity);
        model.Playback.SetAnimTime(time, sequence);
        model.Playback.EvaluateInto(model.Pose);
        ApplyAnimatedPose(model, RequireScene());
    }

    public static int ExtractAnimSeq(int entity, int firstFrame, int lastFrame, int sequence = 0)
    {
        CheckThreadIfStarted();
        if (!TryAnimation(entity, out var model)) return -1;
        var source = model.Playback.GetSequenceRange(sequence);
        return model.Playback.AddSequenceRange(checked(source.FirstFrame + firstFrame), checked(source.FirstFrame + lastFrame));
    }

    public static int AnimSeq(int entity) => TryAnimation(entity, out var model) ? model.Playback.SequenceIndex : -1;
    public static float AnimTime(int entity) => TryAnimation(entity, out var model) ? model.Playback.SequenceTime : -1;
    public static int AnimLength(int entity) => TryAnimation(entity, out var model) ? model.Playback.SequenceLength : -1;
    public static int Animating(int entity) => TryAnimation(entity, out var model) && model.Playback.IsAnimating ? 1 : 0;

    private static bool TryAnimation(int entity, out AnimatedModel model)
    {
        CheckThreadIfStarted();
        _ = RequireScene().GetLocalPose(entity);
        return AnimatedModels.TryGetValue(entity, out model!) && model.Playback.SequenceCount != 0;
    }

    private static AnimatedModel RequireAnimation(int entity) => TryAnimation(entity, out var model) ? model
        : throw new InvalidOperationException("Entity has no animation.");

    private static void ApplyAnimatedPose(AnimatedModel model, SceneGraph scene)
    {
        var nodes = model.Pose.Nodes;
        for (var index = 0; index < nodes.Length; index++)
            scene.ApplyAnimationPose(model.Entities[index], nodes[index]);
        // Skinning only depends on the entity world matrices, which PrepareAnimatedGeometry compares
        // against the previous frame, so an unchanged pose skips deformation and upload.
    }

    private static void UpdateAnimations(SceneGraph scene, float elapsed)
    {
        foreach (var model in AnimatedModels.Values)
        {
            EngineStats.Add(EngineStats.AnimModels);
            if (!scene.IsVisibleInHierarchy(model.Root) || !model.Playback.IsAnimating) continue;
            var poseStart = EngineProfile.Enabled ? EngineProfile.Now() : 0;
            EngineStats.Add(EngineStats.AnimActive);
            EngineProfile.Count(EngineProfile.SkinBones, model.Entities.Length);
            model.Playback.Update(elapsed);
            if (!model.Playback.IsTransitioning)
            {
                model.Playback.EvaluateInto(model.Pose);
                ApplyAnimatedPose(model, scene);
                if (EngineProfile.Enabled) EngineProfile.AddSince(EngineProfile.SkinPose, poseStart);
                continue;
            }
            var fraction = model.Playback.TransitionProgress;
            for (var index = 0; index < model.Entities.Length; index++)
            {
                var from = model.TransitionFrom[index];
                var destination = model.TransitionDest![index];
                var rotation = Quaternion.Slerp(new Quaternion(from.RotationX, from.RotationY, from.RotationZ, from.RotationW),
                    new Quaternion(destination.LocalRotation.X, destination.LocalRotation.Y, destination.LocalRotation.Z, destination.LocalRotation.W), fraction);
                scene.ApplyAnimationPose(model.Entities[index], destination with
                {
                    LocalPosition = Interpolate(from.Position, destination.LocalPosition, fraction),
                    LocalScale = Interpolate(from.Scale, destination.LocalScale, fraction),
                    LocalRotation = new B3dQuaternion(rotation.W, rotation.X, rotation.Y, rotation.Z)
                });
            }
            model.SkinDirty = true;
            if (EngineProfile.Enabled) EngineProfile.AddSince(EngineProfile.SkinPose, poseStart);
        }
    }

    private static B3dVector3 Interpolate(SceneVector3 from, B3dVector3 to, float fraction) =>
        new(from.X + (to.X - from.X) * fraction, from.Y + (to.Y - from.Y) * fraction, from.Z + (to.Z - from.Z) * fraction);

    internal static void PrepareAnimatedGeometry(Matrix4x4? viewProjection = null)
    {
        var cullSkin = viewProjection is not null;
        var scene = RequireScene();
        foreach (var model in AnimatedModels.Values)
        {
            if (!scene.IsVisibleInHierarchy(model.Root)) { EngineProfile.Count(EngineProfile.SkinSkipped); continue; }
            EngineProfile.Count(EngineProfile.SkinModels);
            var worldStart = EngineProfile.Enabled ? EngineProfile.Now() : 0;
            var changed = model.SkinDirty;
            for (var index = 0; index < model.Entities.Length; index++)
            {
                // MeshModel::render skins with each bone's render transform, so a RenderWorld tween moves bones too.
                var world = ToWorldMatrix(scene.GetRenderTransform(model.Entities[index]));
                model.CurrentWorld[index] = world;
                changed |= world != model.PreviousWorld[index];
                model.PreviousWorld[index] = world;
            }
            if (EngineProfile.Enabled) EngineProfile.AddSince(EngineProfile.SkinWorld, worldStart);
            foreach (var mesh in model.Meshes)
            {
                if (mesh.Skin is null) continue;
                mesh.Dirty |= changed;
                if (!mesh.Dirty) { EngineProfile.Count(EngineProfile.SkinClean); continue; }
                if (!scene.IsVisibleInHierarchy(mesh.Entity)) { EngineProfile.Count(EngineProfile.SkinSkipped); continue; }
                mesh.SkinCulled = false;
                if (cullSkin && IsSkinOutsideView(model, mesh, viewProjection!.Value))
                {
                    // Stays Dirty: deformed on the first frame it is back in view. The draw pass skips it meanwhile.
                    mesh.SkinCulled = true;
                    EngineProfile.Count(EngineProfile.SkinSkipped);
                    continue;
                }
                var deformStart = EngineProfile.Enabled ? EngineProfile.Now() : 0;
                EngineProfile.Count(EngineProfile.SkinMeshes);
                EngineProfile.Count(EngineProfile.SkinVerts, mesh.Positions.Length);
                DeformMeshFused(model, mesh);
                mesh.Dirty = false;
                if (EngineProfile.Enabled) EngineProfile.AddSince(EngineProfile.SkinDeform, deformStart);
            }
            model.SkinDirty = false;
        }
    }

    // Conservative: only true when the posed bone-influence bounds lie fully outside the frustum.
    private static bool IsSkinOutsideView(AnimatedModel model, AnimatedMesh mesh, in Matrix4x4 viewProjection)
    {
        var skin = mesh.Skin!;
        skin.PrepareFrame(model.CurrentWorld);
        if (!skin.TryGetSkinnedBounds(out var minimum, out var maximum)) return false;
        return !BoxIntersectsClipVolume(minimum, maximum, model.CurrentWorld[mesh.NodeIndex] * viewProjection);
    }

    // Bone matrices once per mesh, then one pass per surface straight into its GPU vertex array.
    private static void DeformMeshFused(AnimatedModel model, AnimatedMesh mesh)
    {
        var skin = mesh.Skin!;
        skin.PrepareFrame(model.CurrentWorld);
        foreach (var surface in mesh.Surfaces)
        {
            var sink = new PackSink { Dest = surface.Vertices, Base = surface.BaseSurfaceVertices, Positions = mesh.Positions };
            skin.SkinInto(surface.VertexMap, surface.SourceNormalVectors, ref sink);
            surface.UploadDirty = true;
        }
    }

    private struct PackSink : ISkinSink
    {
        public D3D11Vertex[] Dest;
        public D3D11Vertex[] Base;
        public B3dVector3[] Positions;

        public void Write(int slot, int meshVertex, Vector3 position, Vector3 normal)
        {
            ref readonly var source = ref Base[slot];
            Dest[slot] = new D3D11Vertex(position, source.Color, normal, source.TexCoord, source.TexCoord2);
            Positions[meshVertex] = new B3dVector3(position.X, position.Y, position.Z);
        }
    }

    private static D3D11Mesh AnimatedGpuMesh(D3D11Renderer renderer, AnimatedSurface surface)
    {
        if (surface.GpuMesh is null)
            surface.GpuMesh = renderer.CreateDynamicMesh(surface.Vertices, surface.Indices);
        else if (surface.UploadDirty)
        {
            var uploadStart = EngineProfile.Enabled ? EngineProfile.Now() : 0;
            renderer.UpdateMeshVertices(surface.GpuMesh, surface.Vertices);
            EngineProfile.Count(EngineProfile.SkinUploads);
            if (EngineProfile.Enabled) EngineProfile.AddSince(EngineProfile.SkinUpload, uploadStart);
        }
        surface.UploadDirty = false;
        return surface.GpuMesh;
    }

    private static void CloseAnimatedGpuMeshes()
    {
        foreach (var model in AnimatedModels.Values)
            foreach (var mesh in model.Meshes)
                foreach (var surface in mesh.Surfaces)
                {
                    surface.GpuMesh?.Dispose();
                    surface.GpuMesh = null;
                    surface.UploadDirty = true;
                }
    }

    private static void ReleaseAnimatedModels(IReadOnlyCollection<int> subtree)
    {
        foreach (var entity in subtree)
        {
            if (!AnimatedModels.Remove(entity, out var model)) continue;
            foreach (var mesh in model.Meshes)
                foreach (var surface in mesh.Surfaces)
                    surface.GpuMesh?.Dispose();
        }
    }

    private static void ValidateAnimationCopy(IReadOnlyCollection<int> sourceIds)
    {
        foreach (var model in AnimatedModels.Values)
        {
            if (sourceIds.Contains(model.Root)) continue;
            foreach (var (start, count) in CopiedModelSubtrees(model, sourceIds))
                for (var i = start; i < start + count; i++)
                    if (!sourceIds.Contains(model.Entities[i]))
                        // Object::copy maps each bone through getLastCopy(); a bone moved out of the copied
                        // hierarchy has no copy, so the source runtime has nothing valid to bind either.
                        throw new InvalidOperationException("A copied skinned mesh has a bone outside the copied hierarchy.");
        }
    }

    /// <summary>
    /// The model subtrees (preorder start and node count) whose root node is copied while its parent node is not and
    /// that contain a skinned mesh. In the source runtime a skinned mesh owns the animator of its bones, so copying it
    /// copies that animator.
    /// </summary>
    private static IEnumerable<(int Start, int Count)> CopiedModelSubtrees(AnimatedModel model, IReadOnlyCollection<int> sourceIds)
    {
        var parents = model.Pose.ParentIndices;
        for (var index = 1; index < model.Entities.Length; index++)
        {
            if (!sourceIds.Contains(model.Entities[index]) || sourceIds.Contains(model.Entities[parents[index]])) continue;
            var end = index + 1;
            while (end < parents.Length && IsNodeDescendant(parents, end, index)) end++;
            if (model.Meshes.Any(mesh => mesh.Skin is not null && mesh.NodeIndex >= index && mesh.NodeIndex < end))
                yield return (index, end - index);
        }
    }

    private static bool IsNodeDescendant(int[] parents, int node, int ancestor)
    {
        for (var current = parents[node]; current >= 0; current = parents[current])
            if (current == ancestor) return true;
        return false;
    }

    private static void CopyAnimatedModels(int[] sourceIds, int[] copyIds)
    {
        var scene = RequireScene();
        var mapping = new Dictionary<int, int>(sourceIds.Length);
        for (var i = 0; i < sourceIds.Length; i++) mapping.Add(sourceIds[i], copyIds[i]);
        foreach (var source in AnimatedModels.Values.ToArray())
        {
            if (mapping.ContainsKey(source.Root)) continue;
            foreach (var (start, count) in CopiedModelSubtrees(source, sourceIds))
                CopyAnimatedSubtree(source, start, count, mapping);
        }
        foreach (var sourceId in sourceIds)
        {
            if (!AnimatedModels.TryGetValue(sourceId, out var source)) continue;
            var pose = new B3dPose(source.Model);
            B3dAnimationEvaluator.EvaluateInto(source.Model, 0, pose);
            var entities = new int[source.Entities.Length];
            var locals = new SceneLocalPose[entities.Length];
            var current = new Matrix4x4[entities.Length];
            var previous = new Matrix4x4[entities.Length];
            for (var i = 0; i < entities.Length; i++)
            {
                entities[i] = mapping[source.Entities[i]];
                locals[i] = scene.GetLocalPose(entities[i]);
                current[i] = previous[i] = ToWorldMatrix(scene.GetWorldTransform(entities[i]));
            }
            var meshes = new List<AnimatedMesh>(source.Meshes.Count);
            var copy = new AnimatedModel(source.Model, entities, pose, source.Playback.Copy(), locals, current, previous, meshes)
            { TransitionDest = pose.Nodes.ToArray() };
            foreach (var sourceMesh in source.Meshes)
            {
                var mesh = new AnimatedMesh(mapping[sourceMesh.Entity], sourceMesh.NodeIndex,
                    sourceMesh.Skin is null ? null : new B3dSkinningBuffer(pose, sourceMesh.Skin.MeshNode),
                    new B3dVector3[sourceMesh.Positions.Length], new B3dVector3[sourceMesh.Normals.Length]);
                foreach (var sourceSurface in sourceMesh.Surfaces)
                    mesh.Surfaces.Add(new AnimatedSurface(sourceSurface.Handle, sourceSurface.BaseSurfaceVertices,
                        (D3D11Vertex[])sourceSurface.BaseSurfaceVertices.Clone(), sourceSurface.Indices,
                        sourceSurface.IdentityMap ? null : sourceSurface.VertexMap));
                meshes.Add(mesh);
                GetMesh(mesh.Entity).Animated = mesh;
            }
            AnimatedModels.Add(copy.Root, copy);
        }
    }

    private static void CopyAnimatedSubtree(AnimatedModel source, int start, int count, Dictionary<int, int> mapping)
    {
        var scene = RequireScene();
        var node = source.Pose.SourceNodes[start];
        var model = new B3dModel(source.Model.Version, node, source.Model.Textures, source.Model.Brushes,
            node.Animation ?? source.Model.Animation, source.Model.FileAnimation);
        var pose = new B3dPose(model);
        B3dAnimationEvaluator.EvaluateInto(model, 0, pose);
        var entities = new int[count];
        var locals = new SceneLocalPose[count];
        var current = new Matrix4x4[count];
        var previous = new Matrix4x4[count];
        for (var i = 0; i < count; i++)
        {
            entities[i] = mapping[source.Entities[start + i]];
            locals[i] = scene.GetLocalPose(entities[i]);
            current[i] = previous[i] = ToWorldMatrix(scene.GetWorldTransform(entities[i]));
        }
        var meshes = new List<AnimatedMesh>();
        var copy = new AnimatedModel(model, entities, pose, source.Playback.CopyFor(model), locals, current, previous, meshes)
        { TransitionDest = pose.Nodes.ToArray() };
        foreach (var sourceMesh in source.Meshes)
        {
            if (sourceMesh.NodeIndex < start || sourceMesh.NodeIndex >= start + count) continue;
            var mesh = new AnimatedMesh(mapping[sourceMesh.Entity], sourceMesh.NodeIndex - start,
                sourceMesh.Skin is null ? null : new B3dSkinningBuffer(pose, sourceMesh.Skin.MeshNode),
                new B3dVector3[sourceMesh.Positions.Length], new B3dVector3[sourceMesh.Normals.Length]);
            foreach (var sourceSurface in sourceMesh.Surfaces)
                mesh.Surfaces.Add(new AnimatedSurface(sourceSurface.Handle, sourceSurface.BaseSurfaceVertices,
                    (D3D11Vertex[])sourceSurface.BaseSurfaceVertices.Clone(), sourceSurface.Indices,
                    sourceSurface.IdentityMap ? null : sourceSurface.VertexMap));
            meshes.Add(mesh);
            GetMesh(mesh.Entity).Animated = mesh;
        }
        AnimatedModels.Add(copy.Root, copy);
    }
}
