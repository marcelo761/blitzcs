using System.Numerics;
using Blitz3DCS.Graphics.D3D11;

namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    private const int MinSphereSegments = 2;
    private const int MinRadialSegments = 3;
    private const int MaxPrimitiveSegments = 100;

    /// <summary>Creates a unit-radius UV sphere mesh with smooth outward normals and a longitudinal UV seam.</summary>
    public static int CreateSphere(int segments = 8, int parent = 0)
    {
        ValidateSphereSegments(segments);
        return CreatePrimitiveMesh(parent, BuildSphereGeometry(segments));
    }

    /// <summary>Creates a unit-radius, height-2 cylinder mesh with optional flat top and bottom caps (matching Blitz3D V1.118).</summary>
    public static int CreateCylinder(int segments = 8, int solid = 1, int parent = 0)
    {
        ValidateRadialSegments(segments);
        if (solid == 0) return CreatePrimitiveMesh(parent, BuildCylinderGeometry(segments, solid: false));
        return CreateMultiSurfacePrimitiveMesh(parent, BuildCylinderSidesGeometry(segments), BuildCylinderCapsGeometry(segments));
    }

    /// <summary>Creates a unit-radius, height-2 cone mesh with an apex at +Y and an optional flat base cap (matching Blitz3D V1.118).</summary>
    public static int CreateCone(int segments = 8, int solid = 1, int parent = 0)
    {
        ValidateRadialSegments(segments);
        if (solid == 0) return CreatePrimitiveMesh(parent, BuildConeGeometry(segments, solid: false));
        return CreateMultiSurfacePrimitiveMesh(parent, BuildConeSidesGeometry(segments), BuildConeCapGeometry(segments));
    }

    internal static (D3D11Vertex[] Vertices, uint[] Indices) BuildSphereGeometry(int segments = 8)
    {
        ValidateSphereSegments(segments);

        var horizontalSegments = segments * 2;
        var verticalSegments = segments;
        var ringStride = horizontalSegments + 1;
        var ringCount = verticalSegments - 1;

        var vertices = new D3D11Vertex[2 * horizontalSegments + ringCount * ringStride];
        var indices = new uint[6 * horizontalSegments * ringCount];
        var vertexOffset = 0;
        var indexOffset = 0;

        for (var k = 0; k < horizontalSegments; k++)
        {
            var uv = new Vector2((k + 0.5f) / horizontalSegments, 0f);
            vertices[vertexOffset++] = new D3D11Vertex(Vector3.UnitY, Vector4.One, Vector3.UnitY, uv, uv);
        }

        var ringsStart = vertexOffset;
        var azimuthStep = 2f * MathF.PI / horizontalSegments;
        var polarStep = MathF.PI / verticalSegments;

        for (var lat = 1; lat < verticalSegments; lat++)
        {
            var phi = lat * polarStep;
            var y = MathF.Cos(phi);
            var ringRadius = MathF.Sin(phi);
            var v = (float)lat / verticalSegments;

            for (var j = 0; j <= horizontalSegments; j++)
            {
                var (unitX, unitZ) = CircleDirectionF(j, horizontalSegments, azimuthStep);
                var position = new Vector3(unitX * ringRadius, y, unitZ * ringRadius);
                var normal = Vector3.Normalize(position);
                var uv = new Vector2((float)j / horizontalSegments, v);
                vertices[vertexOffset++] = new D3D11Vertex(position, Vector4.One, normal, uv, uv);
            }
        }

        var southStart = vertexOffset;
        for (var k = 0; k < horizontalSegments; k++)
        {
            var uv = new Vector2((k + 0.5f) / horizontalSegments, 1f);
            vertices[vertexOffset++] = new D3D11Vertex(-Vector3.UnitY, Vector4.One, -Vector3.UnitY, uv, uv);
        }

        for (var k = 0; k < horizontalSegments; k++)
        {
            AddTriangleIndices(indices, ref indexOffset, k, ringsStart + k + 1, ringsStart + k);
        }

        for (var ring = 0; ring < ringCount - 1; ring++)
        {
            var topRow = ringsStart + ring * ringStride;
            var bottomRow = topRow + ringStride;
            for (var j = 0; j < horizontalSegments; j++)
            {
                var topLeft = topRow + j;
                var topRight = topLeft + 1;
                var bottomLeft = bottomRow + j;
                var bottomRight = bottomLeft + 1;
                AddTriangleIndices(indices, ref indexOffset, topLeft, topRight, bottomRight);
                AddTriangleIndices(indices, ref indexOffset, topLeft, bottomRight, bottomLeft);
            }
        }

        var lastRingStart = ringsStart + (ringCount - 1) * ringStride;
        for (var k = 0; k < horizontalSegments; k++)
        {
            AddTriangleIndices(indices, ref indexOffset, lastRingStart + k, lastRingStart + k + 1, southStart + k);
        }

        return (vertices, indices);
    }

    internal static (D3D11Vertex[] Vertices, uint[] Indices) BuildCylinderSidesGeometry(int segments)
    {
        var vertices = new D3D11Vertex[2 * (segments + 1)];
        var indices = new uint[6 * segments];
        var vertexOffset = 0;
        var indexOffset = 0;
        var azimuthStep = 2f * MathF.PI / segments;

        for (var k = 0; k <= segments; k++)
        {
            var (x, z) = CircleDirectionF(k, segments, azimuthStep);
            var normal = new Vector3(x, 0f, z);
            var u = (float)k / segments;
            vertices[vertexOffset++] = new D3D11Vertex(new Vector3(x, 1f, z), Vector4.One, normal, new Vector2(u, 0f), new Vector2(u, 0f));
            vertices[vertexOffset++] = new D3D11Vertex(new Vector3(x, -1f, z), Vector4.One, normal, new Vector2(u, 1f), new Vector2(u, 1f));
        }

        for (var k = 0; k < segments; k++)
        {
            var a = k * 2;
            AddTriangleIndices(indices, ref indexOffset, a, a + 2, a + 3);
            AddTriangleIndices(indices, ref indexOffset, a, a + 3, a + 1);
        }

        return (vertices, indices);
    }

    internal static (D3D11Vertex[] Vertices, uint[] Indices) BuildCylinderCapsGeometry(int segments)
    {
        var vertices = new D3D11Vertex[2 * segments];
        var indices = new uint[6 * (segments - 2)];
        var vertexOffset = 0;
        var indexOffset = 0;
        var azimuthStep = 2f * MathF.PI / segments;

        for (var k = 0; k < segments; k++)
        {
            var (x, z) = CircleDirectionF(k, segments, azimuthStep);
            var uv = new Vector2(0.5f + 0.5f * x, 0.5f + 0.5f * z);
            vertices[vertexOffset++] = new D3D11Vertex(new Vector3(x, 1f, z), Vector4.One, Vector3.UnitY, uv, uv);
            vertices[vertexOffset++] = new D3D11Vertex(new Vector3(x, -1f, z), Vector4.One, -Vector3.UnitY, uv, uv);
        }

        for (var k = 0; k < segments - 2; k++)
        {
            AddTriangleIndices(indices, ref indexOffset, 0, k * 2 + 4, k * 2 + 2);
            AddTriangleIndices(indices, ref indexOffset, 1, k * 2 + 3, k * 2 + 5);
        }

        return (vertices, indices);
    }

    internal static (D3D11Vertex[] Vertices, uint[] Indices) BuildCylinderGeometry(int segments = 8, bool solid = true)
    {
        ValidateRadialSegments(segments);
        var sides = BuildCylinderSidesGeometry(segments);
        if (!solid) return sides;
        return MergeGeometry(sides, BuildCylinderCapsGeometry(segments));
    }

    internal static (D3D11Vertex[] Vertices, uint[] Indices) BuildConeSidesGeometry(int segments)
    {
        var vertices = new D3D11Vertex[2 * segments + 1];
        var indices = new uint[3 * segments];
        var vertexOffset = 0;
        var indexOffset = 0;
        var azimuthStep = 2f * MathF.PI / segments;

        // Blitz3D V1.118 sets apex normals to (0, 1, 0) and base rim normals to pure radial (x, 0, z).
        for (var k = 0; k < segments; k++)
        {
            var uv = new Vector2((k + 0.5f) / segments, 0f);
            vertices[vertexOffset++] = new D3D11Vertex(Vector3.UnitY, Vector4.One, Vector3.UnitY, uv, uv);
        }

        var baseRingStart = vertexOffset;
        for (var k = 0; k <= segments; k++)
        {
            var (x, z) = CircleDirectionF(k, segments, azimuthStep);
            var normal = new Vector3(x, 0f, z);
            var uv = new Vector2((float)k / segments, 1f);
            vertices[vertexOffset++] = new D3D11Vertex(new Vector3(x, -1f, z), Vector4.One, normal, uv, uv);
        }

        for (var k = 0; k < segments; k++)
        {
            AddTriangleIndices(indices, ref indexOffset, k, baseRingStart + k + 1, baseRingStart + k);
        }

        return (vertices, indices);
    }

    internal static (D3D11Vertex[] Vertices, uint[] Indices) BuildConeCapGeometry(int segments)
    {
        var vertices = new D3D11Vertex[segments];
        var indices = new uint[3 * (segments - 2)];
        var vertexOffset = 0;
        var indexOffset = 0;
        var azimuthStep = 2f * MathF.PI / segments;

        // Blitz3D V1.118 preserves the rim vertices' radial normals (x, 0, z) on the cone bottom cap surface.
        for (var k = 0; k < segments; k++)
        {
            var (x, z) = CircleDirectionF(k, segments, azimuthStep);
            var normal = new Vector3(x, 0f, z);
            var uv = new Vector2(0.5f + 0.5f * x, 0.5f + 0.5f * z);
            vertices[vertexOffset++] = new D3D11Vertex(new Vector3(x, -1f, z), Vector4.One, normal, uv, uv);
        }

        for (var k = 0; k < segments - 2; k++)
        {
            AddTriangleIndices(indices, ref indexOffset, 0, k + 1, k + 2);
        }

        return (vertices, indices);
    }

    internal static (D3D11Vertex[] Vertices, uint[] Indices) BuildConeGeometry(int segments = 8, bool solid = true)
    {
        ValidateRadialSegments(segments);
        var sides = BuildConeSidesGeometry(segments);
        if (!solid) return sides;
        return MergeGeometry(sides, BuildConeCapGeometry(segments));
    }

    private static (D3D11Vertex[] Vertices, uint[] Indices) MergeGeometry(
        (D3D11Vertex[] Vertices, uint[] Indices) a,
        (D3D11Vertex[] Vertices, uint[] Indices) b)
    {
        var vertices = new D3D11Vertex[a.Vertices.Length + b.Vertices.Length];
        a.Vertices.CopyTo(vertices, 0);
        b.Vertices.CopyTo(vertices, a.Vertices.Length);
        var indices = new uint[a.Indices.Length + b.Indices.Length];
        a.Indices.CopyTo(indices, 0);
        var offset = (uint)a.Vertices.Length;
        for (var i = 0; i < b.Indices.Length; i++) indices[a.Indices.Length + i] = b.Indices[i] + offset;
        return (vertices, indices);
    }

    private static int CreatePrimitiveMesh(int parent, (D3D11Vertex[] Vertices, uint[] Indices) geometry) =>
        CreateMultiSurfacePrimitiveMesh(parent, geometry);

    private static int CreateMultiSurfacePrimitiveMesh(int parent, params (D3D11Vertex[] Vertices, uint[] Indices)[] parts)
    {
        CheckThreadIfStarted();
        var mesh = CreateMesh(parent);
        try
        {
            foreach (var geometry in parts)
            {
                var surface = GetSurface(CreateSurface(mesh));
                surface.Vertices.AddRange(geometry.Vertices);
                surface.Indices.AddRange(geometry.Indices);
                surface.Dirty = true;
            }
            return mesh;
        }
        catch
        {
            FreeEntity(mesh);
            throw;
        }
    }

    private static (float X, float Z) CircleDirectionF(int stepIndex, int totalSteps, float stepRadians)
    {
        if (stepIndex == 0 || stepIndex == totalSteps) return (0f, 1f);
        var angle = stepIndex * stepRadians;
        return (-MathF.Sin(angle), MathF.Cos(angle));
    }

    private static void AddTriangleIndices(uint[] indices, ref int indexOffset, int a, int b, int c)
    {
        indices[indexOffset++] = (uint)a;
        indices[indexOffset++] = (uint)b;
        indices[indexOffset++] = (uint)c;
    }

    private static void ValidateSphereSegments(int segments)
    {
        if (segments is < MinSphereSegments or > MaxPrimitiveSegments)
            throw new ArgumentOutOfRangeException(nameof(segments), segments,
                $"Sphere segments must be between {MinSphereSegments} and {MaxPrimitiveSegments}.");
    }

    private static void ValidateRadialSegments(int segments)
    {
        if (segments is < MinRadialSegments or > MaxPrimitiveSegments)
            throw new ArgumentOutOfRangeException(nameof(segments), segments,
                $"Segments must be between {MinRadialSegments} and {MaxPrimitiveSegments}.");
    }
}
