using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Lod;
using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.Chunks;

namespace EdwinCraft.Tests;

public class LodGridTests
{
    [Fact]
    public void EveryLoadedChunkAroundThePlayerHasItsOwnCell()
    {
        var grid = new LodGrid([6, 5, 4], [3, 4, 4]);
        foreach (var center in new[] { (0, 0, 0), (-1000, 7, 333), (4097, -90, -5) })
        {
            var seen = new HashSet<int>();
            for (int level = 0; level < 3; level++)
            {
                int h = new[] { 6, 5, 4 }[level] + LodGrid.Margin, v = new[] { 3, 4, 4 }[level] + LodGrid.Margin;
                for (int x = -h; x <= h; x++) for (int y = -v; y <= v; y++) for (int z = -h; z <= h; z++)
                {
                    int index = grid.IndexOf(new(center.Item1 + x, center.Item2 + y, center.Item3 + z, (byte)level));
                    Assert.InRange(index, 0, grid.Count - 1);
                    Assert.True(seen.Add(index));
                }
            }
            Assert.Equal(grid.Count, seen.Count);
        }
        Assert.Equal(-1, grid.IndexOf(new(0, 0, 0, 3)));
    }

    [Theory]
    [InlineData(49, 0, 49)]      // no wrapping
    [InlineData(49, 1000, 50)]   // smallest divisor that is wide enough
    [InlineData(49, 125, 125)]   // only the period itself
    [InlineData(300, 200, 200)]  // everything loaded: no chunk exists twice
    public void WidthRepeatsWholeTimesPerPeriod(int needed, int period, int expected) =>
        Assert.Equal(expected, LodGrid.Width(needed, period));

    [Fact]
    public void NearerChunkHoldsAContestedCellAndTheOtherWaits()
    {
        var grid = new LodGrid([2], [2]);
        int size = grid.Levels[0].SizeX;
        var slots = new LodNodeSlots(grid);
        ChunkCoord old = new(0, 0, 0, 0), fresh = new(size, 0, 0, 0);
        Assert.True(slots.Publish(old, old, out int index));
        Assert.True(slots.Publish(fresh, fresh, out int same));
        Assert.Equal(index, same);
        Assert.Equal(fresh, slots.Holder(index));
        Assert.False(slots.Publish(old, fresh, out _));
        Assert.Equal(1, slots.Waiting);
        // Its unload must not clear the new holder's entry.
        Assert.False(slots.Remove(old, out _));
        Assert.Equal(0, slots.Waiting);

        Assert.False(slots.Publish(old, fresh, out _));
        Assert.True(slots.Remove(fresh, out _));
        var waiting = new List<ChunkCoord>();
        slots.TakeWaiting(waiting);
        Assert.Equal([old], waiting);
        Assert.True(slots.Publish(old, fresh, out _));
    }

    [Fact]
    public void ChunksShareAListWithoutGapsAndCellsPointIntoIt()
    {
        var grid = new LodGrid([4, 4], [4, 4]);
        var slots = new LodNodeSlots(grid);
        ChunkCoord a = new(1, 2, 3, 0), b = new(-1, 0, 2, 1), c = new(0, 0, 0, 0);
        Assert.True(slots.Publish(a, c, out int first) && slots.Publish(b, c, out int second) && (first, second) == (0, 1));
        Assert.True(slots.Publish(a, c, out int again) && again == first);
        Assert.Equal(2, slots.End);
        Assert.Equal(2u, slots.Cells[grid.IndexOf(b)]);
        Assert.Equal(2, slots.Cells.ToArray().Count(cell => cell != 0));

        Assert.True(slots.Remove(a, out int gone) && gone == first);
        Assert.Equal(0u, slots.Cells[grid.IndexOf(a)]);
        // Its entry rests until its owner says that nobody asks for it any more.
        Assert.True(slots.Publish(c, c, out int third) && third == 2);
        slots.Free(first);
        Assert.True(slots.Publish(a, c, out int reused) && reused == first);
        Assert.Equal(a, slots.Holder(reused));
    }

    [Fact]
    public void ResidentChangesReportEachCoordinateOnceAfterTheFirstFullList()
    {
        using var session = new EngineSession();
        var provider = session.Context.ChunkProvider;
        ChunkCoord a = new(0, 0, 0, 0), b = new(1, 0, 0, 0);
        var changes = new List<ChunkCoord>();
        Publish(a);
        provider.TakeResidentChanges(changes);
        Assert.Equal([a], changes);
        changes.Clear();
        provider.TakeResidentChanges(changes);
        Assert.Empty(changes);
        Publish(b); Publish(b);
        provider.UnloadChunk(a);
        provider.TakeResidentChanges(changes);
        Assert.Equal(new HashSet<ChunkCoord> { a, b }, changes.ToHashSet());
        Assert.Equal(2, changes.Count);

        void Publish(ChunkCoord coord)
        {
            var data = provider.Chunkdata.GetOrAdd(coord, c => new ChunkData(c));
            var mesh = TestHelpers.CreateMesher(session, 0, coord, data);
            mesh.SourceMeshRevision = data.MeshRevision;
            mesh.UploadToGpu();
            Assert.True(provider.AcceptUpload(mesh));
        }
    }

    [Fact]
    public void NodePacksNegativeCoordinatesLevelAndGroups()
    {
        var node = LodCuller.NodeFor(new(-2, -3, 4, 2), 7, 1, MeshFormat.FarFaces, new FaceGroups([0, 1, 2, 3, 4, 5, 24576]));
        Assert.Equal(0x0004FFFEu, node.KeyXZ);
        Assert.Equal(0x8002FFFDu | LodCuller.GroupedBit | LodCuller.FarFacesBit, node.KeyYL);
        Assert.Equal((0x00020001u, 0x00040003u, 0x60000005u), (node.Starts12, node.Starts34, node.Starts56));
        Assert.Equal((7u, 1u), (node.RunStart, node.RunCount));
    }

    [Fact]
    public void FreedRangesAreReusedByLength()
    {
        var ranges = new RangeAllocator();
        int one = ranges.Allocate(1), three = ranges.Allocate(3);
        ranges.Free(three, 3);
        Assert.Equal(4, ranges.Allocate(1));
        Assert.Equal(three, ranges.Allocate(3));
        ranges.Free(one, 1);
        Assert.Equal(one, ranges.Allocate(1));
        Assert.Equal(5, ranges.End);
    }

    [Fact]
    public void RelativePlanesKeepTheirDistances()
    {
        var frustum = new Frustum
        {
            NearFace = new(System.Numerics.Vector3.UnitZ, 3), LeftFace = new(System.Numerics.Vector3.UnitX, -1), RightFace = new(-System.Numerics.Vector3.UnitX, 9),
            FarFace = new(-System.Numerics.Vector3.UnitZ, 100), BottomFace = new(System.Numerics.Vector3.UnitY, 2), TopFace = new(-System.Numerics.Vector3.UnitY, 7)
        };
        var camera = new System.Numerics.Vector3(4, 5, 6);
        var point = new System.Numerics.Vector3(1, -2, 3);
        Span<System.Numerics.Vector4> planes = stackalloc System.Numerics.Vector4[6];
        frustum.RelativeTo(camera, planes);
        Plane[] faces = [frustum.NearFace, frustum.LeftFace, frustum.RightFace, frustum.FarFace, frustum.BottomFace, frustum.TopFace];
        for (int i = 0; i < 6; i++)
        {
            var normal = new System.Numerics.Vector3(planes[i].X, planes[i].Y, planes[i].Z);
            Assert.Equal(faces[i].GetDistanceToPoint(point), System.Numerics.Vector3.Dot(normal, point - camera) + planes[i].W, 4);
        }
    }
}
