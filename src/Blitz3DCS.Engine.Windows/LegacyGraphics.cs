using System.Numerics;
using System.Runtime.InteropServices;
using Blitz3DCS.Engine;
using Blitz3DCS.Graphics.D3D11;
using Blitz3DCS.Windowing;

namespace Blitz3DCS.Engine.Windows;

/// <summary>Legacy BASIC graphics commands backed by SDL and the selected renderer.</summary>
public static partial class LegacyGraphics
{
    private static readonly Dictionary<int, MeshEntity> MeshEntities = [];
    internal static readonly Dictionary<int, CameraState> Cameras = [];
    private static readonly Dictionary<int, SurfaceState> Surfaces = [];
    private static readonly D3D11TextureLayer[] RenderLayers = new D3D11TextureLayer[8];
    private static D3D11Renderer? _renderer;
    private static SceneGraph? _scene;
    private static int _nextSurfaceHandle = -1;
    private static int _threadId;
    private static int _width;
    private static int _height;
    private static (int R, int G, int B) _clsColor;
    internal const int ImplicitGraphicsWidth = 400;
    internal const int ImplicitGraphicsHeight = 300;
    private static bool _autoSuspend;
    private static bool _fullscreen;
    private static bool _implicitGraphics;
    private static bool _openingImplicitGraphics;

    /// <summary>Blitz3D debug builds open Graphics3D mode 0 in a window; BlitzCS programs are release builds by default.</summary>
    internal static bool DebugGraphicsMode { get; set; } = Environment.GetEnvironmentVariable("BLITZCS_DEBUG") == "1";

    internal static bool AutoSuspendForTesting => _autoSuspend;

    /// <summary>
    /// Opens a 32-bit display with the original Graphics3D modes: 0 selects fullscreen in a release program
    /// (windowed when BLITZCS_DEBUG=1, like a Blitz3D debug build), 1 is fullscreen, 2 is windowed, 3 is a
    /// scaled window, 6 is an auto-suspending window and 7 is a scaled auto-suspending window.
    /// Depths 16 and 24 are accepted like the original and use the 32-bit swap chain.
    /// </summary>
    public static void Graphics3D(int width, int height, int depth = 0, int mode = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (depth is not (0 or 16 or 24 or 32)) throw new NotSupportedException("Unable to set graphics mode: the color depth must be 0, 16, 24 or 32.");
        var (fullscreen, scaled, autoSuspend) = mode switch
        {
            0 => (!DebugGraphicsMode, false, false),
            1 => (true, false, false),
            2 => (false, false, false),
            3 => (false, true, false),
            6 => (false, false, true),
            7 => (false, true, true),
            _ => throw new NotSupportedException("Illegal Graphics3D mode")
        };
        mode = fullscreen ? 1 : 2;

        if (_renderer is not null) EndGraphics();
        _scene = LegacyScene.Current;
        _threadId = Environment.CurrentManagedThreadId;
        WindowHost? window = null;
        try
        {
            window = ApplicationWindowBootstrap.EnsureApplicationWindow(InitialWindowTitle);
            if (mode == 1)
            {
                window.Show();
                window.EnterFullscreen(width, height);
            }
            window.SetScaled(scaled ? width : 0, scaled ? height : 0);
            _renderer = new D3D11Renderer(width, height, InitialWindowTitle, window);
            AppContext.SetData("Blitz3DCS.CloseGraphics", (Action)CloseGraphicsForError);
            _width = width;
            _height = height;
            _fullscreen = fullscreen;
            _autoSuspend = autoSuspend;
            RendererDevice.Open();
            ResetBackBufferCanvas();
            ResetLoaderMatrices();
            foreach (var camera in Cameras.Values) camera.Viewport = null;
        }
        catch
        {
            _threadId = 0;
            if (mode == 1 && window is not null)
            {
                try { window.ExitFullscreen(); }
                finally { window.Hide(); }
            }
            throw;
        }
    }

    private static void CloseGraphicsForError()
    {
        try { EndGraphics(); } catch { }
        try { LegacyInput.CloseWindow(); } catch { }
    }

    /// <summary>Closes the display and releases renderer resources; scene entities and CPU geometry remain alive.</summary>
    public static void EndGraphics()
    {
        if (EngineProfile.Enabled) EngineProfile.Flush();
        CheckThreadIfStarted();
        Movies.Clear();
        imageFilter = null;
        Locate(0, 0);
        ResetGammaState();
        BlitzMovie_Close();
        ClosePlaneGpuMeshes();
        if (_renderer is null) return;
        CloseAnimatedGpuMeshes();
        CloseBspGpuMeshes();
        CloseTerrainGpuMeshes();
        CloseDrawing();
        CloseFonts();
        CloseMaterials();
        CloseTextureBuffers();
        CloseImages();
        foreach (var surface in Surfaces.Values)
        {
            surface.GpuMesh?.Dispose();
            surface.GpuMesh = null;
            surface.Dirty = true;
        }
        RendererDevice.Close();
        try
        {
            _renderer.ResetGammaRampIfApplied();
            // SDL applies the mode switch while the application window is still visible.
            try { LegacyInput.CurrentWindow.ExitFullscreen(); }
            finally { _renderer.Dispose(); }
        }
        finally
        {
            _renderer = null;
            _wireframe = false;
            _autoSuspend = false;
            _fullscreen = false;
            _implicitGraphics = false;
            ResetDriverState();
            _width = 0;
            _height = 0;
            _threadId = 0;
        }
    }

    public static void ClsColor(int red, int green, int blue)
    {
        ValidateRgb(red, green, blue);
        _clsColor = (red, green, blue);
    }

    public static void Cls()
    {
        EnsureImplicitGraphicsIfDefaultBuffer();
        ClearSelectedBuffer(_clsColor.R / 255f, _clsColor.G / 255f, _clsColor.B / 255f);
    }

    public static void Flip(int sync = 1)
    {
        // DirectDraw's Flip fails on a locked back buffer and the source runtime ignores the failure.
        if (BackBufferState.Instance.LockedPixels is not null) return;
        EnsureImplicitGraphicsIfWindows();
        var profileStart = EngineProfile.Enabled ? EngineProfile.Now() : 0;
        RequireRenderer().Present(sync != 0);
        if (EngineProfile.Enabled) { EngineProfile.Add(EngineProfile.Present, profileStart); EngineProfile.EndFrame(); }
        if (_autoSuspend) SuspendWhileInactive();
        if (EngineTrace.Entities || EngineTrace.Collision) TraceFrame();
    }

    public static int GraphicsWidth() => _renderer is null ? 0 : _width;
    public static int GraphicsHeight() => _renderer is null ? 0 : _height;

    /// <summary>Creates a camera entity in the shared <see cref="LegacyScene.Current"/> graph.</summary>
    public static int CreateCamera(int parent = 0)
    {
        var scene = RequireScene();
        var id = scene.CreatePivot(parent);
        Cameras.Add(id, new CameraState(id, _clsColor));
        return id;
    }

    /// <summary>Creates a mesh entity in the shared <see cref="LegacyScene.Current"/> graph.</summary>
    private static int CreateMeshCore(int parent)
    {
        var scene = RequireScene();
        var id = scene.CreatePivot(parent);
        MeshEntities.Add(id, new MeshEntity(id));
        NoteMeshAdded(id);
        return id;
    }

    /// <summary>Creates a six-face colored cube with independent face normals and UVs.</summary>
    public static int CreateCube(int parent = 0)
    {
        var mesh = CreateMesh(parent);
        var surface = CreateSurface(mesh);
        var (vertices, indices) = BuildCubeGeometry();
        foreach (var vertex in vertices)
        {
            var index = AddVertex(surface, vertex.Position.X, vertex.Position.Y, vertex.Position.Z,
                vertex.TexCoord.X, vertex.TexCoord.Y);
            VertexColor(surface, index, vertex.Color.X * 255, vertex.Color.Y * 255, vertex.Color.Z * 255, vertex.Color.W);
            VertexNormal(surface, index, vertex.Normal.X, vertex.Normal.Y, vertex.Normal.Z);
        }
        for (var i = 0; i < indices.Length; i += 3)
            AddTriangle(surface, checked((int)indices[i]), checked((int)indices[i + 1]), checked((int)indices[i + 2]));
        return mesh;
    }

    /// <summary>Releases graphics-owned surfaces and then frees the entity subtree in the shared scene.</summary>
    private static void FreeEntityCore(int entity)
    {
        CheckThreadIfStarted();
        if (entity == 0) return;
        ClearSceneDraws();
        var scene = RequireScene();
        var pending = new Stack<int>();
        var subtree = new List<int>();
        pending.Push(entity);
        while (pending.TryPop(out var current))
        {
            subtree.Add(current);
            for (var index = 1; index <= scene.CountChildren(current); index++)
                pending.Push(scene.GetChild(current, index));
        }

        ReleaseAnimatedModels(subtree);
        foreach (var current in subtree)
        {
            ForgetSpriteState(current);
            ForgetTerrain(current);
            Spatial.Forget(current);
            Md2Models.Remove(current);
            ForgetLightState(current);
            ForgetMirror(current);
            ForgetBsp(current);
            Cameras.Remove(current);
            if (!MeshEntities.Remove(current, out var mesh)) continue;
            NoteMeshRemoved(mesh);
            mesh.Plane?.GpuMesh?.Dispose();
            mesh.Material.Dispose();
            if (--mesh.Geometry.References != 0) continue;
            if (ReferenceEquals(mesh.Geometry, _spriteQuadGeometry)) _spriteQuadGeometry = null;
            foreach (var surfaceHandle in mesh.SurfaceHandles)
            {
                var surface = Surfaces[surfaceHandle];
                surface.GpuMesh?.Dispose();
                surface.Material.Dispose();
                Surfaces.Remove(surfaceHandle);
                SurfaceState.MutationEpoch++;
            }
        }
        scene.FreeEntity(entity);
    }

    /// <summary>Creates an empty surface attached to a graphics mesh entity.</summary>
    public static int CreateSurface(int mesh, int brush = 0)
    {
        CheckThreadIfStarted();
        if (!MeshEntities.TryGetValue(mesh, out var owner))
            throw new ArgumentException("The entity is not a graphics mesh created by this runtime.", nameof(mesh));
        if (_nextSurfaceHandle == int.MinValue) throw new InvalidOperationException("Surface handle space is exhausted.");
        var material = brush == 0 ? new EntityMaterial() : GetBrush(brush).Copy();
        var handle = _nextSurfaceHandle--;
        try
        {
            var surface = new SurfaceState(handle, mesh) { Material = material, Geometry = owner.Geometry };
            Surfaces.Add(handle, surface);
            owner.SurfaceHandles.Add(handle);
            owner.Geometry.SurfaceStates.Add(surface);
            SurfaceState.MutationEpoch++;
            MarkGeometryChanged(owner.Geometry);
            return handle;
        }
        catch
        {
            material.Dispose();
            throw;
        }
    }

    /// <summary>Adds a vertex and returns its zero-based surface index.</summary>
    public static int AddVertex(int surface, float x, float y, float z, float u = 0, float v = 0, float w = 1)
    {
        CheckThreadIfStarted();
        var state = GetSurface(surface);
        var index = state.Vertices.Count;
        // The legacy surface stores U/V in both sets and ignores the W argument.
        var uv = new Vector2(u, v);
        state.Vertices.Add(new D3D11Vertex(new Vector3(x, y, z), Vector4.One, Vector3.UnitZ, uv, uv));
        state.Dirty = true;
        return index;
    }

    public static int AddTriangle(int surface, int vertex0, int vertex1, int vertex2)
    {
        CheckThreadIfStarted();
        var state = GetSurface(surface);
        ValidateVertexIndex(state, vertex0);
        ValidateVertexIndex(state, vertex1);
        ValidateVertexIndex(state, vertex2);
        state.Indices.Add((uint)vertex0);
        state.Indices.Add((uint)vertex1);
        state.Indices.Add((uint)vertex2);
        state.Dirty = true;
        return state.Indices.Count / 3 - 1;
    }

    public static void VertexCoords(int surface, int vertex, float x, float y, float z)
    {
        CheckThreadIfStarted();
        var state = GetSurface(surface);
        var old = GetVertex(state, vertex);
        state.Vertices[vertex] = new D3D11Vertex(new Vector3(x, y, z), old.Color, old.Normal, old.TexCoord, old.TexCoord2);
        state.Dirty = true;
    }

    public static void VertexColor(int surface, int vertex, float red, float green, float blue, float alpha = 1)
    {
        CheckThreadIfStarted();
        var state = GetSurface(surface);
        var old = GetVertex(state, vertex);
        // bbVertexColor clamps each channel (a NaN passes the clamp) and packs
        // (int(a*255) << 24) | (int(r) << 16) | (int(g) << 8) | int(b).
        static float Clamp255(float value) => value < 0 ? 0 : value > 255 ? 255 : value;
        var packed = (LegacyTruncate(Clamp255(alpha * 255)) << 24) | (LegacyTruncate(Clamp255(red)) << 16)
            | (LegacyTruncate(Clamp255(green)) << 8) | LegacyTruncate(Clamp255(blue));
        state.Vertices[vertex] = new D3D11Vertex(old.Position,
            new Vector4(((packed >> 16) & 255) / 255f, ((packed >> 8) & 255) / 255f, (packed & 255) / 255f, ((packed >> 24) & 255) / 255f),
            old.Normal, old.TexCoord, old.TexCoord2);
        state.Dirty = true;
    }

    public static void VertexTexCoords(int surface, int vertex, float u, float v, float w = 1, int coordSet = 0)
    {
        CheckThreadIfStarted();
        if ((uint)coordSet > 1) throw new ArgumentOutOfRangeException(nameof(coordSet));
        var state = GetSurface(surface);
        var old = GetVertex(state, vertex);
        state.Vertices[vertex] = new D3D11Vertex(old.Position, old.Color, old.Normal,
            coordSet == 0 ? new Vector2(u, v) : old.TexCoord,
            coordSet == 1 ? new Vector2(u, v) : old.TexCoord2);
        state.Dirty = true;
    }

    public static int CountVertices(int surface) => GetSurface(surface).Vertices.Count;
    public static int CountTriangles(int surface) => GetSurface(surface).Indices.Count / 3;

    public static int CountSurfaces(int mesh) => GetMesh(mesh).SurfaceHandles.Count;

    /// <summary>Gets the one-based surface at <paramref name="index"/>.</summary>
    public static int GetSurface(int mesh, int index)
    {
        var handles = GetMesh(mesh).SurfaceHandles;
        if (index < 1 || index > handles.Count) throw new ArgumentOutOfRangeException(nameof(index));
        return handles[index - 1];
    }

    public static void CameraClsColor(int camera, float red, float green, float blue)
    {
        CheckThreadIfStarted();
        // gxScene::clear packs the colour into a D3D colour like AmbientLight.
        var color = LegacyPackedColor(red, green, blue);
        GetCamera(camera).ClearColor = (color.X, color.Y, color.Z);
    }

    public static void CameraRange(int camera, float near, float far)
    {
        // Original Camera::setRange stores both values unvalidated; degenerate ranges (SCP:CB's first
        // frame uses far = 0) only yield a degenerate projection matrix, never an error.
        var state = GetCamera(camera);
        state.Near = near;
        state.Far = far;
    }

    /// <summary>Sets camera projection: 0 disables it, 1 uses perspective, 2 uses orthographic projection.</summary>
    public static void CameraProjMode(int camera, int mode) => GetCamera(camera).ProjectionMode = mode;

    /// <summary>Sets the camera zoom factor. The legacy default is 1.</summary>
    public static void CameraZoom(int camera, float zoom) => GetCamera(camera).Zoom = zoom;

    public static void CameraViewport(int camera, int x, int y, int width, int height)
    {
        CheckThreadIfStarted();
        var state = GetCamera(camera);
        // The same camera may render to the window or an offscreen surface of a different size.
        ArgumentOutOfRangeException.ThrowIfNegative(x);
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        state.Viewport = (x, y, width, height);
    }

    internal static IEnumerable<int> GetCameraRenderOrderForTesting() => ActiveCameras(RequireScene()).Select(camera => camera.Entity);

    internal static void ValidateViewportForTesting(int x, int y, int width, int height, int targetWidth, int targetHeight) =>
        D3D11Renderer.ValidateViewport(x, y, width, height, targetWidth, targetHeight);

    /// <summary>Clears and draws the scene for each active camera.</summary>
    public static void RenderWorld(float tween = 1)
    {
        var profileStart = EngineProfile.Enabled ? EngineProfile.Now() : 0;
        try { RenderWorldCore(tween); }
        finally { if (EngineProfile.Enabled) EngineProfile.Add(EngineProfile.RenderWorld, profileStart); }
    }

    private static void RenderWorldCore(float tween)
    {
        CheckThreadIfStarted();
        var buffer = GetBuffer(_selectedBuffer);
        // Direct3D cannot render into a locked surface; the source runtime ignores the failed scene.
        if (buffer.LockedPixels is not null) return;
        D3D11Texture? target = null;
        if (!buffer.IsBackBuffer)
        {
            if (buffer is not BufferTextureState texture || (texture.Rep.Flags & TextureTargetFlags) == 0)
                throw new NotSupportedException("Rendering a 3D world into a texture requires FE_RENDER or FE_ZRENDER.");
            target = texture.Frame.Resource;
        }
        var renderer = RequireRenderer();
        var scene = RequireScene();
        if (target is not null) renderer.SetSceneTarget(target);
        scene.BeginRenderTween(tween);
        try
        {
            foreach (var camera in ActiveCameras(scene))
            {
                if (EngineTrace.Entities) _lastRenderCamera = camera.Entity;
                var viewport = camera.Viewport ?? (0, 0, buffer.Width, buffer.Height);
                D3D11Renderer.ValidateViewport(viewport.X, viewport.Y, viewport.Width, viewport.Height, buffer.Width, buffer.Height);
                RenderCamera(renderer, scene, camera, viewport, target);
            }
        }
        finally
        {
            scene.BeginRenderTween(1);
            if (target is not null) renderer.SetSceneTarget(null);
        }
    }

    /// <summary>Stores the current pose of every visible entity for a later RenderWorld tween.</summary>
    public static void CaptureWorld()
    {
        CheckThreadIfStarted();
        var scene = RequireScene();
        scene.CaptureWorld();
        // World::capture also stores Model::captured_alpha for every visible model.
        var visible = new List<int>();
        scene.CopyVisibleEntityIds(visible);
        foreach (var id in visible)
            if (MeshEntities.TryGetValue(id, out var mesh)) mesh.CapturedAlpha = mesh.Material.Color.W;
    }

    private static void RenderCamera(D3D11Renderer renderer, SceneGraph scene, CameraState camera,
        (int X, int Y, int Width, int Height) viewport, D3D11Texture? target)
    {
        renderer.SetViewport(viewport.X, viewport.Y, viewport.Width, viewport.Height);
        renderer.ClearViewport(camera.ClearColor.R, camera.ClearColor.G, camera.ClearColor.B,
            camera.ClearColorEnabled, camera.ClearDepthEnabled);

        var cameraWorld = ToWorldMatrix(scene.GetRenderTransform(camera.Entity));
        if (!Matrix4x4.Invert(cameraWorld, out var view))
            throw new InvalidOperationException("The camera transform is not invertible.");
        var projection = CreateCameraProjection(camera, viewport.Width, viewport.Height);
        // Direct3D 7 (Blitz3D V1.118) places pixel centers at integer (x, y); Direct3D 11 places them at
        // (x + 0.5, y + 0.5). Adding (+1/W, -1/H) * clip.w aligns 3D rasterization and texel boundaries.
        if (camera.ProjectionMode == 2)
        {
            projection.M41 += 1f / viewport.Width;
            projection.M42 -= 1f / viewport.Height;
        }
        else
        {
            projection.M31 += 1f / viewport.Width;
            projection.M32 -= 1f / viewport.Height;
        }
        var skinStart = EngineProfile.Enabled ? EngineProfile.Now() : 0;
        var mirrors = VisibleMirrors(scene);
        // A reflected pass sees what the camera's frustum does not, so mirrors skin every visible model.
        PrepareAnimatedGeometry(mirrors.Count == 0 ? view * projection : null);
        if (EngineProfile.Enabled) EngineProfile.Add(EngineProfile.Skinning, skinStart);
        if (EngineProfile.Enabled && EngineProfile.CensusDue()) EngineProfile.Emit(BuildSceneCensus(scene));
        var lightStart = EngineProfile.Enabled ? EngineProfile.Now() : 0;
        Span<LegacyLightSnapshot> sourceLights = stackalloc LegacyLightSnapshot[8];
        Span<D3D11Light> lights = stackalloc D3D11Light[8];
        var lightCount = CopyVisibleLightsForRendering(sourceLights);
        for (var index = 0; index < lightCount; index++)
        {
            var light = sourceLights[index];
            lights[index] = new D3D11Light(light.Type, light.Position, light.Direction, light.Color,
                light.Range, light.LinearAttenuation, light.InnerConeRadians, light.OuterConeRadians);
        }
        if (EngineProfile.Enabled)
        {
            EngineProfile.AddSince(EngineProfile.RtLights, lightStart);
            EngineProfile.Count(EngineProfile.RtLightCount, lightCount);
        }
        DrawMirrorPasses(renderer, scene, camera, cameraWorld, projection, target, mirrors,
            AmbientLightForRendering, lights[..lightCount]);
        renderer.SetSceneLighting(AmbientLightForRendering, new Vector3(cameraWorld.M41, cameraWorld.M42, cameraWorld.M43), lights[..lightCount]);

        DrawSceneMeshes(renderer, scene, camera, cameraWorld, view, projection, target);
    }

    internal static Matrix4x4 ToWorldMatrix(SceneTransform transform)
    {
        return new Matrix4x4(
            transform.BasisX.X, transform.BasisX.Y, transform.BasisX.Z, 0,
            transform.BasisY.X, transform.BasisY.Y, transform.BasisY.Z, 0,
            transform.BasisZ.X, transform.BasisZ.Y, transform.BasisZ.Z, 0,
            transform.Position.X, transform.Position.Y, transform.Position.Z, 1);
    }

    internal static Matrix4x4 CreateLeftHandedPerspective(float verticalFov, float aspect, float near, float far)
    {
        if (!float.IsFinite(verticalFov) || verticalFov <= 0 || verticalFov >= MathF.PI)
            throw new ArgumentOutOfRangeException(nameof(verticalFov));
        if (!float.IsFinite(aspect) || aspect <= 0) throw new ArgumentOutOfRangeException(nameof(aspect));
        if (!float.IsFinite(near) || near <= 0) throw new ArgumentOutOfRangeException(nameof(near));
        if (!float.IsFinite(far) || far <= near) throw new ArgumentOutOfRangeException(nameof(far));

        var yScale = 1f / MathF.Tan(verticalFov * 0.5f);
        var xScale = yScale / aspect;
        var depthScale = far / (far - near);
        return new Matrix4x4(
            xScale, 0, 0, 0,
            0, yScale, 0, 0,
            0, 0, depthScale, 1,
            0, 0, -near * depthScale, 0);
    }

    private static Matrix4x4 CreateCameraProjection(CameraState camera, int viewportWidth, int viewportHeight)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(viewportWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(viewportHeight);
        if (camera.ProjectionMode == 0) throw new InvalidOperationException("A disabled camera has no projection matrix.");

        // Camera::getFrustum and gxScene::setPerspProj / setOrthoProj, operation for operation: any zoom or range
        // gives a matrix (near 0 makes a perspective one NaN, which draws nothing), never an error.
        var ar = (float)viewportHeight / viewportWidth;
        var near = camera.Near;
        var width = near * 2 / camera.Zoom;
        var height = near * 2 / camera.Zoom * ar;
        if (camera.ProjectionMode == 2)
            return CreateLeftHandedOrthographicFromScales(2 / width, 2 / height, near, camera.Far);
        return CreateLeftHandedPerspectiveFromScales(2 * near / width, 2 * near / height, near, camera.Far);
    }

    private static Matrix4x4 CreateLeftHandedPerspectiveFromScales(float xScale, float yScale, float near, float far)
    {
        var depthScale = far / (far - near);
        return new Matrix4x4(
            xScale, 0, 0, 0,
            0, yScale, 0, 0,
            0, 0, depthScale, 1,
            0, 0, -near * depthScale, 0);
    }

    private static Matrix4x4 CreateLeftHandedOrthographicFromScales(float xScale, float yScale, float near, float far)
    {
        var depthScale = 1 / (far - near);
        return new Matrix4x4(
            xScale, 0, 0, 0,
            0, yScale, 0, 0,
            0, 0, depthScale, 0,
            0, 0, -near * depthScale, 1);
    }

    internal static (D3D11Vertex[] Vertices, uint[] Indices) BuildCubeGeometry()
    {
        var vertices = new D3D11Vertex[24];
        var indices = new uint[36];
        var vertexOffset = 0;
        var indexOffset = 0;

        void AddFace(Vector3 topLeft, Vector3 topRight, Vector3 bottomRight, Vector3 bottomLeft, Vector3 normal, Vector4 color)
        {
            var start = (uint)vertexOffset;
            vertices[vertexOffset++] = new D3D11Vertex(topLeft, color, normal, new Vector2(0, 0));
            vertices[vertexOffset++] = new D3D11Vertex(topRight, color, normal, new Vector2(1, 0));
            vertices[vertexOffset++] = new D3D11Vertex(bottomRight, color, normal, new Vector2(1, 1));
            vertices[vertexOffset++] = new D3D11Vertex(bottomLeft, color, normal, new Vector2(0, 1));
            indices[indexOffset++] = start;
            indices[indexOffset++] = start + 1;
            indices[indexOffset++] = start + 2;
            indices[indexOffset++] = start;
            indices[indexOffset++] = start + 2;
            indices[indexOffset++] = start + 3;
        }

        // Exact vertex ordering, normals, and UVs matching Blitz3D V1.118 CreateCube().
        AddFace(new(-1, 1, -1), new(1, 1, -1), new(1, -1, -1), new(-1, -1, -1), new(0, 0, -1), new(1, 0, 0, 1));
        AddFace(new(1, 1, -1), new(1, 1, 1), new(1, -1, 1), new(1, -1, -1), new(1, 0, 0), new(1, 1, 0, 1));
        AddFace(new(1, 1, 1), new(-1, 1, 1), new(-1, -1, 1), new(1, -1, 1), new(0, 0, 1), new(0, 1, 0, 1));
        AddFace(new(-1, 1, 1), new(-1, 1, -1), new(-1, -1, -1), new(-1, -1, 1), new(-1, 0, 0), new(0, 0, 1, 1));
        AddFace(new(-1, 1, 1), new(1, 1, 1), new(1, 1, -1), new(-1, 1, -1), new(0, 1, 0), new(0, 1, 1, 1));
        AddFace(new(-1, -1, -1), new(1, -1, -1), new(1, -1, 1), new(-1, -1, 1), new(0, -1, 0), new(1, 0, 1, 1));
        return (vertices, indices);
    }

    internal static Rgba32 ReadPixelForTesting(int x, int y) => RequireRenderer().ReadPixelForTesting(x, y);

    internal static D3D11Vertex GetVertexForTesting(int surface, int vertex) => GetVertex(GetSurface(surface), vertex);

    internal static (float R, float G, float B) GetCameraColorForTesting(int camera) => GetCamera(camera).ClearColor;

    internal static Matrix4x4 GetCameraProjectionForTesting(int camera, int width, int height) => CreateCameraProjection(GetCamera(camera), width, height);

    internal static int GetCameraProjectionModeForTesting(int camera) => GetCamera(camera).ProjectionMode;

    internal static float GetCameraZoomForTesting(int camera) => GetCamera(camera).Zoom;

    internal static bool CameraEnabledForTesting(int camera) => GetCamera(camera).ProjectionMode != 0;

    internal static int GetActiveCameraForTesting() =>
        Cameras.Values.SingleOrDefault(state => state.ProjectionMode != 0 && RequireScene().IsVisibleInHierarchy(state.Entity))?.Entity ?? 0;

    internal static bool IsSurfaceDirtyForTesting(int surface) => GetSurface(surface).Dirty;

    internal static void ResetForTests()
    {
        ClearCollisionGeometrySelectionCache();
        ClearSceneDraws();
        RenderTraversal.Clear();
        _trianglesRendered = 0;
        ResetFastLibs();
        EndGraphics();
        CloseSprites();
        CloseDrawing();
        CloseFonts();
        CloseMaterials();
        CloseTextureBuffers();
        CloseImages();
        CloseAnimatedGpuMeshes();
        CloseBspGpuMeshes();
        CloseTerrainGpuMeshes();
        AnimatedModels.Clear();
        ResetAnimationKeys();
        MirrorEntities.Clear();
        Bsps.Clear();
        ResetLightStateForTesting();
        MeshEntities.Clear();
        Terrains.Clear();
        TerrainViews.Clear();
        Spatial.Clear();
        Md2Models.Clear();
        Cameras.Clear();
        Surfaces.Clear();
        _scene = null;
        _nextSurfaceHandle = -1;
        _clsColor = default;
        _projectedPoint = default;
    }

    private static void EnsureGpuMesh(D3D11Renderer renderer, SurfaceState surface)
    {
        if (!surface.Dirty && surface.GpuMesh is not null) return;
        var vertices = CollectionsMarshal.AsSpan(surface.Vertices);
        var indices = CollectionsMarshal.AsSpan(surface.Indices);
        var previous = surface.GpuMesh;
        var plan = GpuMeshUpdatePlan.Decide(previous is not null,
            previous?.IsResizable ?? false, previous?.VertexCapacity ?? 0, previous?.IndexCapacity ?? 0,
            vertices.Length, indices.Length);
        switch (plan.Action)
        {
            case GpuMeshAction.UpdateInPlace when previous is not null && renderer.TryUpdateResizableMesh(previous, vertices, indices):
                surface.Dirty = false;
                return;
            case GpuMeshAction.CreateResizable:
                surface.GpuMesh = renderer.CreateResizableMesh(vertices, indices, plan.VertexCapacity, plan.IndexCapacity);
                break;
            default:
                surface.GpuMesh = renderer.CreateMesh(vertices, indices);
                break;
        }
        surface.Dirty = false;
        previous?.Dispose();
    }

    private static IEnumerable<CameraState> ActiveCameras(SceneGraph scene) =>
        Cameras.Values.Where(camera => camera.ProjectionMode != 0 && scene.IsVisibleInHierarchy(camera.Entity))
            .OrderByDescending(camera => camera.Order);

    public static string EntityClass(int entity)
    {
        CheckThreadIfStarted();
        _ = LegacyScene.Current.GetParent(entity);
        if (LightEntities.ContainsKey(entity)) return "Light";
        if (MirrorEntities.Contains(entity)) return "Mirror";
        if (Bsps.ContainsKey(entity)) return "BSP";
        if (entity == Spatial.Listener) return "Listener";
        if (Md2Models.ContainsKey(entity)) return "MD2";
        if (Terrains.ContainsKey(entity)) return "Terrain";
        if (Cameras.ContainsKey(entity)) return "Camera";
        if (Sprites.ContainsKey(entity)) return "Sprite";
        if (MeshEntities.TryGetValue(entity, out var mesh)) return mesh.Plane != null ? "Plane" : "Mesh";
        return "Pivot";
    }

    private static SceneGraph RequireScene()
    {
        var active = LegacyScene.Current;
        if (_scene is null) _scene = active;
        else if (!ReferenceEquals(_scene, active))
            throw new InvalidOperationException("LegacyScene.Current changed while graphics entities were alive; free the graphics entities before replacing the scene.");
        return active;
    }

    private static void CheckThreadIfStarted()
    {
        if (OnFastPointerThread()) return;
        if (_threadId != 0 && Environment.CurrentManagedThreadId != _threadId)
            throw new InvalidOperationException("Graphics commands must stay on the display's creating thread.");
    }

    private static D3D11Renderer RequireRenderer() =>
        _renderer ?? throw new InvalidOperationException("Call Graphics3D before using the display.");

    /// <summary>
    /// Opens the implicit 400x300 windowed display matching Blitz3D V1.118's default graphics context,
    /// selecting FrontBuffer so Cls and 2D drawing appear immediately without Flip.
    /// </summary>
    private static void EnsureImplicitGraphicsIfDefaultBuffer()
    {
        if (_renderer is null && _selectedBuffer is BackBufferHandle or FrontBufferHandle)
            EnsureImplicitGraphicsIfWindows();
    }

    private static void EnsureImplicitGraphicsIfWindows()
    {
        if (_renderer is not null || !OperatingSystem.IsWindows()) return;
        if (_openingImplicitGraphics)
            throw new InvalidOperationException("Cannot reenter implicit graphics initialization.");
        _openingImplicitGraphics = true;
        try
        {
            Graphics3D(ImplicitGraphicsWidth, ImplicitGraphicsHeight, 0, 2);
            _implicitGraphics = true;
            _ = _renderer!.FrontBuffer;
            _selectedBuffer = FrontBufferHandle;
        }
        finally
        {
            _openingImplicitGraphics = false;
        }
    }

    internal static bool IsImplicitGraphicsForTesting => _implicitGraphics;
    private static MeshEntity GetMesh(int mesh) => MeshEntities.TryGetValue(mesh, out var state)
        ? state
        : throw new ArgumentException("The entity is not a graphics mesh created by this runtime.", nameof(mesh));
    private static SurfaceState GetSurface(int surface) => Surfaces.TryGetValue(surface, out var state)
        ? state
        : throw new ArgumentException("The handle is not a graphics surface.", nameof(surface));
    private static CameraState GetCamera(int camera) => Cameras.TryGetValue(camera, out var state)
        ? state
        : throw new ArgumentException("The entity is not a camera created by this runtime.", nameof(camera));

    private static D3D11Vertex GetVertex(SurfaceState surface, int vertex)
    {
        if ((uint)vertex >= (uint)surface.Vertices.Count) throw new ArgumentOutOfRangeException(nameof(vertex));
        return surface.Vertices[vertex];
    }

    private static void ValidateVertexIndex(SurfaceState surface, int vertex)
    {
        if ((uint)vertex >= (uint)surface.Vertices.Count) throw new ArgumentOutOfRangeException(nameof(vertex));
    }

    private static void ValidateRgb(int red, int green, int blue)
    {
        if (red is < 0 or > 255) throw new ArgumentOutOfRangeException(nameof(red));
        if (green is < 0 or > 255) throw new ArgumentOutOfRangeException(nameof(green));
        if (blue is < 0 or > 255) throw new ArgumentOutOfRangeException(nameof(blue));
    }

    /// <summary>The x86 float-to-int truncation: int.MinValue for NaN and values outside the int range.</summary>
    private static int LegacyTruncate(float value) =>
        value >= -2147483648f && value < 2147483648f ? (int)value : int.MinValue;

    private sealed class MeshEntity(int entity, MeshGeometry? geometry = null)
    {
        public int Entity { get; } = entity;
        public MeshGeometry Geometry { get; } = geometry ?? new MeshGeometry();
        public EntityMaterial Material { get; set; } = new();
        public AnimatedMesh? Animated { get; set; }
        public PlaneState? Plane { get; set; }
        public List<int> SurfaceHandles => Geometry.SurfaceHandles;
        public long CollisionVersion { get; set; } = -1;
        /// <summary>Index in PolygonCollisionMeshes while selected, else -1.</summary>
        public int SelectionIndex { get; set; } = -1;
        public int Order { get; set; }
        public (float Near, float Far)? AutoFade { get; set; }
        /// <summary>Entity alpha stored by CaptureWorld (Model::captured_alpha, initially one).</summary>
        public float CapturedAlpha { get; set; } = 1;
    }

    private sealed class MeshGeometry
    {
        public (Vector3 Minimum, Vector3 Maximum)? CullBox { get; set; }
        public int References { get; set; } = 1;
        public List<int> SurfaceHandles { get; } = [];
        /// <summary>SurfaceState objects parallel to SurfaceHandles (the dictionary entry is never replaced), for lookup-free traversal.</summary>
        public List<SurfaceState> SurfaceStates { get; } = [];
        public long CollisionVersion { get; set; } = -1;
        /// <summary>Collision triangles that replace the surfaces' own (a BSP level's MeshCollider).</summary>
        public SceneCollisionTriangle[]? FixedCollisionTriangles { get; set; }
        /// <summary>A terrain's height field: its collision triangles come from TerrainRep::collide's tree.</summary>
        public TerrainGrid? Terrain { get; set; }
        /// <summary>Member of the maintained collision-relevant set (owned by PrepareCollisionGeometry).</summary>
        public bool InCollisionSet { get; set; }
        /// <summary>Selected meshes sharing this geometry (copies share geometry).</summary>
        public List<MeshEntity> SelectedMeshes { get; } = [];
        /// <summary>Queued for re-preparation because one of its surfaces changed since the last prepare.</summary>
        public bool CollisionPending { get; set; }
        public long CachedVersion { get; set; }
        public long CachedVersionEpoch { get; set; } = -1;
        public SceneCollisionTriangle[] CollisionTriangles { get; set; } = [];
        public long BoundsVersion { get; set; } = -1;
        public Vector3 BoundsMinimum { get; set; }
        public Vector3 BoundsMaximum { get; set; }
        public bool HasBounds { get; set; }
    }

    private sealed class SurfaceState(int handle, int ownerMesh)
    {
        public int Handle { get; } = handle;
        public int OwnerMesh { get; } = ownerMesh;
        /// <summary>Owning geometry; surface edits notify only this geometry's collision state.</summary>
        public MeshGeometry? Geometry { get; init; }
        public List<D3D11Vertex> Vertices { get; } = [];
        public List<uint> Indices { get; } = [];
        public EntityMaterial Material { get; set; } = new();
        public D3D11Mesh? GpuMesh { get; set; }
        private bool _dirty = true;
        public long Version { get; private set; }
        /// <summary>Bumped on any surface content change or surface add/remove; lets per-frame version scans be skipped.</summary>
        internal static long MutationEpoch;
        public bool Dirty
        {
            get => _dirty;
            set { _dirty = value; if (value) { Version++; MutationEpoch++; if (Geometry is { InCollisionSet: true } g) MarkGeometryChanged(g); } }
        }
    }

    internal sealed class CameraState(int entity, (int R, int G, int B) clearColor)
    {
        public int Entity { get; } = entity;
        public int Order { get; set; }
        public (float R, float G, float B) ClearColor { get; set; } =
            (clearColor.R / 255f, clearColor.G / 255f, clearColor.B / 255f);
        public float Near { get; set; } = 1f;
        public float Far { get; set; } = 1000f;
        public int ProjectionMode { get; set; } = 1;
        public float Zoom { get; set; } = 1;
        public bool ClearColorEnabled { get; set; } = true;
        public bool ClearDepthEnabled { get; set; } = true;
        public (int X, int Y, int Width, int Height)? Viewport { get; set; }
    }
}
