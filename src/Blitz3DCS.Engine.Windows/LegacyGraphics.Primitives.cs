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

    /// <summary>Creates a unit-radius, height-2 cylinder mesh with optional flat top and bottom caps.</summary>
    public static int CreateCylinder(int segments = 8, int solid = 1, int parent = 0)
    {
        ValidateRadialSegments(segments);
        return CreatePrimitiveMesh(parent, BuildCylinderGeometry(segments, solid != 0));
    }

    /// <summary>Creates a unit-radius, height-2 cone mesh with an apex at +Y and an optional flat base cap.</summary>
    public static int CreateCone(int segments = 8, int solid = 1, int parent = 0)
    {
        ValidateRadialSegments(segments);
        return CreatePrimitiveMesh(parent, BuildConeGeometry(segments, solid != 0));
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
        var azimuthStep = 2.0 * Math.PI / horizontalSegments;
        var polarStep = Math.PI / verticalSegments;

        for (var lat = 1; lat < verticalSegments; lat++)
        {
            var phi = lat * polarStep;
            var y = (float)Math.Cos(phi);
            var ringRadius = Math.Sin(phi);
            var v = (float)lat / verticalSegments;

            for (var j = 0; j <= horizontalSegments; j++)
            {
                var (unitX, unitZ) = CircleDirection(j, horizontalSegments, azimuthStep);
                var position = new Vector3((float)(unitX * ringRadius), y, (float)(unitZ * ringRadius));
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

    internal static (D3D11Vertex[] Vertices, uint[] Indices) BuildCylinderGeometry(int segments = 8, bool solid = true)
    {
        ValidateRadialSegments(segments);

        var ringStride = segments + 1;
        var vertices = new D3D11Vertex[solid ? 4 * ringStride : 2 * ringStride];
        var indices = new uint[solid ? 12 * segments : 6 * segments];
        var vertexOffset = 0;
        var indexOffset = 0;
        var azimuthStep = 2.0 * Math.PI / segments;

        var topRingStart = vertexOffset;
        for (var j = 0; j <= segments; j++)
        {
            var (x, z) = CircleDirection(j, segments, azimuthStep);
            var normal = new Vector3((float)x, 0f, (float)z);
            var uv = new Vector2((float)j / segments, 0f);
            vertices[vertexOffset++] = new D3D11Vertex(new Vector3(normal.X, 1f, normal.Z), Vector4.One, normal, uv, uv);
        }

        var bottomRingStart = vertexOffset;
        for (var j = 0; j <= segments; j++)
        {
            var (x, z) = CircleDirection(j, segments, azimuthStep);
            var normal = new Vector3((float)x, 0f, (float)z);
            var uv = new Vector2((float)j / segments, 1f);
            vertices[vertexOffset++] = new D3D11Vertex(new Vector3(normal.X, -1f, normal.Z), Vector4.One, normal, uv, uv);
        }

        for (var j = 0; j < segments; j++)
        {
            var topLeft = topRingStart + j;
            var topRight = topLeft + 1;
            var bottomLeft = bottomRingStart + j;
            var bottomRight = bottomLeft + 1;
            AddTriangleIndices(indices, ref indexOffset, topLeft, topRight, bottomRight);
            AddTriangleIndices(indices, ref indexOffset, topLeft, bottomRight, bottomLeft);
        }

        if (solid)
        {
            AddCap(vertices, ref vertexOffset, indices, ref indexOffset, segments, azimuthStep, top: true);
            AddCap(vertices, ref vertexOffset, indices, ref indexOffset, segments, azimuthStep, top: false);
        }

        return (vertices, indices);
    }

    internal static (D3D11Vertex[] Vertices, uint[] Indices) BuildConeGeometry(int segments = 8, bool solid = true)
    {
        ValidateRadialSegments(segments);

        var ringStride = segments + 1;
        var vertices = new D3D11Vertex[segments + ringStride + (solid ? ringStride : 0)];
        var indices = new uint[solid ? 6 * segments : 3 * segments];
        var vertexOffset = 0;
        var indexOffset = 0;
        var azimuthStep = 2.0 * Math.PI / segments;

        var invSlantLength = 1f / MathF.Sqrt(5f);
        var normalY = invSlantLength;
        var normalRadial = 2f * invSlantLength;

        for (var j = 0; j < segments; j++)
        {
            var midAngle = (j + 0.5) * azimuthStep;
            var midX = (float)(-Math.Sin(midAngle));
            var midZ = (float)Math.Cos(midAngle);
            var normal = Vector3.Normalize(new Vector3(midX * normalRadial, normalY, midZ * normalRadial));
            var uv = new Vector2((j + 0.5f) / segments, 0f);
            vertices[vertexOffset++] = new D3D11Vertex(Vector3.UnitY, Vector4.One, normal, uv, uv);
        }

        var baseRingStart = vertexOffset;
        for (var j = 0; j <= segments; j++)
        {
            var (x, z) = CircleDirection(j, segments, azimuthStep);
            var fx = (float)x;
            var fz = (float)z;
            var normal = Vector3.Normalize(new Vector3(fx * normalRadial, normalY, fz * normalRadial));
            var uv = new Vector2((float)j / segments, 1f);
            vertices[vertexOffset++] = new D3D11Vertex(new Vector3(fx, -1f, fz), Vector4.One, normal, uv, uv);
        }

        for (var j = 0; j < segments; j++)
        {
            AddTriangleIndices(indices, ref indexOffset, j, baseRingStart + j + 1, baseRingStart + j);
        }

        if (solid)
        {
            AddCap(vertices, ref vertexOffset, indices, ref indexOffset, segments, azimuthStep, top: false);
        }

        return (vertices, indices);
    }

    private static int CreatePrimitiveMesh(int parent, (D3D11Vertex[] Vertices, uint[] Indices) geometry)
    {
        CheckThreadIfStarted();
        var mesh = CreateMesh(parent);
        try
        {
            var surface = GetSurface(CreateSurface(mesh));
            surface.Vertices.AddRange(geometry.Vertices);
            surface.Indices.AddRange(geometry.Indices);
            surface.Dirty = true;
            return mesh;
        }
        catch
        {
            FreeEntity(mesh);
            throw;
        }
    }

    private static void AddCap(
        D3D11Vertex[] vertices,
        ref int vertexOffset,
        uint[] indices,
        ref int indexOffset,
        int segments,
        double azimuthStep,
        bool top)
    {
        var y = top ? 1f : -1f;
        var normal = top ? Vector3.UnitY : -Vector3.UnitY;
        var centerUv = new Vector2(0.5f, 0.5f);
        var centerIndex = vertexOffset;
        vertices[vertexOffset++] = new D3D11Vertex(new Vector3(0f, y, 0f), Vector4.One, normal, centerUv, centerUv);

        var rimStart = vertexOffset;
        for (var k = 0; k < segments; k++)
        {
            var (x, z) = CircleDirection(k, segments, azimuthStep);
            var fx = (float)x;
            var fz = (float)z;
            var uv = new Vector2(0.5f + 0.5f * fx, top ? 0.5f - 0.5f * fz : 0.5f + 0.5f * fz);
            vertices[vertexOffset++] = new D3D11Vertex(new Vector3(fx, y, fz), Vector4.One, normal, uv, uv);
        }

        for (var k = 0; k < segments; k++)
        {
            var next = (k + 1) % segments;
            if (top) AddTriangleIndices(indices, ref indexOffset, centerIndex, rimStart + next, rimStart + k);
            else AddTriangleIndices(indices, ref indexOffset, centerIndex, rimStart + k, rimStart + next);
        }
    }

    private static (double X, double Z) CircleDirection(int stepIndex, int totalSteps, double stepRadians)
    {
        if (stepIndex == 0 || stepIndex == totalSteps) return (0.0, 1.0);
        var angle = stepIndex * stepRadians;
        return (-Math.Sin(angle), Math.Cos(angle));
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
