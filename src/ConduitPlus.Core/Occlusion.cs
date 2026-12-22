namespace ConduitPlus.Core;

public readonly record struct OcclusionPoint(double X, double Y, double Z)
{
    public static OcclusionPoint operator +(OcclusionPoint a, OcclusionPoint b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static OcclusionPoint operator -(OcclusionPoint a, OcclusionPoint b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static OcclusionPoint operator *(OcclusionPoint a, double b) => new(a.X * b, a.Y * b, a.Z * b);
    internal double Axis(int axis) => axis == 0 ? X : axis == 1 ? Y : Z;
    internal double Dot(OcclusionPoint b) => X * b.X + Y * b.Y + Z * b.Z;
    internal OcclusionPoint Cross(OcclusionPoint b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
    internal double Magnitude => Math.Max(Math.Abs(X), Math.Max(Math.Abs(Y), Math.Abs(Z)));
}

public readonly record struct OcclusionTriangle(OcclusionPoint A, OcclusionPoint B, OcclusionPoint C);

public readonly record struct OcclusionSegment(OcclusionPoint Near, OcclusionPoint Anchor, double WorldUnitsPerPixel)
{
    public bool IsOccluded(OccluderIndex index)
    {
        var offset = Anchor - Near;
        var distance = Math.Sqrt(offset.Dot(offset));
        var bias = Math.Max(WorldUnitsPerPixel * 0.25,
            Math.Max(Near.Magnitude, Anchor.Magnitude) * (16 * 2.220446049250313e-16));
        return double.IsFinite(distance) && distance > bias &&
            index.AnyHit(Near, offset * (1 / distance), distance - bias);
    }
}

public sealed class OccluderIndex
{
    private const int TrianglesPerLeaf = 4;
    private static readonly OccluderIndex Empty = new([], [], []);

    private readonly Node[] _nodes;
    private readonly OcclusionTriangle[] _triangles;
    private readonly OccluderIndex[] _parts;

    private OccluderIndex(Node[] nodes, OcclusionTriangle[] triangles, OccluderIndex[] parts)
    {
        _nodes = nodes;
        _triangles = triangles;
        _parts = parts;
    }

    public static OccluderIndex Build(IEnumerable<OcclusionTriangle> triangles)
    {
        var valid = triangles.Where(t => double.IsFinite(t.A.Magnitude + t.B.Magnitude + t.C.Magnitude)
            && (t.B - t.A).Cross(t.C - t.A).Magnitude > 0).ToArray();
        if (valid.Length == 0) return Empty;

        var entries = new BuildEntry[valid.Length];
        for (var i = 0; i < valid.Length; i++) entries[i] = new(Bounds.Around(valid[i]), i);
        var nodes = BuildNodes(entries, TrianglesPerLeaf);
        if (valid.Length <= TrianglesPerLeaf) return new(nodes, valid, []);

        var ordered = new OcclusionTriangle[valid.Length];
        for (var i = 0; i < ordered.Length; i++) ordered[i] = valid[entries[i].Index];
        return new(nodes, ordered, []);
    }

    public static OccluderIndex Combine(IEnumerable<OccluderIndex> sources)
    {
        var parts = sources.Where(source => source._nodes.Length != 0).ToArray();
        if (parts.Length == 0) return Empty;
        if (parts.Length == 1) return parts[0];

        var entries = new BuildEntry[parts.Length];
        for (var i = 0; i < parts.Length; i++) entries[i] = new(parts[i]._nodes[0].Box, i);
        var nodes = BuildNodes(entries, 1);
        var ordered = new OccluderIndex[parts.Length];
        for (var i = 0; i < ordered.Length; i++) ordered[i] = parts[entries[i].Index];
        return new(nodes, [], ordered);
    }

    public bool AnyHit(OcclusionPoint origin, OcclusionPoint unitDirection, double limit) =>
        Trace(origin, unitDirection, limit, true) < limit;

    public double? ClosestHit(OcclusionPoint origin, OcclusionPoint unitDirection, double limit)
    {
        var result = Trace(origin, unitDirection, limit, false);
        return result < limit ? result : null;
    }

    private double Trace(OcclusionPoint origin, OcclusionPoint direction, double limit, bool any)
    {
        if (_nodes.Length == 0 || !(limit > 0)) return limit;
        var ray = new Ray(origin, direction, new(1 / direction.X, 1 / direction.Y, 1 / direction.Z));
        return _nodes[0].Box.Entry(ray, limit) < limit ? Visit(0, ray, limit, any) : limit;
    }

    // Halving an int-sized range takes at most 31 splits, so depth is bounded per level of combination.
    private double Visit(int index, in Ray ray, double limit, bool any)
    {
        ref readonly var node = ref _nodes[index];
        if (node.Count != 0)
        {
            if (_parts.Length != 0) return _parts[node.First].Visit(0, ray, limit, any);
            foreach (ref readonly var triangle in _triangles.AsSpan(node.First, node.Count))
            {
                // The box rejects most misses on its first axis, well before a full intersection.
                if (node.Count > 1 && !Bounds.MayHit(triangle, ray, limit)) continue;
                var distance = VisitTriangle(triangle, ray, limit);
                if (distance >= limit) continue;
                if (any) return distance;
                limit = distance;
            }
            return limit;
        }

        var left = node.First;
        var right = left + 1;
        var first = _nodes[left].Box.Entry(ray, limit);
        var second = _nodes[right].Box.Entry(ray, limit);
        if (second < first)
        {
            (left, right) = (right, left);
            (first, second) = (second, first);
        }
        var hit = first < limit ? Visit(left, ray, limit, any) : limit;
        if (any && hit < limit) return hit;
        return second < hit ? Visit(right, ray, hit, any) : hit;
    }

    private static double VisitTriangle(in OcclusionTriangle triangle, in Ray ray, double limit)
    {
        var ab = triangle.B - triangle.A;
        var ac = triangle.C - triangle.A;
        var cross = ray.Direction.Cross(ac);
        var determinant = ab.Dot(cross);
        if (determinant == 0) return limit;
        var offset = ray.Origin - triangle.A;
        var u = offset.Dot(cross) / determinant;
        if (u < 0 || u > 1) return limit;
        var q = offset.Cross(ab);
        var v = ray.Direction.Dot(q) / determinant;
        if (v < 0 || u + v > 1) return limit;
        var t = ac.Dot(q) / determinant;
        return t >= 0 && t < limit ? t : limit;
    }

    private static Node[] BuildNodes(BuildEntry[] entries, int leafSize)
    {
        // Find the deepest full level. Its ranges differ in size by at most one.
        // Each range past leafSize has two children on the last level.
        var ranges = 1;
        while ((long)ranges * leafSize * 2 < entries.Length) ranges *= 2;
        var splits = Math.Clamp(entries.Length - (long)ranges * leafSize, 0, ranges);
        var nodes = new Node[checked((int)(2 * (ranges + splits) - 1))];
        var next = 1;
        BuildNode(entries, nodes, 0, entries.Length, leafSize, 0, ref next);
        return nodes;
    }

    private static void BuildNode(BuildEntry[] entries, Node[] nodes, int start, int count, int leafSize,
        int index, ref int next)
    {
        var box = entries[start].Box;
        var centers = box.Center;
        for (var i = start + 1; i < start + count; i++)
        {
            box = box.Union(entries[i].Box);
            centers = centers.Union(entries[i].Box.Center);
        }
        if (count <= leafSize)
        {
            nodes[index] = new(box, start, count);
            return;
        }
        // Split where the centers spread most: a long axis on which they all coincide separates nothing.
        var extent = centers.Max - centers.Min;
        var axis = extent.X >= extent.Y && extent.X >= extent.Z ? 0 : extent.Y >= extent.Z ? 1 : 2;
        var half = count / 2;
        PartitionMedian(entries, start, start + count - 1, start + half, axis);
        var child = next;
        next += 2;
        nodes[index] = new(box, child, 0);
        BuildNode(entries, nodes, start, half, leafSize, child, ref next);
        BuildNode(entries, nodes, start + half, count - half, leafSize, child + 1, ref next);
    }

    private static void PartitionMedian(BuildEntry[] entries, int low, int high, int median, int axis)
    {
        double Center(in BuildEntry entry) => entry.Box.Min.Axis(axis) + entry.Box.Max.Axis(axis);
        while (low < high)
        {
            var pivot = Center(entries[low + (high - low) / 2]);
            var left = low;
            var right = high;
            while (left <= right)
            {
                while (Center(entries[left]) < pivot) left++;
                while (Center(entries[right]) > pivot) right--;
                if (left > right) break;
                (entries[left], entries[right]) = (entries[right], entries[left]);
                left++;
                right--;
            }
            if (median <= right) high = right;
            else if (median >= left) low = left;
            else break;
        }
    }

    // A branch stores its first child (the second is adjacent). A leaf stores its payload range.
    private readonly record struct Node(Bounds Box, int First, int Count);
    private readonly record struct BuildEntry(Bounds Box, int Index);
    private readonly record struct Ray(OcclusionPoint Origin, OcclusionPoint Direction, OcclusionPoint Inverse);

    private readonly record struct Bounds(OcclusionPoint Min, OcclusionPoint Max)
    {
        public static Bounds Around(in OcclusionTriangle t) => new(Minimum(Minimum(t.A, t.B), t.C), Maximum(Maximum(t.A, t.B), t.C));
        /// <summary>Twice the center, as an empty box.</summary>
        public Bounds Center => new(Min + Max, Min + Max);
        public Bounds Union(Bounds b) => new(Minimum(Min, b.Min), Maximum(Max, b.Max));
        private static OcclusionPoint Minimum(OcclusionPoint a, OcclusionPoint b) =>
            new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
        private static OcclusionPoint Maximum(OcclusionPoint a, OcclusionPoint b) =>
            new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));

        public double Entry(in Ray ray, double limit)
        {
            var near = 0d;
            var far = limit;
            return Clip(Min.X - ray.Origin.X, Max.X - ray.Origin.X, ray.Inverse.X, ref near, ref far)
                && Clip(Min.Y - ray.Origin.Y, Max.Y - ray.Origin.Y, ray.Inverse.Y, ref near, ref far)
                && Clip(Min.Z - ray.Origin.Z, Max.Z - ray.Origin.Z, ray.Inverse.Z, ref near, ref far)
                ? near : limit;
        }

        /// <summary>Same answer as Around(t).Entry(ray, limit) &lt; limit, stopping at the first axis that misses.</summary>
        public static bool MayHit(in OcclusionTriangle t, in Ray ray, double limit)
        {
            var near = 0d;
            var far = limit;
            return Clip(t.A.X, t.B.X, t.C.X, ray.Origin.X, ray.Inverse.X, ref near, ref far)
                && Clip(t.A.Y, t.B.Y, t.C.Y, ray.Origin.Y, ray.Inverse.Y, ref near, ref far)
                && Clip(t.A.Z, t.B.Z, t.C.Z, ray.Origin.Z, ray.Inverse.Z, ref near, ref far)
                && near < limit;
        }

        private static bool Clip(double a, double b, double c, double origin, double inverse, ref double near, ref double far)
        {
            if (double.IsInfinity(inverse))
                return !(a > origin && b > origin && c > origin) && !(a < origin && b < origin && c < origin);
            var lo = Math.Min(Math.Min(a, b), c);
            var hi = Math.Max(Math.Max(a, b), c);
            return Clip(lo - origin, hi - origin, inverse, ref near, ref far);
        }

        private static bool Clip(double lo, double hi, double inverse, ref double near, ref double far)
        {
            if (double.IsInfinity(inverse)) return lo <= 0 && hi >= 0;
            if (inverse < 0) (lo, hi) = (hi, lo);
            near = Math.Max(near, lo * inverse);
            far = Math.Min(far, hi * inverse);
            return near <= far;
        }
    }
}

