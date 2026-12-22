using ConduitPlus.Core;
using Xunit;

namespace ConduitPlus.Core.Tests;

public sealed class OcclusionTests
{
    private static OcclusionTriangle Face(double z) => new(new(-1, -1, z), new(1, -1, z), new(0, 1, z));
    private static OcclusionSegment Segment(double anchorZ) => new(new(0, 0, 5), new(0, 0, anchorZ), 1);

    [Theory]
    [InlineData(0, false)]
    [InlineData(-0.24, false)]
    [InlineData(-0.25, false)]
    [InlineData(-0.26, true)]
    public void BiasExcludesOnlyTheEndpoint(double z, bool blocked) =>
        Assert.Equal(blocked, Segment(z).IsOccluded(OccluderIndex.Build([Face(0)])));

    [Fact]
    public void ClosedSolidBlocksItsBackAnchor()
    {
        var a = new OcclusionPoint(-1, -1, 1);
        var b = new OcclusionPoint(1, -1, 1);
        var c = new OcclusionPoint(0, 1, 1);
        var d = new OcclusionPoint(0, 0, -1);
        var index = OccluderIndex.Build([new(a, b, c), new(a, b, d), new(b, c, d), new(c, a, d)]);
        Assert.False(Segment(1).IsOccluded(index));
        Assert.True(Segment(-1).IsOccluded(index));
    }

    [Fact]
    public void GrazingTwoSidedRayAndEdgeHits()
    {
        var index = OccluderIndex.Build([Face(0)]);
        Assert.False(new OcclusionSegment(new(-2, -1, 1e-9), new(0, -1, 0), 0.01).IsOccluded(index));
        Assert.True(new OcclusionSegment(new(-2, -1, -1e-9), new(0.5, -1, 1e-9), 0.01).IsOccluded(index));
        Assert.False(index.AnyHit(new(-2, 0, 1), new(1, 0, 0), 10));
        Assert.Equal(1d, index.ClosestHit(new(-1, -1, 1), new(0, 0, -1), 10));
    }

    [Fact]
    public void EmptyAndDegenerateSnapshotsDoNotBlock()
    {
        var a = new OcclusionPoint(1, 1, 1);
        Assert.False(Segment(-1).IsOccluded(OccluderIndex.Build([])));
        var face = Face(0);
        var invalid = OccluderIndex.Build([new(a, a, a), new(a, a * 2, a * 3),
            face with { C = new(0, 1, double.NaN) }, face with { C = new(0, 1, double.NegativeInfinity) }]);
        Assert.False(Segment(-1).IsOccluded(invalid));
        Assert.Null(invalid.ClosestHit(new(0, 0, 1), new(0, 0, -1), 2));
        Assert.False(Segment(-1).IsOccluded(OccluderIndex.Combine([])));
        Assert.False(Segment(-1).IsOccluded(OccluderIndex.Combine([invalid, OccluderIndex.Build([])])));
    }

    [Fact]
    public void RayIntervalIncludesItsOriginAndExcludesItsLimit()
    {
        var index = OccluderIndex.Build([Face(0), Face(-1)]);
        var down = new OcclusionPoint(0, 0, -1);
        Assert.True(index.AnyHit(default, down, 1));
        Assert.Equal(0d, index.ClosestHit(default, down, 1));
        Assert.False(index.AnyHit(new(0, 0, 1), down, 1));
        Assert.Null(index.ClosestHit(new(0, 0, 1), down, 1));
    }

    [Fact]
    public void ClosestAndAnyHitAgreeWithAnIndependentPlaneOracle()
    {
        var random = new Random(991);
        var faces = Enumerable.Range(0, 600).Select(_ =>
        {
            var offset = new OcclusionPoint(random.NextDouble() * 20, random.NextDouble() * 20, random.NextDouble() * 20);
            return new OcclusionTriangle(offset, offset + new OcclusionPoint(1, 0, 0), offset + new OcclusionPoint(0, 1, 0));
        }).ToArray();
        var index = OccluderIndex.Combine(faces.Chunk(25).Select(OccluderIndex.Build));
        var reversed = OccluderIndex.Build(faces.AsEnumerable().Reverse());
        for (var i = 0; i < 500; i++)
        {
            var origin = new OcclusionPoint(random.NextDouble() * 21, random.NextDouble() * 21, 21);
            var expected = faces.Where(face => origin.X >= face.A.X && origin.Y >= face.A.Y &&
                origin.X - face.A.X + origin.Y - face.A.Y <= 1)
                .Select(face => (double?)(origin.Z - face.A.Z)).Min();
            var ray = new OcclusionPoint(0, 0, -1);
            Assert.Equal(expected, index.ClosestHit(origin, ray, 22));
            Assert.Equal(expected, reversed.ClosestHit(origin, ray, 22));
            Assert.Equal(expected.HasValue, index.AnyHit(origin, ray, 22));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1e6)]
    [InlineData(1e8)]
    public void RandomAndAxisAlignedRaysAgreeWithDirectIntersection(double offset)
    {
        var random = new Random(807);
        var translation = new OcclusionPoint(offset, -offset, offset);
        var faces = Enumerable.Range(0, 329)
            .Select(_ => RandomFace(random, translation + RandomVector(random) * 10)).ToArray();
        CompareWithDirectIntersection(OccluderIndex.Build(faces), faces, random, translation);
    }

    [Fact]
    public void RayJustOutsideATriangleMissesItInASharedLeafToo()
    {
        // The intersection alone rounds this ray onto the edge; only the triangle's own bounds exclude it.
        OcclusionTriangle face = new(new(1, 0, 0), new(0, 0, 0), new(0, 1, 0));
        OcclusionTriangle neighbour = new(new(-2, 0, 0), new(-1, 0, 0), new(-2, 1, 0));
        var origin = new OcclusionPoint(-1e-17, 0.5, 1);
        var down = new OcclusionPoint(0, 0, -1);
        foreach (var index in new[] { OccluderIndex.Build([face]), OccluderIndex.Build([face, neighbour]) })
        {
            Assert.False(index.AnyHit(origin, down, 2));
            Assert.Null(index.ClosestHit(origin, down, 2));
            Assert.Equal(1d, index.ClosestHit(origin with { X = 0 }, down, 2));
        }
    }

    [Fact]
    public void CombiningAnIndexWithItselfSharesItInsteadOfExpanding()
    {
        var index = OccluderIndex.Build([Face(0), Face(-1)]);
        for (var i = 0; i < 40; i++) index = OccluderIndex.Combine([index, index]);
        Assert.Equal(5d, index.ClosestHit(new(0, 0, 5), new(0, 0, -1), 10));
        Assert.False(index.AnyHit(new(5, 5, 5), new(0, 0, -1), 10));
    }

    [Fact]
    public void NestedCombinationOfThousandsOfPartsAgreesWithDirectIntersection()
    {
        var random = new Random(421);
        var translation = new OcclusionPoint(1e8, -1e8, 1e8);
        var faces = Enumerable.Range(0, 2409)
            .Select(_ => RandomFace(random, translation + RandomVector(random) * 10)).ToArray();
        var empty = OccluderIndex.Build([]);
        var individual = faces[..2400].Select(face => OccluderIndex.Build([face]));
        var nested = individual.Chunk(69).Select(chunk => OccluderIndex.Combine([empty, .. chunk]));
        var single = OccluderIndex.Build(faces[2400..]);
        var wrapped = OccluderIndex.Combine([empty, single, empty]);
        Assert.Same(single, wrapped);
        var index = OccluderIndex.Combine([.. nested, empty, wrapped]);

        CompareWithDirectIntersection(index, faces, random, translation);
    }

    private static OcclusionPoint RandomVector(Random random) =>
        new(random.NextDouble() * 2 - 1, random.NextDouble() * 2 - 1, random.NextDouble() * 2 - 1);

    private static OcclusionTriangle RandomFace(Random random, OcclusionPoint a) =>
        new(a, a + RandomVector(random), a + RandomVector(random));

    private static void CompareWithDirectIntersection(OccluderIndex index, OcclusionTriangle[] faces,
        Random random, OcclusionPoint translation)
    {
        OcclusionPoint[] axes = [new(-1, 0, 0), new(1, 0, 0), new(0, -1, 0), new(0, 1, 0), new(0, 0, -1), new(0, 0, 1)];
        for (var i = 0; i < 180; i++)
        {
            var direction = i % 2 == 0 ? axes[i / 2 % axes.Length] : RandomVector(random);
            direction *= 1 / Math.Sqrt(Dot(direction, direction));
            var face = faces[random.Next(faces.Length)];
            var target = face.A + ((face.B - face.A) + (face.C - face.A)) * (1d / 3);
            var origin = i % 4 < 2 ? target - direction * 15 : translation + RandomVector(random) * 15;
            var limit = i % 7 == 0 ? 10 : 30;
            var expected = DirectIntersection(faces, origin, direction, limit);
            var actual = index.ClosestHit(origin, direction, limit);

            Assert.Equal(expected.HasValue, index.AnyHit(origin, direction, limit));
            Assert.Equal(expected.HasValue, actual.HasValue);
            if (expected.HasValue) Assert.InRange(Math.Abs(expected.Value - actual!.Value), 0, 1e-9);
        }
    }

    private static double? DirectIntersection(OcclusionTriangle[] faces, OcclusionPoint origin,
        OcclusionPoint direction, double limit)
    {
        var closest = limit;
        foreach (var face in faces)
        {
            var ab = face.B - face.A;
            var ac = face.C - face.A;
            var normal = Cross(ab, ac);
            var denominator = Dot(normal, direction);
            if (denominator == 0) continue;
            var offset = origin - face.A;
            var distance = -Dot(normal, offset) / denominator;
            if (distance < 0 || distance >= closest) continue;
            var fromA = offset + direction * distance;
            var bc = face.C - face.B;
            if (Dot(normal, Cross(ab, fromA)) >= 0
                && Dot(normal, Cross(bc, fromA - ab)) >= 0
                && Dot(normal, Cross(fromA, ac)) >= 0)
            {
                closest = distance;
            }
        }
        return closest < limit ? closest : null;
    }

    private static double Dot(OcclusionPoint a, OcclusionPoint b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    private static OcclusionPoint Cross(OcclusionPoint a, OcclusionPoint b) =>
        new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    [Fact]
    public void FrameBudgetPrioritizesActiveAndPreservesRoundRobinProgress()
    {
        var index = OccluderIndex.Build([Face(0)]);
        var schedule = new OcclusionSchedule(4);
        OcclusionSegment?[] segments = [Segment(-1), Segment(-1), Segment(-1), Segment(-1)];
        var ticks = 0;
        schedule.Classify(index, 1, 1, segments, [3], () => ticks++ < 2);
        Assert.True(schedule.Answer(3, 1, 1).HasHit(true));
        Assert.False(schedule.Answer(3, 1, 1).HasHit(false));
        Assert.Equal(0.45, schedule.Answer(3, 1, 1).Opacity(true));
        Assert.False(schedule.Answer(2, 1, 1).Visible);
        for (var frame = 2; frame <= 4; frame++)
        {
            ticks = 0;
            schedule.Classify(index, 1, frame, segments, [], () => ticks++ < 1);
            Assert.True(schedule.Answer(frame - 1, 1, frame).Current);
        }
        Assert.True(schedule.Answer(0, 1, 4).Visible);
        Assert.False(schedule.Answer(0, 1, 4).HasHit(true));
        Assert.False(schedule.Answer(0, 2, 4).Visible);
        schedule.Classify(index, 1, 4, segments, [], () => true);
        for (var i = 0; i < segments.Length; i++) Assert.True(schedule.Answer(i, 1, 4).Current);
    }

    [Fact]
    public void ReservedBackgroundSlotsRevisitEveryCandidateInFourFrames()
    {
        var index = OccluderIndex.Build([]);
        var schedule = new OcclusionSchedule(7);
        var segments = Enumerable.Repeat<OcclusionSegment?>(Segment(-1), 7).ToArray();
        var last = new int[segments.Length];
        for (var frame = 1; frame <= 12; frame++)
        {
            schedule.Classify(index, 1, frame, segments, [0], () => false);
            for (var i = 0; i < segments.Length; i++)
            {
                if (schedule.Answer(i, 1, frame).Current) last[i] = frame;
                if (frame >= 4) Assert.InRange(frame - last[i], 0, 3);
            }
        }
    }
    [Fact]
    public void InvalidActiveSlotDoesNotResetSceneOrClassifyEarlierSlots()
    {
        var index = OccluderIndex.Build([]);
        var schedule = new OcclusionSchedule(2);
        OcclusionSegment?[] segments = [Segment(-1), Segment(-1)];
        schedule.Classify(index, 1, 1, segments, [], () => true);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            schedule.Classify(index, 2, 2, segments, [0, -1], () => true));
        Assert.True(schedule.Answer(0, 1, 1).Current);
        Assert.False(schedule.Answer(0, 2, 2).Current);
    }

}

