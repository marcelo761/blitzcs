using System.Numerics;
using Blitz3DCS.Graphics.D3D11;
using BlitzCS.NativeInterop;

namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    private sealed class RendererDevice : LegacyDirect3DDevice
    {
        internal static void Open() => new RendererDevice().Activate();
        internal static void Close() => Deactivate();

        public override int Width => GraphicsWidth();
        public override int Height => GraphicsHeight();

        public override void Clear(Vector3 color, bool clearColor, bool clearDepth) =>
            RequireRenderer().Clear(color.X, color.Y, color.Z, clearColor, clearDepth);

        public override void SetViewport(int x, int y, int width, int height) =>
            RequireRenderer().SetViewport(x, y, width, height);

        public override void DrawTriangles(ReadOnlySpan<LegacyDirect3DVertex> vertices, ReadOnlySpan<uint> indices,
            Matrix4x4 transform, LegacyDirect3DRenderState state)
        {
            var renderer = RequireRenderer();
            var data = new D3D11Vertex[vertices.Length];
            for (var i = 0; i < data.Length; i++)
                data[i] = new D3D11Vertex(vertices[i].Position, vertices[i].Color, vertices[i].Normal, Vector2.Zero);
            var effects = 35 | (state.DoubleSided ? 16 : 0);
            var depth = !state.DepthTest ? 2 : state.DepthWrite ? 0 : 1;
            using var mesh = renderer.CreateMesh(data, indices);
            renderer.DrawMesh(mesh, transform, ReadOnlySpan<D3D11TextureLayer>.Empty, state.AlphaBlend,
                lightingDrawState: new D3D11LightingDrawState(effects, 0, state.AlphaBlend ? 1 : 0, depth, state.Wireframe));
            renderer.SubmitQueuedDraws();
        }

        public override void EndScene() => RequireRenderer().SubmitQueuedDraws();
    }
}
