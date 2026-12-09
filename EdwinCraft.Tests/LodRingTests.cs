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
        var settings = new GameSettings { RenderDistance = 5, VerticalRenderDistance = 5, Lod1Distance = 5, MapSize = 1000 };
        using var session = new EngineSession(settings);
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics);
        var ring = new LodRingRequestor(player, session.ChunkProvider, settings);
        try
        {
            player.ForceChunkUpdate();
            ring.CurrentUpdate.Wait(TimeSpan.FromSeconds(10));
            int expected = LodRing.Calculate(new ChunkCoord(0, 0, 0, 0), 5, 5, 5, 3).Count;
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
        var settings = new GameSettings { RenderDistance = 8, VerticalRenderDistance = 8, Lod1Distance = 8, MapSize = 1000 };
        using var session = new EngineSession(settings);
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics);
        var ring = new LodRingRequestor(player, session.ChunkProvider, settings);
        try
        {
            player.ForceChunkUpdate();
            ring.CurrentUpdate.Wait(TimeSpan.FromSeconds(10));
            var before = LodRing.Calculate(new ChunkCoord(0, 0, 0, 0), 8, 8, 8, 4);

            // Fast travel: four LOD0 chunks forward in one step.
            player.SetPosition(new Vector3(64, 0, 0));
            ring.CurrentUpdate.Wait(TimeSpan.FromSeconds(10));
            var now = new ChunkCoord(4, 0, 0, 0);
            var after = LodRing.Calculate(now, 8, 8, 8, 4);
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
}
