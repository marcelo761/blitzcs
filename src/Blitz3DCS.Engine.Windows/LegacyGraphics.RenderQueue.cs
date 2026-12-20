using System.Numerics;
using Blitz3DCS.Engine;
using Blitz3DCS.Graphics.D3D11;

namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    private static SceneDraw[] _sceneDraws = new SceneDraw[256];
    private static int _sceneDrawCount;
    private static int[] _drawOrder = new int[256];
    private static readonly SceneDrawIndexComparer IndexComparer = new();
    private static readonly List<int> RenderTraversal = [];
    private static int _trianglesRendered;

    public static void EntityOrder(int entity, int order)
    {
        CheckThreadIfStarted();
        RequireScene().GetWorldTransform(entity);
        if (Cameras.TryGetValue(entity, out var camera)) camera.Order = order;
        else if (MeshEntities.TryGetValue(entity, out var mesh)) mesh.Order = order;
    }

    public static void EntityAutoFade(int entity, float near, float far)
    {
        CheckThreadIfStarted();
        GetMesh(entity).AutoFade = (near, far);
    }

    private static void ClearSceneDraws()
    {
        Array.Clear(_sceneDraws, 0, _sceneDrawCount);
        _sceneDrawCount = 0;
    }

    public static int TrisRendered() => _trianglesRendered;

    /// <summary>Walks the visible hierarchy, culls, and fills <see cref="_sceneDraws"/> (unsorted). <paramref name="optimized"/> false is the reference implementation used by differential tests.</summary>
    internal static void BuildSceneDraws(SceneGraph scene, CameraState camera, Matrix4x4 cameraWorld,
        Matrix4x4 view, Matrix4x4 projection, bool optimized)
    {
        _sceneDrawCount = 0;
        _trianglesRendered = 0;
        var eye = new Vector3(cameraWorld.M41, cameraWorld.M42, cameraWorld.M43);
        if (optimized) scene.CopyVisibleEntityWorlds(RenderTraversal, RenderWorlds);
        else scene.CopyVisibleEntityIds(RenderTraversal);
        if (EngineProfile.Enabled) _tally.Visited += RenderTraversal.Count;
        var hasSprites = !optimized || Sprites.Count != 0;
        for (var entityIndex = 0; entityIndex < RenderTraversal.Count; entityIndex++)
        {
            var id = RenderTraversal[entityIndex];
            if (!MeshEntities.TryGetValue(id, out var entity)) continue;
            // Model::beginRender: a tween below one blends the entity alpha from its CaptureWorld value.
            var entityAlpha = entity.Material.Color.W;
            if (scene.IsTweening && entityAlpha != entity.CapturedAlpha)
                entityAlpha = (entityAlpha - entity.CapturedAlpha) * scene.RenderTween + entity.CapturedAlpha;
            if (!(entityAlpha > 0)) continue;
            if (EngineProfile.Enabled) _tally.Meshes++;
            var entityWorld = ToWorldMatrix(optimized && !scene.IsTweening ? RenderWorlds[entityIndex] : scene.GetRenderTransform(id));
            var distanceSquared = Vector3.DistanceSquared(eye, new Vector3(entityWorld.M41, entityWorld.M42, entityWorld.M43));
            var fade = 1f;
            if (entity.AutoFade is { } range)
            {
                var distance = MathF.Sqrt(distanceSquared);
                if (distance >= range.Far) { if (EngineProfile.Enabled) _tally.CullDist++; continue; }
                if (distance >= range.Near) fade = 1 - (distance - range.Near) / (range.Far - range.Near);
                if (fade <= 0) { if (EngineProfile.Enabled) _tally.CullDist++; continue; }
            }
            if (entity.Animated is { SkinCulled: true }) { if (EngineProfile.Enabled) _tally.CullFrustum++; continue; }
            SpriteState? sprite = null;
            var isSprite = hasSprites && Sprites.TryGetValue(id, out sprite);
            var world = isSprite ? BuildSpriteWorldMatrix(sprite!, entityWorld, cameraWorld) : entityWorld;
            var wvp = world * view * projection;
            if (entity.Plane is not null)
            {
                if (!PreparePlane(entity, world, cameraWorld, camera)) { if (EngineProfile.Enabled) _tally.CullFrustum++; continue; }
            }
            var surfaces = entity.Geometry.SurfaceStates;
            // A BSP level is drawn through Q3BSPRep::render's cluster and frustum culling instead of as a whole mesh.
            var bspOrder = Bsps.Count == 0 || isSprite ? null : CullBsp(id, surfaces, world, cameraWorld, wvp);
            // A terrain is refined for this camera (TerrainRep::render); it has no geometry of its own to cull.
            TerrainView? terrainView = null;
            if (entity.Geometry.Terrain is { } terrain && !isSprite)
            {
                terrainView = RefineTerrain(id, terrain, world, cameraWorld, wvp);
                if (terrainView is null) { if (EngineProfile.Enabled) _tally.CullFrustum++; continue; }
            }
            else if (bspOrder is null && !isSprite && entity.Plane is null && !IsMeshVisible(entity, wvp)) { if (EngineProfile.Enabled) _tally.CullFrustum++; continue; }
            var surfaceCount = bspOrder?.Count ?? entity.SurfaceHandles.Count;
            for (var position = 0; position < surfaceCount; position++)
            {
                var index = bspOrder?[position] ?? position;
                var surface = optimized ? surfaces[index] : Surfaces[entity.SurfaceHandles[index]];
                if (surface.Indices.Count == 0 && entity.Plane is null && terrainView is null) continue;
                var material = entity.Material;
                ValidateComposedMaterial(surface.Material, material);
                var stages = 0;
                var transparent = false;
                var masked = false;
                for (var stage = 0; stage < RenderLayers.Length; stage++)
                {
                    var texture = material.Textures[stage] ?? surface.Material.Textures[stage];
                    if (texture is null) continue;
                    if (EngineProfile.Enabled) masked |= texture.Masked;
                    stages = stage + 1;
                    transparent |= texture.UseAlpha && !texture.Masked;
                }
                var color = ComposeColor(surface.Material, material);
                color.W = surface.Material.Color.W * entityAlpha * fade;
                var blend = ResolveMaterialBlend(ComposeBlend(surface.Material, material), stages, transparent,
                    color.W, surface.Material.Effects | material.Effects);
                if (EngineProfile.Enabled) _tally.Category(blend, isSprite, masked, entity.Animated is { Skin: not null });
                if (_sceneDrawCount == _sceneDraws.Length)
                    Array.Resize(ref _sceneDraws, _sceneDraws.Length * 2);
                // Filled in place: assigning a whole SceneDraw (~200 bytes holding references) went through a
                // write-barrier bulk copy for every draw.
                ref var draw = ref _sceneDraws[_sceneDrawCount++];
                draw.Entity = entity; draw.Surface = surface; draw.SurfaceIndex = index;
                draw.World = world; draw.WorldViewProjection = wvp; draw.Color = color; draw.Blend = blend;
                draw.Order = entity.Order; draw.DistanceSquared = distanceSquared; draw.EntityIndex = entityIndex;
                draw.BspView = bspOrder is null ? null : Bsps[id].Views[id][index]; draw.TerrainView = terrainView;
            }
        }
    }

    // legacy: reference implementation used by differential tests.
    private static void SortSceneDraws(bool legacy)
    {
        var drawCount = _sceneDrawCount;
        var draws = _sceneDraws;
        if (_drawOrder.Length < drawCount) _drawOrder = new int[draws.Length];
        var order = _drawOrder;
        for (var i = 0; i < drawCount; i++) order[i] = i;
        if (legacy)
            Array.Sort(draws, 0, drawCount, SceneDrawComparer.Instance);
        else
        {
            IndexComparer.Draws = draws;
            Array.Sort(order, 0, drawCount, IndexComparer);
            IndexComparer.Draws = null;
        }
    }

    private static readonly List<SceneTransform> RenderWorlds = [];

    /// <summary>Test hook: the draw sequence (submit order) produced by the legacy or the optimized path.</summary>
    internal static List<(int Entity, int SurfaceIndex, Matrix4x4 World, Matrix4x4 Wvp, Vector4 Color, int Blend)>
        SnapshotSceneDrawsForTesting(int cameraEntity, int width, int height, bool optimized)
    {
        var scene = RequireScene();
        var camera = GetCamera(cameraEntity);
        var cameraWorld = ToWorldMatrix(scene.GetWorldTransform(cameraEntity));
        Matrix4x4.Invert(cameraWorld, out var view);
        var projection = CreateCameraProjection(camera, width, height);
        BuildSceneDraws(scene, camera, cameraWorld, view, projection, optimized);
        SortSceneDraws(legacy: !optimized);
        var result = new List<(int, int, Matrix4x4, Matrix4x4, Vector4, int)>();
        for (var i = 0; i < _sceneDrawCount; i++)
        {
            ref readonly var draw = ref _sceneDraws[optimized ? _drawOrder[i] : i];
            result.Add((draw.Entity.Entity, draw.SurfaceIndex, draw.World, draw.WorldViewProjection, draw.Color, draw.Blend));
        }
        ClearSceneDraws();
        return result;
    }

    private static void DrawSceneMeshes(D3D11Renderer renderer, SceneGraph scene, CameraState camera,
        Matrix4x4 cameraWorld, Matrix4x4 view, Matrix4x4 projection, D3D11Texture? target)
    {
        var traversalStart = EngineProfile.Enabled ? EngineProfile.Now() : 0;
        BuildSceneDraws(scene, camera, cameraWorld, view, projection, true);
        if (EngineProfile.Enabled) _tally.Flush();
        var drawCount = _sceneDrawCount;
        var draws = _sceneDraws;
        var sortStart = EngineProfile.Enabled ? EngineProfile.Now() : 0;
        if (EngineProfile.Enabled) EngineProfile.AddTicks(EngineProfile.RtTraverse, sortStart - traversalStart);
        EngineProfile.Count(EngineProfile.RtSurfaces, drawCount);
        EngineProfile.Count(EngineProfile.RtSortKeys, drawCount);
        SortSceneDraws(legacy: false);
        var order = _drawOrder;
        if (EngineProfile.Enabled) EngineProfile.AddSince(EngineProfile.RtSort, sortStart);
        D3D11Fog? cameraFog = null;
        if (drawCount > 0) cameraFog = GetCameraFogForRendering(camera.Entity);
        var submitStart = EngineProfile.Enabled ? EngineProfile.Now() : 0;
        if (EngineProfile.Enabled) EngineProfile.AddTicks(EngineProfile.Traversal, submitStart - traversalStart);
        // The D3D7 states the source runtime sets stay until another value replaces them: the opaque pass leaves
        // REPLACE, and the first texture stage starts as MODULATE while the others start disabled.
        var stickyBlend = 0;
        Span<int> stickyStages = stackalloc int[RenderLayers.Length];
        stickyStages[0] = 2;
        for (var drawIndex = 0; drawIndex < drawCount; drawIndex++)
        {
            ref readonly var draw = ref draws[order[drawIndex]];
            // Per-draw timestamps are too costly: time one draw in StateSampleStride and scale (phase boundaries stay exact).
            var sampled = EngineProfile.Enabled && (drawIndex & (StateSampleStride - 1)) == 0;
            var stateStart = sampled ? EngineProfile.Now() : 0;
            var material = draw.Entity.Material;
            var surfaceMaterial = draw.Surface.Material;
            var readsTarget = false;
            for (var index = 0; index < RenderLayers.Length; index++)
            {
                surfaceMaterial.UpdateLayer(index);
                material.UpdateLayer(index);
                var layer = material.Textures[index] is not null ? material.Layers[index] : surfaceMaterial.Layers[index];
                if (layer.Texture is not null)
                {
                    if (layer.Blend is >= 0 and <= 6) stickyStages[index] = layer.Blend;
                    else layer = layer with { Blend = stickyStages[index] };
                }
                RenderLayers[index] = layer;
                readsTarget |= target is not null && ReferenceEquals(layer.Texture, target);
            }
            // A screen or portal displaying this very texture cannot sample it during the render pass.
            if (readsTarget) continue;
            if (sampled) _tally.StateTicks += (EngineProfile.Now() - stateStart) * StateSampleStride;
            if (EngineProfile.Enabled) CountDrawState(in draw, surfaceMaterial.Effects | material.Effects);
            D3D11Mesh gpuMesh;
            if (draw.TerrainView is { } terrainView)
                gpuMesh = TerrainGpuMesh(renderer, terrainView);
            else if (draw.BspView is { } bspView)
                gpuMesh = BspGpuMesh(renderer, draw.Surface, bspView);
            else if (draw.Entity.Plane is { } plane)
                gpuMesh = PlaneGpuMesh(renderer, plane);
            else if (draw.Entity.Animated is { Skin: not null } animated)
                gpuMesh = AnimatedGpuMesh(renderer, animated.Surfaces[draw.SurfaceIndex]);
            else
            {
                EnsureGpuMesh(renderer, draw.Surface);
                gpuMesh = draw.Surface.GpuMesh!;
            }
            var effects = (surfaceMaterial.Effects | material.Effects) & 0xc03f;
            var fog = (effects & 8) != 0 ? null : cameraFog;
            var depthMode = draw.Order != 0 ? 2 : draw.Blend != 0 ? 1 : 0;
            if (draw.Blend is >= 0 and <= 3) stickyBlend = draw.Blend;
            var state = new D3D11LightingDrawState(effects, surfaceMaterial.Shininess + material.Shininess, stickyBlend, depthMode, _wireframe,
                material.ConditionalAmbient);
            // Blitz3D retains the brush channels as floats. Normalize at the graphics API boundary.
            // Colours, alpha and lighting are unvalidated floats in the original; a NaN channel draws as zero here.
            var color = ClampDrawColor(draw.Color);
            renderer.DrawMesh(gpuMesh, draw.WorldViewProjection, RenderLayers, stickyBlend == 1, color, fog,
                draw.World * view, state, draw.World, draw.Entity.Plane is { } activePlane ? (uint)activePlane.Grid.IndexCount : null);
            _trianglesRendered += draw.TerrainView is { } renderedTerrain ? renderedTerrain.Indices.Count / 3
                : draw.BspView is { } renderedBsp ? renderedBsp.Indices.Count / 3
                : draw.Entity.Plane is { } renderedPlane ? renderedPlane.Grid.IndexCount / 3 : draw.Surface.Indices.Count / 3;
        }
        // The renderer queues mesh draws (one constant-buffer Map per flush, instancing of consecutive compatible
        // draws); issue them here so the submit phase includes their device cost.
        if (drawCount > 0) renderer.SubmitQueuedDraws();
        if (EngineProfile.Enabled)
        {
            _tally.Flush();
            EngineProfile.Count(EngineProfile.RtUniqueMat, StatMaterialKeys.Count);
            StatMaterialKeys.Clear();
            _statHasPrevious = false;
            EngineProfile.Add(EngineProfile.Submit, submitStart);
        }
    }

    // Profiling-only state (touched only when BLITZCS_ENGINE_PROFILE=1).
    private static readonly HashSet<int> StatMaterialKeys = [];
    private static readonly D3D11TextureLayer[] StatPreviousLayers = new D3D11TextureLayer[8];
    private static int _statPreviousBlend, _statPreviousEffects, _statPreviousOrder;
    private static bool _statHasPrevious;

    private const int StateSampleStride = 8;
    private static RenderTally _tally;

    /// <summary>Counts unique material/texture sets and draws whose state equals the previous draw's (integer tallies only).</summary>
    private static void CountDrawState(in SceneDraw draw, int effects)
    {
        var hash = (draw.Blend * 31 + effects) * 31 + (draw.Order != 0 ? 1 : 0);
        var same = _statHasPrevious && _statPreviousBlend == draw.Blend && _statPreviousEffects == effects
            && _statPreviousOrder == draw.Order && LayerStats.Same(RenderLayers, StatPreviousLayers);
        for (var i = 0; i < RenderLayers.Length; i++) hash = LayerStats.Hash(hash, in RenderLayers[i]);
        StatMaterialKeys.Add(hash);
        if (same) _tally.Batchable++;
        RenderLayers.CopyTo(StatPreviousLayers, 0);
        _statPreviousBlend = draw.Blend; _statPreviousEffects = effects; _statPreviousOrder = draw.Order; _statHasPrevious = true;
    }

    private static Vector4 ClampDrawColor(Vector4 color)
    {
        static float Channel(float value) => value > 0 ? (value < 1 ? value : 1) : 0;
        return new Vector4(Channel(color.X), Channel(color.Y), Channel(color.Z), Channel(color.W));
    }

    private record struct SceneDraw(MeshEntity Entity, SurfaceState Surface, int SurfaceIndex,
        Matrix4x4 World, Matrix4x4 WorldViewProjection, Vector4 Color, int Blend, int Order,
        float DistanceSquared, int EntityIndex, BspSurfaceView? BspView = null, TerrainView? TerrainView = null)
    {
        internal readonly int Category => Order > 0 ? 0 : Order < 0 ? 3 : Blend == 0 ? 1 : 2;
    }

    private sealed class SceneDrawIndexComparer : IComparer<int>
    {
        internal SceneDraw[]? Draws;
        public int Compare(int left, int right) => SceneDrawComparer.Instance.CompareRef(in Draws![left], in Draws[right]);
    }

    private sealed class SceneDrawComparer : IComparer<SceneDraw>
    {
        internal static readonly SceneDrawComparer Instance = new();
        public int Compare(SceneDraw left, SceneDraw right) => CompareRef(in left, in right);

        internal int CompareRef(in SceneDraw left, in SceneDraw right)
        {
            var comparison = left.Category.CompareTo(right.Category);
            if (comparison != 0) return comparison;
            if (left.Category is 0 or 3)
            {
                comparison = right.Order.CompareTo(left.Order);
                if (comparison != 0) return comparison;
            }
            if (left.Category == 2)
            {
                comparison = right.DistanceSquared.CompareTo(left.DistanceSquared);
                if (comparison != 0) return comparison;
            }
            comparison = left.EntityIndex.CompareTo(right.EntityIndex);
            if (comparison != 0) return comparison;
            comparison = (left.Blend != 0).CompareTo(right.Blend != 0);
            return comparison != 0 ? comparison : left.SurfaceIndex.CompareTo(right.SurfaceIndex);
        }
    }
}
