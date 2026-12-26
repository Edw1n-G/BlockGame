using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Lod;
using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Graphics.Chunks;

namespace EdwinCraft.Tests;

[Collection("ProcessWide")]
public class LodTreeTests
{
    private static GameSettings Small() => new()
        { RenderDistance = 5, VerticalRenderDistance = 5, Lod1Distance = 4, ViewDistance = 512, MapSize = 1000, WrapWorld = false };

    [Fact]
    public void ParentsAndChildrenUseFloorDivision()
    {
        Assert.Equal(new ChunkCoord(-1, -1, 0, 1), LodTree.ParentOf(new ChunkCoord(-1, -2, 1, 0), 1));
        Assert.Equal(new ChunkCoord(-1, 2, 3, 3), LodTree.ParentOf(new ChunkCoord(-8, 16, 31, 0), 3));
        var parent = new ChunkCoord(-1, 0, 2, 3);
        Span<ChunkCoord> children = stackalloc ChunkCoord[8];
        LodTree.Children(parent, children);
        Assert.Contains(new ChunkCoord(-2, 0, 4, 2), children.ToArray());
        Assert.Contains(new ChunkCoord(-1, 1, 5, 2), children.ToArray());
        foreach (var child in children) Assert.Equal(parent, LodTree.ParentOf(child, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => LodTree.Children(new ChunkCoord(0, 0, 0, 0), new ChunkCoord[8]));
    }

    [Fact]
    public void ResidentChildMaskSetsOneBitPerPublishedChildInOctantOrder()
    {
        var lod1 = new ChunkCoord(1, -1, 0, 1);
        var loaded = new Dictionary<ChunkCoord, int>();
        Assert.Equal(0, LodTree.ResidentChildMask(lod1, loaded));
        // Octant bit = dx * 4 + dy * 2 + dz, the same order shader.vert derives from a face's block position.
        loaded[new ChunkCoord(3, -2, 0, 0)] = 0; // dx 1, dy 0, dz 0
        loaded[new ChunkCoord(2, -1, 1, 0)] = 0; // dx 0, dy 1, dz 1
        Assert.Equal((1 << 4) | (1 << 3), LodTree.ResidentChildMask(lod1, loaded));
        Span<ChunkCoord> children = stackalloc ChunkCoord[8];
        LodTree.Children(lod1, children);
        foreach (var child in children) loaded[child] = 0;
        Assert.Equal(0xFF, LodTree.ResidentChildMask(lod1, loaded));
    }

    [Fact]
    public void DefaultsReachEightKilometersWithTheSameErrorOnEveryLevel()
    {
        var tree = new LodTree(new GameSettings());
        Assert.Equal(8192, tree.ViewDistance);
        Assert.Equal(6, tree.Top);
        for (int level = 2; level <= tree.Top; level++)
            Assert.Equal(20 * 16 << (level - 1), tree.RefineDistances[level]);
        // The level above the last refine distance reaches the view distance, so no level stretches past its error.
        Assert.True(tree.RefineDistances[tree.Top] >= tree.ViewDistance);
    }

    [Fact]
    public void TheCoarsestLevelFollowsFromViewDistanceAndDetail()
    {
        Assert.Equal(0, new LodTree(new GameSettings { Lod = false }).Top);
        Assert.Equal(0, new LodTree(new GameSettings { Lod = false }).ViewDistance);
        Assert.True(new LodTree(new GameSettings { ViewDistance = 1024 }).Top < 6);
        var coarse = new LodTree(new GameSettings { Lod1Distance = 4 });
        Assert.Equal(GameSettings.MaxLodLevels, coarse.Top);
        Assert.Equal(8192, coarse.ViewDistance);
    }

    [Fact]
    public void LevelTwoNeverGivesWayInsideTheLod0Area()
    {
        // Level 1 must be resident everywhere below LOD0, also when LOD0 reaches farther than the detail setting.
        var tree = new LodTree(new GameSettings { RenderDistance = 40, VerticalRenderDistance = 10, Lod1Distance = 4 });
        Assert.True(tree.RefineDistances[2] >= 41 * 16);
        for (int level = 3; level <= tree.Top; level++) Assert.True(tree.RefineDistances[level] >= tree.RefineDistances[level - 1]);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1234.5f, -77, -4321)]
    public void RequestsWalkDownFromTheRootsUntilEveryPointHasItsLevel(float x, float y, float z)
    {
        var camera = new Vector3(x, y, z);
        var tree = new LodTree(Small());
        var resident = new HashSet<ChunkCoord>();
        var requests = new List<LodRequest>();
        tree.CollectRequests(camera, c => resident.Contains(c) ? true : null, requests);
        Assert.All(requests, r => Assert.True(!r.Children && r.Node.LodLevel == tree.Top));
        for (int rounds = 0; requests.Count > 0; rounds++)
        {
            Assert.True(rounds <= tree.Top, "One round per level loads everything.");
            foreach (var request in requests)
            {
                if (!request.Children) { Assert.True(resident.Add(request.Node)); continue; }
                Assert.Contains(request.Node, resident);
                var children = new ChunkCoord[8];
                LodTree.Children(request.Node, children);
                resident.UnionWith(children);
            }
            requests.Clear();
            tree.CollectRequests(camera, c => resident.Contains(c) ? true : null, requests);
        }
        // Everything the walk loads has a cell of its own in the node array, or the GPU could not find it.
        Assert.Equal(resident.Count, resident.Select(tree.Grid.IndexOf).Distinct().Count());
        var random = new Random(1);
        for (int i = 0; i < 2000; i++)
        {
            var point = camera + new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * 900;
            if (Vector3.Distance(point, camera) >= tree.ViewDistance) continue;
            var chunk = ChunkData.WorldToChunkCoord((int)MathF.Floor(point.X), (int)MathF.Floor(point.Y), (int)MathF.Floor(point.Z));
            int finest = Enumerable.Range(1, tree.Top).First(level => resident.Contains(LodTree.ParentOf(chunk, level)));
            // Coarser than necessary only where its parent was near enough: the finest node's own level is right.
            Assert.True(finest == 1 || LodTree.Distance(LodTree.ParentOf(chunk, finest), camera) >= tree.RefineDistances[finest]);
        }
    }

    [Fact]
    public void UniformNodesAreNotRefinedAndNearNodesComeFirst()
    {
        var tree = new LodTree(Small());
        var requests = new List<LodRequest>();
        tree.CollectRequests(Vector3.Zero, c => c.LodLevel == tree.Top ? false : null, requests);
        Assert.Empty(requests);
        tree.CollectRequests(Vector3.Zero, c => c.LodLevel == tree.Top ? true : null, requests);
        var byPriority = requests.OrderByDescending(r => r.Priority).Select(r => LodTree.Distance(r.Node, Vector3.Zero)).ToArray();
        Assert.Equal(byPriority.Order(), byPriority);
    }

    [Fact]
    public void GpuRequestsDecodeToTheNodeTheShaderPacked()
    {
        // keyXZ and keyYL as packXZ and packYL in lod.comp write them.
        var request = new LodCuller.Request { KeyXZ = 0xFFFFu | (7u << 16), KeyYL = 0xFFFEu | (5u << 16) | LodCuller.ChildrenBit, Priority = 3 };
        Assert.Equal(new LodRequest(new ChunkCoord(-1, -2, 7, 5), true, 3), LodCuller.Unpack(request));
    }

    [Fact]
    public async Task StreamerLoadsWhatIsRequestedAndUnloadsWhatTheCameraLeaves()
    {
        var settings = Small();
        using var session = new EngineSession(new EngineContext(NullChunkGpuMeshFactory.Instance, settings, startJobScheduler: true, workerCores: 4));
        var provider = session.ChunkProvider;
        var streamer = new LodStreamer(provider, settings);
        var requests = new List<LodRequest>();

        async Task Settle(Vector3 camera)
        {
            Assert.True(await TestHelpers.WaitUntil(() =>
            {
                Assert.True(streamer.PendingCount <= LodStreamer.MaxPending + 8);
                requests.Clear();
                streamer.Tree.CollectRequests(camera, c => provider.LoadedChunks.TryGetValue(c, out var mesh) ? !mesh.SourceChunkData!.IsUniform : null, requests);
                streamer.Update(camera, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(requests));
                provider.RequestMeshes();
                while (provider.FarUploadQueue.TryDequeue(out var mesh)) { mesh.UploadToGpu(); provider.AcceptUpload(mesh); }
                return requests.Count == 0 && streamer.Settled;
            }));
        }

        await Settle(Vector3.Zero);
        Assert.Equal(streamer.NodeCount, provider.LoadedChunks.Count);
        Assert.Contains(provider.LoadedChunks.Keys, c => c.LodLevel == 1);
        // The CPU copies of far meshes are gone once they are on the GPU.
        Assert.All(provider.Chunkdata.Values, d => Assert.True(d.MeshSourceReleased && d.SmoothTriangles.Count == 0 && d.BorderAir is null));

        // Far away nothing of the old surroundings stays.
        var away = new Vector3(6000, 0, 0);
        await Settle(away);
        Assert.Equal(streamer.NodeCount, provider.LoadedChunks.Count);
        Assert.All(provider.LoadedChunks.Keys, c => Assert.True(LodTree.Distance(c, away) < 2000));

        settings.Lod = false;
        streamer.Update(away, []);
        Assert.Equal(0, streamer.NodeCount);
        Assert.Empty(provider.LoadedChunks);
        Assert.True(session.Context.JobScheduler.Stop());
    }

    [Fact]
    public void RequestsForUnknownParentsAreIgnored()
    {
        var settings = Small();
        using var session = new EngineSession(settings);
        var streamer = new LodStreamer(session.ChunkProvider, settings);
        streamer.Update(Vector3.Zero, [new(new ChunkCoord(0, 0, 0, 2), true, 1), new(new ChunkCoord(500, 0, 0, (byte)streamer.Tree.Top), false, 1)]);
        Assert.Equal(0, streamer.NodeCount);
        Assert.True(streamer.Settled);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(3, -2, -5)]
    [InlineData(-7, 1, 9)]
    public void FarBlockyChunksMeshFromTheirOwnBorderLikeFromTheirNeighbors(int x, int y, int z)
    {
        using var session = new EngineSession(new GameSettings { MapSize = 1000, WrapWorld = false });
        int faces = 0;
        for (int dy = -2; dy <= 2; dy++)
        {
            var coord = new ChunkCoord(x, y + dy, z, 1);
            var alone = session.TerrainGenerator.GenerateChunk(coord);
            Assert.True(alone.MeshesAlone);
            // Skirts aside (they only come with the octree path, see CoarseLodMesherTests).
            var own = new CoarseLodMesher(coord, alone, session.ChunkProvider, session.BlockRegistry, null, skirts: false);

            // The same chunks without the stored border, so the mesher reads its neighbors.
            session.ChunkProvider.Chunkdata.Clear();
            for (int i = -1; i <= 1; i++) for (int j = -1; j <= 1; j++) for (int k = -1; k <= 1; k++)
            {
                var at = new ChunkCoord(coord.X + i, coord.Y + j, coord.Z + k, 1);
                var source = session.TerrainGenerator.GenerateChunk(at);
                var blocks = new ushort[ChunkData.BlockCount];
                for (int bx = 0; bx < 16; bx++) for (int by = 0; by < 16; by++) for (int bz = 0; bz < 16; bz++)
                    blocks[ChunkData.ToIndex(bx, by, bz)] = source.GetBlock(bx, by, bz);
                session.ChunkProvider.Chunkdata[at] = new ChunkData(at, blocks);
            }
            var neighbors = new CoarseLodMesher(coord, session.ChunkProvider.Chunkdata[coord], session.ChunkProvider, session.BlockRegistry);
            Assert.Equal(neighbors.FaceCount, own.FaceCount);
            Assert.Equal(neighbors.CpuFaces.ToArray(), own.CpuFaces.ToArray());
            faces += (int)own.FaceCount;
            own.Dispose(); neighbors.Dispose();
        }
        Assert.True(faces > 0);
    }

    [Fact]
    public void UniformNodesHaveNoSurfaceInAnyFinerLevel()
    {
        using var session = new EngineSession(new GameSettings { MapSize = 1000, WrapWorld = false });
        var generator = session.TerrainGenerator;
        int uniform = 0;
        Span<ChunkCoord> children = stackalloc ChunkCoord[8];
        for (int y = -3; y <= 3; y++) for (int x = -2; x <= 2; x++)
        {
            var node = new ChunkCoord(x, y, 1, 4);
            var chunk = generator.GenerateSmoothChunk(node);
            if (!chunk.IsUniform) continue;
            uniform++;
            Assert.True(chunk.SmoothTriangles.Count == 0);
            LodTree.Children(node, children);
            foreach (var child in children) Assert.True(generator.GenerateSmoothChunk(child).SmoothTriangles.Count == 0);
        }
        Assert.True(uniform > 0);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(63, 63)]
    [InlineData(100, 96)]
    [InlineData(113, 128)]
    [InlineData(5000, 1024)]
    public void MapSizesSnapToWhatTheCoarseLevelsCanTile(int wanted, int size) => Assert.Equal(size, GameSettings.TileableMapSize(wanted));

    [Fact]
    public void ViewDistanceIsKeptInTheUserSettingsAndOldFilesGetTheDefault()
    {
        var settings = new GameSettings();
        settings.SetViewDistance(3000);
        var target = new GameSettings();
        UserSettings.From(settings).ApplyTo(target);
        Assert.Equal(3000, target.ViewDistance);
        Assert.Equal(3000, settings.Clone().ViewDistance);
        settings.SetViewDistance(99999);
        Assert.Equal(GameSettings.MaxViewDistance, settings.ViewDistance);
    }
}
