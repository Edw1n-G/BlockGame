using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Selection;
using EdwinCraft.Input;
using EdwinCraft.Player;
using EdwinCraft.Terrain.Selection;

namespace EdwinCraft.Tests;

[Collection("StaticFacades")]
public class LodRingTests
{
    [Fact]
    public void ParentsAndChildrenUseFloorDivision()
    {
        Assert.Equal(new ChunkCoord(-1, -1, 0, 1), LodRing.ParentOf(new ChunkCoord(-1, -2, 1, 0)));
        Span<ChunkCoord> children = stackalloc ChunkCoord[8];
        LodRing.Children(new ChunkCoord(-1, 0, 2, 1), children);
        Assert.Contains(new ChunkCoord(-2, 0, 4, 0), children.ToArray());
        Assert.Contains(new ChunkCoord(-1, 1, 5, 0), children.ToArray());
        foreach (var child in children) Assert.Equal(new ChunkCoord(-1, 0, 2, 1), LodRing.ParentOf(child));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(7, -3, -12)]
    public void RingCoversTheLod0EdgeWithMeshableChunksAndSkipsTheInterior(int px, int py, int pz)
    {
        var player = new ChunkCoord(px, py, pz, 0);
        const int h0 = 12, v0 = 8, h1 = 12, v1 = 5;
        var ring = LodRing.Calculate(player, h0, v0, h1, v1);
        var lod0 = ChunkSelection.Calculate(player, h0, v0);
        Assert.All(ring, c => Assert.Equal(1, c.LodLevel));
        // Chunks around the player are LOD0-only.
        Assert.DoesNotContain(LodRing.ParentOf(player), ring);

        static IEnumerable<ChunkCoord> Neighbors(ChunkCoord c)
        {
            for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++)
                if (dx != 0 || dy != 0 || dz != 0) yield return new ChunkCoord(c.X + dx, c.Y + dy, c.Z + dz, c.LodLevel);
        }

        // Every LOD0 chunk that cannot mesh (missing neighbors at the selection edge) lies under a
        // LOD1 ring chunk that can mesh, so there is no gap at the edge (within the ring's vertical extent).
        int checkedEdges = 0;
        foreach (var c in lod0)
        {
            if (Neighbors(c).All(lod0.Contains)) continue;
            var parent = LodRing.ParentOf(c);
            if (Math.Abs(parent.Y - LodRing.ParentOf(player).Y) >= v1 - 1) continue;
            checkedEdges++;
            Assert.Contains(parent, ring);
            Assert.All(Neighbors(parent), n => Assert.Contains(n, ring));
        }
        Assert.True(checkedEdges > 0);
    }

    [Fact]
    public void RequestorLoadsTheRingOnlyWhenEnabledAndWhenTheLod1CellChanges()
    {
        var settings = new GameSettings { RenderDistance = 5, VerticalRenderDistance = 5, Lod1Distance = 5, LodLevels = 1, MapSize = 1000 };
        using var session = new EngineSession(settings);
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics);
        var ring = new LodRingRequestor(player, session.ChunkProvider, settings);
        try
        {
            player.ForceChunkUpdate();
            ring.CurrentUpdate.Wait(TimeSpan.FromSeconds(10));
            var rings = LodRingRequestor.RingsFor(settings, new ChunkCoord(0, 0, 0, 0));
            int expected = LodRing.Calculate(new ChunkCoord(0, 0, 0, 0), 5, 5, rings.Horizontal[1], rings.Vertical[1]).Count;
            Assert.Equal(expected, ring.ActiveCount);

            settings.Lod = false;
            player.ForceChunkUpdate();
            ring.CurrentUpdate.Wait(TimeSpan.FromSeconds(10));
            Assert.Equal(0, ring.ActiveCount);
        }
        finally { Assert.True(ring.Stop(TimeSpan.FromSeconds(5))); }
    }

    [Fact]
    public void Lod1ChunksTheLod0AreaMovesOverStayUntilTheirChildrenArriveOrThePlayerTurnsBack()
    {
        var settings = new GameSettings { RenderDistance = 8, VerticalRenderDistance = 8, Lod1Distance = 8, LodLevels = 1, MapSize = 1000 };
        using var session = new EngineSession(settings);
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics);
        var ring = new LodRingRequestor(player, session.ChunkProvider, settings);
        try
        {
            player.ForceChunkUpdate();
            ring.CurrentUpdate.Wait(TimeSpan.FromSeconds(10));
            var rings = LodRingRequestor.RingsFor(settings, new ChunkCoord(0, 0, 0, 0));
            int h1 = rings.Horizontal[1], v1 = rings.Vertical[1];
            var before = LodRing.Calculate(new ChunkCoord(0, 0, 0, 0), 8, 8, h1, v1);

            // Fast travel: four LOD0 chunks forward in one step.
            player.SetPosition(new Vector3(64, 0, 0));
            ring.CurrentUpdate.Wait(TimeSpan.FromSeconds(10));
            var now = new ChunkCoord(4, 0, 0, 0);
            var after = LodRing.Calculate(now, 8, 8, h1, v1);
            int covered = before.Count(c => !after.Contains(c) && LodRing.CoveredByLod0(c, now, 8, 8));
            Assert.True(covered > 0);
            Assert.Equal(covered, ring.RetiringCount);

            // No LOD0 meshes exist in this session, so nothing is released yet.
            ring.ReleaseCovered();
            Assert.Equal(covered, ring.RetiringCount);

            // Far away, the LOD0 area no longer covers them: they go.
            player.SetPosition(new Vector3(5000, 0, 0));
            ring.CurrentUpdate.Wait(TimeSpan.FromSeconds(10));
            ring.ReleaseCovered();
            Assert.Equal(0, ring.RetiringCount);
        }
        finally { Assert.True(ring.Stop(TimeSpan.FromSeconds(5))); }
    }

    [Fact]
    public void ChildrenResidentNeedsAllEightLod0Children()
    {
        var lod1 = new ChunkCoord(1, -1, 0, 1);
        Span<ChunkCoord> children = stackalloc ChunkCoord[8];
        LodRing.Children(lod1, children);
        var loaded = new Dictionary<ChunkCoord, int>();
        for (int i = 0; i < 7; i++) loaded[children[i]] = i;
        Assert.False(LodRing.ChildrenResident(lod1, loaded));
        loaded[children[7]] = 7;
        Assert.True(LodRing.ChildrenResident(lod1, loaded));
    }

    [Fact]
    public void ResidentChildMaskSetsOneBitPerPublishedChildInOctantOrder()
    {
        var lod1 = new ChunkCoord(1, -1, 0, 1);
        var loaded = new Dictionary<ChunkCoord, int>();
        Assert.Equal(0, LodRing.ResidentChildMask(lod1, loaded));
        // Octant bit = dx * 4 + dy * 2 + dz, the same order shader.vert derives from a face's block position.
        loaded[new ChunkCoord(3, -2, 0, 0)] = 0; // dx 1, dy 0, dz 0
        loaded[new ChunkCoord(2, -1, 1, 0)] = 0; // dx 0, dy 1, dz 1
        Assert.Equal((1 << 4) | (1 << 3), LodRing.ResidentChildMask(lod1, loaded));
        Span<ChunkCoord> children = stackalloc ChunkCoord[8];
        LodRing.Children(lod1, children);
        foreach (var child in children) loaded[child] = 0;
        Assert.Equal(0xFF, LodRing.ResidentChildMask(lod1, loaded));
    }

    [Theory]
    [InlineData(2, 0, 0, 0)]
    [InlineData(2, 13, -5, -22)]
    [InlineData(3, -9, 3, 40)]
    public void EachLevelCoversTheEdgeOfTheLevelBelowWithMeshableChunks(int level, int px, int py, int pz)
    {
        var player = new ChunkCoord(px, py, pz, 0);
        const int h = 10, v0 = 24;
        int innerV = level - 1 == 0 ? v0 : LodRing.VerticalRadius(v0, level - 1), v = LodRing.VerticalRadius(v0, level);
        var inner = level - 1 == 1 ? LodRing.Calculate(1, player, h, v0, h, innerV) : LodRing.Calculate(level - 1, player, h, LodRing.VerticalRadius(v0, level - 2), h, innerV);
        var ring = LodRing.Calculate(level, player, h, innerV, h, v);
        Assert.All(ring, c => Assert.Equal(level, c.LodLevel));
        Assert.DoesNotContain(LodRing.ParentOf(player, level), ring);

        static IEnumerable<ChunkCoord> Neighbors(ChunkCoord c)
        {
            for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++)
                if (dx != 0 || dy != 0 || dz != 0) yield return new ChunkCoord(c.X + dx, c.Y + dy, c.Z + dz, c.LodLevel);
        }

        // Every chunk at the inner ring's outer edge that cannot mesh lies under a ring chunk that can (within the
        // ring's vertical extent). Chunks at the inner ring's own hole cannot mesh either, but the level below covers them.
        int checkedEdges = 0;
        var innerCenter = LodRing.ParentOf(player, level - 1);
        foreach (var c in inner)
        {
            int dx = c.X - innerCenter.X, dz = c.Z - innerCenter.Z;
            if (dx * dx + dz * dz < (h - 3) * (h - 3)) continue;
            if (Neighbors(c).All(inner.Contains)) continue;
            var parent = LodRing.ParentOf(c, level);
            // Skip the ring's own outer shell (its top and bottom rims), where the ring ends anyway.
            var center = LodRing.ParentOf(player, level);
            double px2 = parent.X - center.X, py2 = parent.Y - center.Y, pz2 = parent.Z - center.Z;
            if ((px2 * px2 + pz2 * pz2) / ((h - 1.0) * (h - 1)) + py2 * py2 / ((v - 1.0) * (v - 1)) > 1) continue;
            checkedEdges++;
            Assert.Contains(parent, ring);
            Assert.All(Neighbors(parent), n => Assert.Contains(n, ring));
        }
        Assert.True(checkedEdges > 0);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(5, 11, -9)]
    public void NestedRingsNeverHaveAParentWhereTheLevelBelowLeftAHole(int px, int py, int pz)
    {
        // With the default distances, the old vertical rule ((v + 1) / 2 per level) put LOD2 parents over the LOD1 hole.
        var player = new ChunkCoord(px, py, pz, 0);
        int[] h = [20, 0, 0, 0], v = [15, 0, 0, 0];
        for (int level = 1; level <= 3; level++)
        {
            h[level] = Math.Max(20, LodRing.NestedRadius(h[level - 1]));
            v[level] = Math.Max(LodRing.VerticalRadius(15, level), LodRing.NestedRadius(v[level - 1]));
        }
        for (int level = 2; level <= 3; level++)
        {
            var inner = LodRing.Calculate(level - 1, player, h[level - 2], v[level - 2], h[level - 1], v[level - 1]);
            var ring = LodRing.Calculate(level, player, h[level - 1], v[level - 1], h[level], v[level]);
            Span<ChunkCoord> children = stackalloc ChunkCoord[8];
            foreach (var parent in ring)
            {
                LodRing.Children(parent, children);
                foreach (var child in children)
                {
                    if (inner.Contains(child)) continue;
                    // A child missing from the inner ring must lie outside it (past its edge), not in its hole.
                    Assert.False(LodRing.CoveredByInner(child, player, h[level - 2], v[level - 2]),
                        $"LOD{level} {parent} sits over the hole of LOD{level - 1} at {child}");
                }
            }
        }
    }

    [Fact]
    public void ChildrenOfAFarChunkAreOneLevelDown()
    {
        var lod3 = new ChunkCoord(-1, 2, 3, 3);
        Span<ChunkCoord> children = stackalloc ChunkCoord[8];
        LodRing.Children(lod3, children);
        foreach (var child in children)
        {
            Assert.Equal(2, child.LodLevel);
            Assert.Equal(lod3, LodRing.ParentOf(child, 3));
        }
        Assert.Equal(lod3, LodRing.ParentOf(new ChunkCoord(-8, 16, 31, 0), 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => LodRing.Children(new ChunkCoord(0, 0, 0, 0), new ChunkCoord[8]));
    }

    [Fact]
    public void RequestorLoadsEveryLevelAndTheFogEndsAtTheOuterLevel()
    {
        var settings = new GameSettings { RenderDistance = 5, VerticalRenderDistance = 5, Lod1Distance = 5, LodLevels = 3, MapSize = 1000 };
        using var session = new EngineSession(settings);
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics);
        var ring = new LodRingRequestor(player, session.ChunkProvider, settings);
        try
        {
            player.ForceChunkUpdate();
            ring.CurrentUpdate.Wait(TimeSpan.FromSeconds(10));
            var origin = new ChunkCoord(0, 0, 0, 0);
            var rings = LodRingRequestor.RingsFor(settings, origin);
            Assert.Equal(3, rings.Levels);
            int expected = 0;
            for (int level = 1; level <= 3; level++)
            {
                // Every ring reaches far enough past the one inside it to stay nested.
                Assert.True(rings.Vertical[level] >= LodRing.NestedRadius(rings.Vertical[level - 1]));
                Assert.True(rings.Horizontal[level] >= LodRing.NestedRadius(rings.Horizontal[level - 1]));
                expected += LodRing.Calculate(level, origin, rings.Horizontal[level - 1], rings.Vertical[level - 1],
                    rings.Horizontal[level], rings.Vertical[level]).Count;
            }
            Assert.Equal(expected, ring.ActiveCount);
            // LOD3 chunks are 128 blocks: the fog ends at the outer LOD3 ring, minus half a chunk.
            Assert.Equal((rings.Horizontal[3] - 0.5f) * 128, LodRingRequestor.OuterEdgeBlocks(settings));
            settings.LodLevels = 1;
            Assert.Equal((rings.Horizontal[1] - 0.5f) * 32, LodRingRequestor.OuterEdgeBlocks(settings));
        }
        finally { Assert.True(ring.Stop(TimeSpan.FromSeconds(5))); }
    }
}
