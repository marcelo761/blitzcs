namespace Blitz3DCS.Engine;

/// <summary>
/// The Blitz3D LoaderMatrix conversion (bbblitz3d.cpp:149-218, loader_x.cpp, loader_3ds.cpp). Columns I, J and K
/// are the images of the file's X, Y and Z axes, so a point maps to x*I + y*J + z*K.
/// </summary>
public readonly record struct LoaderConversion(B3dVector3 I, B3dVector3 J, B3dVector3 K)
{
    public static LoaderConversion Identity { get; } = new(new(1, 0, 0), new(0, 1, 0), new(0, 0, 1));

    /// <summary>The default for 3DS files: Y and Z are swapped.</summary>
    public static LoaderConversion SwapYZ { get; } = new(new(1, 0, 0), new(0, 0, 1), new(0, 1, 0));

    public bool IsIdentity => this == Identity;

    /// <summary>A left-handed basis (negative determinant) reverses triangle winding and rotation angles.</summary>
    public bool FlipsWinding => Dot(Cross(I, J), K) < 0;

    public B3dVector3 Transform(B3dVector3 v) => new(
        I.X * v.X + J.X * v.Y + K.X * v.Z,
        I.Y * v.X + J.Y * v.Y + K.Y * v.Z,
        I.Z * v.X + J.Z * v.Y + K.Z * v.Z);

    /// <summary>Blitz3D Matrix::cofactor: the columns are j×k, k×i and i×j.</summary>
    public LoaderConversion Cofactor() => new(Cross(J, K), Cross(K, I), Cross(I, J));

    private static B3dVector3 Cross(B3dVector3 a, B3dVector3 b) =>
        new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    private static float Dot(B3dVector3 a, B3dVector3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    internal static B3dVector3 Normalize(B3dVector3 v)
    {
        var length = MathF.Sqrt(Dot(v, v));
        return length > 0 ? new(v.X / length, v.Y / length, v.Z / length) : v;
    }
}

/// <summary>Applies a loader conversion to every node, mesh and animation key of a loaded model.</summary>
public static class ModelConversion
{
    private const float Epsilon = .000001f;

    public static B3dModel Apply(B3dModel model, LoaderConversion conversion)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (conversion.IsIdentity) return model;
        var flip = conversion.FlipsWinding;
        var cofactor = conversion.Cofactor();
        var basis = new LoaderConversion(LoaderConversion.Normalize(conversion.I), LoaderConversion.Normalize(conversion.J),
            LoaderConversion.Normalize(conversion.K));
        Convert(model.Root, conversion, basis, cofactor, flip);
        return model;
    }

    private static void Convert(B3dNode node, LoaderConversion c, LoaderConversion basis, LoaderConversion cofactor, bool flip)
    {
        // Frame transforms are conjugated (conv * tform * -conv). The translation maps by conv; a uniform factor in
        // conv cancels in the rotation and scale, which therefore map by the normalized basis.
        node.Position = c.Transform(node.Position);
        node.Rotation = ConvertRotation(node.Rotation, basis, flip);
        node.Scale = ConvertScale(node.Scale, basis);
        for (var i = 0; i < node.Keys.Count; i++)
        {
            var key = node.Keys[i];
            node.Keys[i] = key with
            {
                Position = key.Position is { } p ? c.Transform(p) : null,
                Scale = key.Scale is { } s ? ConvertScale(s, c) : null,
                Rotation = key.Rotation is { } r ? ConvertRotation(r, c, flip) : null
            };
        }
        if (node.Mesh is { } mesh)
        {
            for (var i = 0; i < mesh.Vertices.Count; i++)
            {
                var vertex = mesh.Vertices[i];
                mesh.Vertices[i] = vertex with
                {
                    Position = c.Transform(vertex.Position),
                    Normal = vertex.Normal is { } n ? LoaderConversion.Normalize(cofactor.Transform(n)) : null
                };
            }
            if (flip)
                foreach (var group in mesh.TriangleGroups)
                    for (var i = 0; i < group.Triangles.Count; i++)
                    {
                        var t = group.Triangles[i];
                        group.Triangles[i] = new(t.A, t.C, t.B);
                    }
        }
        foreach (var child in node.Children) Convert(child, c, basis, cofactor, flip);
    }

    // loader_x.cpp:36-44: quaternion to axis/angle, transform the axis, negate the angle for a mirrored basis.
    private static B3dQuaternion ConvertRotation(B3dQuaternion rotation, LoaderConversion c, bool flip)
    {
        if (MathF.Abs(rotation.W) >= 1 - Epsilon) return new(1, 0, 0, 0);
        var length = MathF.Sqrt(rotation.W * rotation.W + rotation.X * rotation.X + rotation.Y * rotation.Y + rotation.Z * rotation.Z);
        if (length > 0) rotation = new(rotation.W / length, rotation.X / length, rotation.Y / length, rotation.Z / length);
        var half = MathF.Acos(Math.Clamp(rotation.W, -1f, 1f));
        if (flip) half = -half;
        var axis = LoaderConversion.Normalize(c.Transform(new(rotation.X, rotation.Y, rotation.Z)));
        var sin = MathF.Sin(half);
        return new(MathF.Cos(half), axis.X * sin, axis.Y * sin, axis.Z * sin);
    }

    // loader_x.cpp:51-52: the scale vector is transformed and made positive.
    private static B3dVector3 ConvertScale(B3dVector3 scale, LoaderConversion c)
    {
        var s = c.Transform(scale);
        return new(MathF.Abs(s.X), MathF.Abs(s.Y), MathF.Abs(s.Z));
    }
}
