using System.Numerics;

namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    public static void FitMesh(int mesh, float x, float y, float z, float width, float height, float depth, int uniform = 0)
    {
        CheckThreadIfStarted();
        var geometry = GetMesh(mesh).Geometry;
        EnsureGeometryBounds(geometry);
        if (!geometry.HasBounds) return;

        var origin = new Vector3(x, y, z);
        var corner = new Vector3(x + width, y + height, z + depth);
        var targetMin = Vector3.Min(origin, corner);
        var targetMax = Vector3.Max(origin, corner);
        var targetSize = targetMax - targetMin;
        var currentSize = geometry.BoundsMaximum - geometry.BoundsMinimum;

        Vector3 scale;
        if (uniform != 0)
        {
            var factor = float.PositiveInfinity;
            if (currentSize.X > 0) factor = MathF.Min(factor, targetSize.X / currentSize.X);
            if (currentSize.Y > 0) factor = MathF.Min(factor, targetSize.Y / currentSize.Y);
            if (currentSize.Z > 0) factor = MathF.Min(factor, targetSize.Z / currentSize.Z);
            if (float.IsPositiveInfinity(factor)) factor = 1f;
            scale = new Vector3(factor);
        }
        else
        {
            scale = new Vector3(
                currentSize.X > 0 ? targetSize.X / currentSize.X : 1f,
                currentSize.Y > 0 ? targetSize.Y / currentSize.Y : 1f,
                currentSize.Z > 0 ? targetSize.Z / currentSize.Z : 1f);
        }

        var currentCenter = (geometry.BoundsMinimum + geometry.BoundsMaximum) * 0.5f;
        var targetCenter = (targetMin + targetMax) * 0.5f;
        TransformMesh(mesh,
            position => (position - currentCenter) * scale + targetCenter,
            normal => new Vector3(normal.X * scale.Y * scale.Z, normal.Y * scale.X * scale.Z, normal.Z * scale.X * scale.Y));
    }

    public static void PaintMesh(int mesh, int brush)
    {
        CheckThreadIfStarted();
        var state = GetMesh(mesh);
        _ = GetBrush(brush);
        foreach (var handle in state.SurfaceHandles)
            PaintSurface(handle, brush);
    }
}
