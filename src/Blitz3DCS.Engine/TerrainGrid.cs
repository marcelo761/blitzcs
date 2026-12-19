using System.Numerics;

namespace Blitz3DCS.Engine;

/// <summary>A refined terrain vertex: terrain-local position and normal.</summary>
public readonly record struct TerrainVertex(Vector3 Position, Vector3 Normal);

/// <summary>
/// Port of Blitz3D's TerrainRep: a periodic, byte-quantized height field drawn as a binary triangle tree. Each
/// render splits the triangles with the largest projected error, seen from the camera, until the detail budget is
/// spent (ROAM). Collision walks the same tree down to the triangles whose error is zero, i.e. the full-resolution
/// surface with flat regions merged.
/// </summary>
public sealed class TerrainGrid
{
    // Triangle collisions in the original never set Collision::index, which keeps its ~0 (unsigned short) default.
    public const int CollisionTriangleIndex = 0xffff;
    private const float Epsilon = .000001f;

    private readonly byte[] heights;
    private readonly byte[] errors, bounds;
    private readonly int shift, mask, endTriangle;
    private bool errorsValid;
    public int Size { get; }
    public int Detail { get; private set; }
    public bool Morph { get; private set; }
    public bool Shading { get; private set; }

    public TerrainGrid(int size, ReadOnlySpan<byte> rgba = default)
    {
        if (size is < 1 or > 8192 || !BitOperations.IsPow2(size))
            throw new ArgumentOutOfRangeException(nameof(size), "Terrain size must be a power of two from 1 to 8192.");
        Size = size;
        shift = BitOperations.Log2((uint)size);
        mask = size - 1;
        endTriangle = size * size * 2;
        heights = new byte[size * size];
        errors = new byte[endTriangle];
        bounds = new byte[endTriangle];
        errorsValid = true;
        SetDetail(2000, false);
        if (rgba.IsEmpty) return;
        if (rgba.Length != size * size * 4) throw new ArgumentException("Expected a square RGBA height map.");
        // bbLoadTerrain: the brightest channel, image rows bottom-up.
        for (int y = 0, i = 0; y < size; y++)
            for (int x = 0; x < size; x++, i += 4)
                SetHeight(x, size - 1 - y, Math.Max(rgba[i], Math.Max(rgba[i + 1], rgba[i + 2])) / 255f, false);
    }

    public TerrainGrid Copy()
    {
        var copy = new TerrainGrid(Size) { Detail = Detail, Morph = Morph, Shading = Shading, errorsValid = errorsValid };
        heights.CopyTo(copy.heights, 0);
        errors.CopyTo(copy.errors, 0);
        bounds.CopyTo(copy.bounds, 0);
        return copy;
    }

    private float Sample(int x, int z) => heights[((z & mask) << shift) | (x & mask)] / 255f;

    /// <summary>Terrain::getHeight: zero outside 0..size, wrapped inside.</summary>
    public float Height(int x, int z) => x >= 0 && z >= 0 && x <= Size && z <= Size ? Sample(x, z) : 0;

    private float Interpolate(float x, float z)
    {
        int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
        float tx = x - ix, tz = z - iz;
        float h0 = Height(ix, iz), h1 = Height(ix + 1, iz), h2 = Height(ix, iz + 1), h3 = Height(ix + 1, iz + 1);
        float ha = (h1 - h0) * tx + h0, hb = (h3 - h2) * tx + h2;
        return (hb - ha) * tz + ha;
    }

    public SceneVector3 Project(SceneTransform world, float x, float y, float z)
    {
        var p = world.InverseTransformPoint(new SceneVector3(x, y, z));
        return world.TransformPoint(new SceneVector3(p.X, Interpolate(p.X, p.Z), p.Z));
    }

    /// <summary>TerrainRep::setDetail: the triangle budget each render may spend, and vertex morphing.</summary>
    public void SetDetail(int triangles, bool morph)
    {
        Morph = morph;
        Detail = triangles;
    }

    public void SetShading(bool enabled) => Shading = enabled;

    /// <summary>
    /// Terrain::setHeight: ignored outside 0..size. The height is stored as <c>unsigned char = h*255</c>, the
    /// truncating conversion the original compiles to, so out-of-range values wrap rather than clamp.
    /// A realtime change updates the error tree at once; otherwise it is rebuilt before the next use.
    /// </summary>
    public void SetHeight(int x, int z, float height, bool realtime)
    {
        if (x < 0 || z < 0 || x > Size || z > Size) return;
        var scaled = height * 255f;
        heights[((z & mask) << shift) | (x & mask)] =
            (byte)(scaled >= -2147483648f && scaled < 2147483648f ? (int)scaled : int.MinValue);
        if (!errorsValid) return;
        if (realtime)
        {
            Vert v0 = Corner(0, 0), v1 = Corner(Size, 0), v2 = Corner(Size, Size), v3 = Corner(0, Size);
            CalculateError(2, x, z, v1, v2, v0);
            CalculateError(3, x, z, v3, v0, v2);
            return;
        }
        errorsValid = false;
    }

    private struct Vert
    {
        public int X, Z;
        public Vector3 V;
        public float SourceY;
    }

    private Vert Corner(int x, int z)
    {
        var y = Sample(x, z);
        return new Vert { X = x, Z = z, V = new Vector3(x, y, z), SourceY = y };
    }

    private Vector3 Normal(int x, int z)
    {
        Vector3 vt = new(x, Sample(x, z), z), v0 = new(x, Sample(x, z - 1), z - 1), v1 = new(x + 1, Sample(x + 1, z), z),
            v2 = new(x, Sample(x, z + 1), z + 1), v3 = new(x - 1, Sample(x - 1, z), z);
        return Vector3.Normalize(PlaneNormal(vt, v1, v0) + PlaneNormal(vt, v2, v1) + PlaneNormal(vt, v3, v2) + PlaneNormal(vt, v0, v3));
    }

    private static Vector3 PlaneNormal(Vector3 v0, Vector3 v1, Vector3 v2) => Vector3.Normalize(Vector3.Cross(v1 - v0, v2 - v0));

    private static byte Quantize(float value) => value >= 1 ? (byte)255 : (byte)(int)MathF.Ceiling(value * 255f);

    private (byte Error, byte Bound) CalculateError(int id, in Vert v0, in Vert v1, in Vert v2)
    {
        var y = MathF.Max(v0.V.Y, MathF.Max(v1.V.Y, v2.V.Y));
        byte error = 0, bound = Quantize(y);
        if (id >= endTriangle) return (error, bound);
        var tv = Corner((v1.X + v2.X) / 2, (v1.Z + v2.Z) / 2);
        var e = MathF.Abs(tv.V.Y - (v1.V.Y + v2.V.Y) / 2);
        error = Quantize(e - Epsilon);
        var left = CalculateError(id * 2, tv, v2, v0);
        var right = CalculateError(id * 2 + 1, tv, v0, v1);
        return Store(id, error, bound, left, right);
    }

    private (byte Error, byte Bound) CalculateError(int id, int x, int z, in Vert v0, in Vert v1, in Vert v2)
    {
        var y = MathF.Max(v0.V.Y, MathF.Max(v1.V.Y, v2.V.Y));
        byte error = 0, bound = Quantize(y);
        if (id >= endTriangle) return (error, bound);
        // Only the triangles holding x/z change.
        if ((x - v0.X) * -(v1.Z - v0.Z) + (z - v0.Z) * (v1.X - v0.X) < 0 ||
            (x - v1.X) * -(v2.Z - v1.Z) + (z - v1.Z) * (v2.X - v1.X) < 0 ||
            (x - v2.X) * -(v0.Z - v2.Z) + (z - v2.Z) * (v0.X - v2.X) < 0)
            return (errors[id], bounds[id]);
        var tv = Corner((v1.X + v2.X) / 2, (v1.Z + v2.Z) / 2);
        var e = MathF.Abs(tv.V.Y - (v1.V.Y + v2.V.Y) / 2);
        error = Quantize(e - Epsilon);
        var left = CalculateError(id * 2, x, z, tv, v2, v0);
        var right = CalculateError(id * 2 + 1, x, z, tv, v0, v1);
        return Store(id, error, bound, left, right);
    }

    private (byte, byte) Store(int id, byte error, byte bound, (byte Error, byte Bound) left, (byte Error, byte Bound) right)
    {
        error = Math.Max(error, Math.Max(left.Error, right.Error));
        bound = Math.Max(bound, Math.Max(left.Bound, right.Bound));
        errors[id] = error;
        bounds[id] = bound;
        return (error, bound);
    }

    private void ValidateErrors()
    {
        if (errorsValid) return;
        Vert v0 = Corner(0, 0), v1 = Corner(Size, 0), v2 = Corner(Size, Size), v3 = Corner(0, Size);
        CalculateError(2, v1, v2, v0);
        CalculateError(3, v3, v0, v2);
        errorsValid = true;
    }

    /// <summary>
    /// The triangles TerrainRep::collide tests, in terrain-local space and in the original's winding: the binary
    /// tree walked down to the triangles with no error, so flat regions stay merged.
    /// </summary>
    public SceneCollisionTriangle[] CollisionTriangles()
    {
        ValidateErrors();
        var triangles = new List<SceneCollisionTriangle>();
        Vert v0 = Corner(0, 0), v1 = Corner(Size, 0), v2 = Corner(Size, Size), v3 = Corner(0, Size);
        CollectCollision(triangles, 2, v1, v2, v0);
        CollectCollision(triangles, 3, v3, v0, v2);
        return triangles.ToArray();
    }

    private void CollectCollision(List<SceneCollisionTriangle> triangles, int id, in Vert v0, in Vert v1, in Vert v2)
    {
        if (id >= endTriangle || errors[id] == 0)
        {
            triangles.Add(new SceneCollisionTriangle(Scene(v0.V), Scene(v2.V), Scene(v1.V), CollisionTriangleIndex));
            return;
        }
        var tv = Corner((v1.X + v2.X) / 2, (v1.Z + v2.Z) / 2);
        CollectCollision(triangles, id * 2, tv, v2, v0);
        CollectCollision(triangles, id * 2 + 1, tv, v0, v1);
    }

    private static SceneVector3 Scene(Vector3 v) => new(v.X, v.Y, v.Z);

    // ---- TerrainRep::render ----

    private sealed class Tri
    {
        public int Id, Clip, V0, V1, V2;
        public Tri? E0, E1, E2;
        public float ProjectedError;

        public void Unlink()
        {
            Detach(E0);
            Detach(E1);
            Detach(E2);
        }

        private void Detach(Tri? neighbour)
        {
            if (neighbour is null) return;
            if (neighbour.E0 == this) neighbour.E0 = null;
            else if (neighbour.E1 == this) neighbour.E1 = null;
            else neighbour.E2 = null;
        }

        // Points the neighbour that linked to the triangle being split at its replacement.
        public void Relink(Tri old)
        {
            if (E2 is not { } p) return;
            if (p.E0 == old) p.E0 = this;
            else if (p.E1 == old) p.E1 = this;
            else p.E2 = this;
        }
    }

    private readonly List<Tri> pool = [];
    private int poolUsed;
    private readonly List<Vert> verts = [];
    private readonly List<Tri> output = [];
    private readonly List<Tri> queue = [];
    private Plane[] frustum = new Plane[6];
    private Vector3 eye;
    private int outCount;

    private Tri NewTri(int id, int clip, int v0, int v1, int v2, Tri? e0 = null, Tri? e1 = null, Tri? e2 = null)
    {
        if (poolUsed == pool.Count) pool.Add(new Tri());
        var t = pool[poolUsed++];
        t.Id = id; t.Clip = clip; t.V0 = v0; t.V1 = v1; t.V2 = v2; t.E0 = e0; t.E1 = e1; t.E2 = e2; t.ProjectedError = 0;
        return t;
    }

    // std::priority_queue<Tri*, vector, proj_err less> as the original's STL implements push_heap/pop_heap, so
    // equal errors split in the same order and the queue's leftover vector has the same layout.
    private void Push(Tri t)
    {
        var hole = queue.Count;
        queue.Add(t);
        while (hole > 0)
        {
            var parent = (hole - 1) / 2;
            if (!(queue[parent].ProjectedError < t.ProjectedError)) break;
            queue[hole] = queue[parent];
            hole = parent;
        }
        queue[hole] = t;
    }

    private Tri Pop()
    {
        var top = queue[0];
        var last = queue.Count - 1;
        var value = queue[last];
        queue[last] = top;
        // _Adjust_heap(first, 0, last, value): move the hole to the bottom along the larger child, then push up.
        int hole = 0, child = 2;
        for (; child < last; child = 2 * child + 2)
        {
            if (queue[child].ProjectedError < queue[child - 1].ProjectedError) child--;
            queue[hole] = queue[child];
            hole = child;
        }
        if (child == last)
        {
            queue[hole] = queue[last - 1];
            hole = last - 1;
        }
        while (hole > 0)
        {
            var parent = (hole - 1) / 2;
            if (!(queue[parent].ProjectedError < value.ProjectedError)) break;
            queue[hole] = queue[parent];
            hole = parent;
        }
        queue[hole] = value;
        queue.RemoveAt(last);
        return top;
    }

    private void Insert(Tri t)
    {
        // Quicker clip check for triangles that will not be split.
        if (t.Id >= endTriangle || errors[t.Id] == 0)
        {
            if ((t.Clip & 63) != 0)
            {
                Vector3 e0 = verts[t.V0].V, e1 = verts[t.V1].V, e2 = verts[t.V2].V;
                for (var n = 0; n < 6; n++)
                {
                    if ((t.Clip & (1 << n)) == 0) continue;
                    var p = frustum[n];
                    if (Plane.DotCoordinate(p, e0) < 0 && Plane.DotCoordinate(p, e1) < 0 && Plane.DotCoordinate(p, e2) < 0)
                    {
                        t.Unlink();
                        ++outCount;
                        return;
                    }
                }
            }
            t.Clip |= 128;
            output.Add(t);
            ++outCount;
            return;
        }

        if (t.Id < endTriangle / 2 && (t.Clip & 63) != 0)
        {
            Vector3 e0 = verts[t.V0].V, e1 = verts[t.V1].V, e2 = verts[t.V2].V;
            Vector3 e3 = e0, e4 = e1, e5 = e2;
            e0.Y = e1.Y = e2.Y = 0;
            e3.Y = e4.Y = e5.Y = bounds[t.Id] / 255f;
            for (var n = 0; n < 6; n++)
            {
                var bit = 1 << n;
                if ((t.Clip & bit) == 0) continue;
                var p = frustum[n];
                var inside = (Plane.DotCoordinate(p, e0) >= 0 ? 1 : 0) + (Plane.DotCoordinate(p, e1) >= 0 ? 1 : 0) +
                    (Plane.DotCoordinate(p, e2) >= 0 ? 1 : 0) + (Plane.DotCoordinate(p, e3) >= 0 ? 1 : 0) +
                    (Plane.DotCoordinate(p, e4) >= 0 ? 1 : 0) + (Plane.DotCoordinate(p, e5) >= 0 ? 1 : 0);
                if (inside == 0)
                {
                    t.Unlink();
                    ++outCount;
                    return;
                }
                if (inside == 6) t.Clip &= ~bit;
            }
        }

        if ((t.Clip & 128) != 0) output.Add(t);
        else
        {
            var middle = (verts[t.V1].V + verts[t.V2].V) / 2;
            var d = Vector3.Distance(eye, middle);
            if (d < Epsilon) d = Epsilon;
            t.ProjectedError = errors[t.Id] / d;
            if (t.ProjectedError > Epsilon) Push(t);
            else
            {
                t.Clip |= 128;
                output.Add(t);
            }
        }
        ++outCount;
    }

    private void Split(Tri t)
    {
        if (t.E2 is { } neighbour && neighbour.E2 != t) Split(neighbour);

        var tv = verts.Count;
        Vert a = verts[t.V1], b = verts[t.V2];
        int x = (a.X + b.X) / 2, z = (a.Z + b.Z) / 2;
        verts.Add(new Vert { X = x, Z = z, V = new Vector3(x, Sample(x, z), z), SourceY = (a.V.Y + b.V.Y) / 2 });

        var tl = NewTri(t.Id * 2, t.Clip, tv, t.V2, t.V0, null, null, t.E0);
        tl.Relink(t);
        var tr = NewTri(t.Id * 2 + 1, t.Clip, tv, t.V0, t.V1, null, tl, t.E1);
        tl.E0 = tr;
        tr.Relink(t);

        if (t.E2 is { } bottom)
        {
            var br = NewTri(bottom.Id * 2, bottom.Clip, tv, bottom.V2, bottom.V0, null, tr, bottom.E0);
            tr.E0 = br;
            br.Relink(bottom);
            var bl = NewTri(bottom.Id * 2 + 1, bottom.Clip, tv, bottom.V0, bottom.V1, tl, br, bottom.E1);
            tl.E1 = br.E0 = bl;
            bl.Relink(bottom);
            bottom.Id = 0;
            --outCount;
            Insert(br);
            Insert(bl);
        }
        t.Id = 0;
        --outCount;
        Insert(tl);
        Insert(tr);
    }

    /// <summary>
    /// TerrainRep::render. <paramref name="localFrustum"/> holds the six camera planes in terrain-local space
    /// (inside where the distance is not negative) and <paramref name="localEye"/> the camera position there.
    /// Fills <paramref name="vertices"/> and <paramref name="indices"/>; nothing when every triangle is culled.
    /// </summary>
    public void Render(ReadOnlySpan<Plane> localFrustum, Vector3 localEye, List<TerrainVertex> vertices, List<uint> indices)
    {
        if (localFrustum.Length != 6) throw new ArgumentException("Expected six frustum planes.", nameof(localFrustum));
        vertices.Clear();
        indices.Clear();
        ValidateErrors();
        localFrustum.CopyTo(frustum);
        eye = localEye;
        poolUsed = 0;
        outCount = 0;
        verts.Clear();
        output.Clear();
        queue.Clear();
        verts.Add(Corner(0, 0));
        verts.Add(Corner(Size, 0));
        verts.Add(Corner(Size, Size));
        verts.Add(Corner(0, Size));

        var t0 = NewTri(2, 0x3f, 1, 2, 0);
        var t1 = NewTri(3, 0x3f, 3, 0, 2);
        t0.E2 = t1;
        t1.E2 = t0;
        Insert(t0);
        Insert(t1);

        while (queue.Count != 0 && outCount < Detail)
        {
            var t = Pop();
            if (t.Id != 0) Split(t);
        }

        if (outCount == 0) return;

        var pending = 0;
        foreach (var t in queue)
        {
            if (t.Id == 0) continue;
            output.Add(t);
            pending++;
        }

        // Vertex morphing: the newest vertices ease from their parents' average to their true height.
        if (Morph && pending / 4 is var morphCount and > 0)
        {
            morphCount = Math.Min(morphCount, verts.Count);
            float step = 1f / morphCount, amount = 0;
            for (var vn = verts.Count - morphCount; vn < verts.Count; vn++)
            {
                var v = verts[vn];
                v.V.Y += (v.SourceY - v.V.Y) * amount;
                verts[vn] = v;
                amount += step;
            }
        }

        foreach (var v in verts)
            vertices.Add(new TerrainVertex(v.V, Shading ? Normal((int)v.V.X, (int)v.V.Z) : Vector3.UnitY));
        foreach (var t in output)
        {
            if (t.Id == 0) continue;
            indices.Add((uint)t.V0);
            indices.Add((uint)t.V2);
            indices.Add((uint)t.V1);
        }
    }
}
