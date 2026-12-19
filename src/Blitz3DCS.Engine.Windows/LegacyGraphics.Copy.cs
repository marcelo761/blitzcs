namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    /// <summary>
    /// Copies a pivot/mesh hierarchy with independent transforms and shared mesh geometry.
    /// The new root keeps the source's local transform under the requested parent.
    /// </summary>
    private static int CopyEntityCore(int entity, int parent)
    {
        CheckThreadIfStarted();
        var scene = RequireScene();
        var sourceIds = scene.GetSubtreeEntityIds(entity);
        if (sourceIds.Any(Cameras.ContainsKey))
            throw new NotSupportedException("Copying a camera hierarchy is not implemented by this graphics runtime.");
        ValidateAnimationCopy(sourceIds);

        // MeshModel copies share the whole geometry representation, including
        // its surface list. Validate reference-count growth before modifying the scene.
        var meshGroups = sourceIds.Where(MeshEntities.ContainsKey)
            .Select(id => MeshEntities[id].Geometry).GroupBy(geometry => geometry);
        foreach (var group in meshGroups)
            _ = checked(group.Key.References + group.Count());

        var copy = scene.CopyEntity(entity, parent);
        var copyIds = scene.GetSubtreeEntityIds(copy);
        for (var index = 0; index < sourceIds.Length; index++)
        {
            CopyLightState(sourceIds[index], copyIds[index]);
            if (MirrorEntities.Contains(sourceIds[index])) MirrorEntities.Add(copyIds[index]);
            if (Bsps.TryGetValue(sourceIds[index], out var bsp))
            {
                bsp.References++;
                Bsps.Add(copyIds[index], bsp);
            }
            if (!MeshEntities.TryGetValue(sourceIds[index], out var mesh)) continue;
            // MD2 frames mutate positions. Give each playback cursor its own geometry.
            bool independent = Md2Models.TryGetValue(sourceIds[index], out var animation);
            var copiedMesh = new MeshEntity(copyIds[index], independent ? null : mesh.Geometry);
            copiedMesh.Material = mesh.Material.Copy();
            copiedMesh.Order = mesh.Order;
            copiedMesh.AutoFade = mesh.AutoFade;
            if (mesh.Plane is { } plane) copiedMesh.Plane = new PlaneState(plane.Segments);
            MeshEntities.Add(copiedMesh.Entity, copiedMesh);
            NoteMeshAdded(copiedMesh.Entity);
            if (independent)
            {
                AddMesh(sourceIds[index], copyIds[index]);
                Md2Models.Add(copyIds[index], animation!.Copy());
            }
            else copiedMesh.Geometry.References++;
            CopySpriteState(sourceIds[index], copyIds[index]);
            if (Terrains.TryGetValue(sourceIds[index], out var terrain)) Terrains.Add(copyIds[index], terrain);
        }
        CopyAnimatedModels(sourceIds, copyIds);
        return copy;
    }
}
