namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    /// <summary>
    /// Copies a hierarchy with independent transforms and shared mesh geometry. As in Object::copy, each entity is
    /// cloned by its own class: cameras, lights and terrains do not override clone() in the source runtime, so their
    /// copies are plain objects (EntityClass "Pivot"). The new root keeps the source's local transform under the
    /// requested parent.
    /// </summary>
    private static int CopyEntityCore(int entity, int parent)
    {
        CheckThreadIfStarted();
        var scene = RequireScene();
        var sourceIds = scene.GetSubtreeEntityIds(entity);
        ValidateAnimationCopy(sourceIds);

        // MeshModel copies share the whole geometry representation, including
        // its surface list. Validate reference-count growth before modifying the scene.
        var meshGroups = sourceIds.Where(id => MeshEntities.ContainsKey(id) && !Terrains.ContainsKey(id))
            .Select(id => MeshEntities[id].Geometry).GroupBy(geometry => geometry);
        foreach (var group in meshGroups)
            _ = checked(group.Key.References + group.Count());

        var copy = scene.CopyEntity(entity, parent);
        var copyIds = scene.GetSubtreeEntityIds(copy);
        for (var index = 0; index < sourceIds.Length; index++)
        {
            if (MirrorEntities.Contains(sourceIds[index])) MirrorEntities.Add(copyIds[index]);
            if (Bsps.TryGetValue(sourceIds[index], out var bsp))
            {
                bsp.References++;
                Bsps.Add(copyIds[index], bsp);
            }
            if (Terrains.ContainsKey(sourceIds[index]) || !MeshEntities.TryGetValue(sourceIds[index], out var mesh)) continue;
            // MD2 frames mutate positions. Give each playback cursor its own geometry.
            bool independent = Md2Models.TryGetValue(sourceIds[index], out var animation);
            var copiedMesh = new MeshEntity(copyIds[index], independent ? null : mesh.Geometry);
            copiedMesh.Material = mesh.Material.Copy();
            copiedMesh.Order = mesh.Order;
            copiedMesh.AutoFade = mesh.AutoFade;
            copiedMesh.CapturedAlpha = mesh.CapturedAlpha;
            if (mesh.Plane is { } plane) copiedMesh.Plane = new PlaneState(plane.Segments);
            MeshEntities.Add(copiedMesh.Entity, copiedMesh);
            NoteMeshAdded(copiedMesh.Entity);
            if (independent)
            {
                AddMesh(sourceIds[index], copyIds[index]);
                var copiedAnimation = animation!.Copy();
                Md2Models.Add(copyIds[index], copiedAnimation);
                copiedAnimation.Write(GetSurface(copyIds[index], 1), VertexCoords, VertexNormal);
            }
            else copiedMesh.Geometry.References++;
            CopySpriteState(sourceIds[index], copyIds[index]);
        }
        CopyAnimatedModels(sourceIds, copyIds);
        return copy;
    }
}
