using System.Numerics;

namespace Blitz3DCS.Engine;

/// <summary>World-space triangle intersection, including coplanar contact.</summary>
public sealed class MeshIntersection(SceneTransform world)
{
    private readonly List<Triangle> triangles = [];
    private Vector3 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);

    private Vector3 Transform(Vector3 p)
    {
        var q = world.TransformPoint(new SceneVector3(p.X, p.Y, p.Z));
        return new Vector3(q.X, q.Y, q.Z);
    }

    public void Add(Vector3 a, Vector3 b, Vector3 c)
    {
        var triangle = new Triangle(Transform(a), Transform(b), Transform(c));
        if (triangle.Normal == Vector3.Zero) return;
        triangles.Add(triangle);
        min = Vector3.Min(min, triangle.Min);
        max = Vector3.Max(max, triangle.Max);
    }

    private static bool Disjoint(Vector3 a, Vector3 b) => a.X > b.X || a.Y > b.Y || a.Z > b.Z;

    public bool Intersects(MeshIntersection other)
    {
        if (Disjoint(min, other.max) || Disjoint(other.min, max)) return false;
        foreach (var a in triangles)
        {
            if (Disjoint(a.Min, other.max) || Disjoint(other.min, a.Max)) continue;
            foreach (var b in other.triangles)
                if (!Disjoint(a.Min, b.Max) && !Disjoint(b.Min, a.Max) && a.Overlaps(b)) return true;
        }
        return false;
    }

    private readonly struct Triangle(Vector3 a, Vector3 b, Vector3 c)
    {
        public readonly Vector3 Min = Vector3.Min(a, Vector3.Min(b, c));
        public readonly Vector3 Max = Vector3.Max(a, Vector3.Max(b, c));
        public readonly Vector3 Normal = Vector3.Cross(b - a, c - a);
        private Vector3 Edge(int i) => i == 0 ? b - a : i == 1 ? c - b : a - c;

        private (float Low, float High) Project(Vector3 axis)
        {
            float u = Vector3.Dot(a, axis), v = Vector3.Dot(b, axis), w = Vector3.Dot(c, axis);
            return (Math.Min(u, Math.Min(v, w)), Math.Max(u, Math.Max(v, w)));
        }

        private bool Separates(in Triangle other, Vector3 axis)
        {
            var x = Project(axis);
            var y = other.Project(axis);
            return x.Low > y.High || y.Low > x.High;
        }

        public bool Overlaps(in Triangle other)
        {
            if (Separates(other, Normal) || Separates(other, other.Normal)) return false;
            for (int i = 0; i < 3; i++)
            {
                var edge = Edge(i);
                if (Separates(other, Vector3.Cross(Normal, edge)) ||
                    Separates(other, Vector3.Cross(other.Normal, other.Edge(i)))) return false;
                for (int j = 0; j < 3; j++)
                    if (Separates(other, Vector3.Cross(edge, other.Edge(j)))) return false;
            }
            return true;
        }
    }
}
