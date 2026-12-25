using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Input;
using EdwinCraft.Player;
using Silk.NET.Maths;

namespace EdwinCraft.Tests;

/// <summary>Engines in one process share neither blocks nor settings, whichever thread or test uses them.</summary>
public class SideBySideEngineTests
{
    private static EngineSession NewSession(int seed)
    {
        var session = new EngineSession(new GameSettings { Seed = seed });
        var origin = new ChunkCoord(0, 0, 0, 0);
        session.ChunkProvider.Chunkdata[origin] = new ChunkData(origin);
        return session;
    }

    [Fact]
    public void BlocksAndRaysStayInTheirOwnWorld()
    {
        using var a = NewSession(1);
        using var b = NewSession(2);
        ushort stone = a.BlockRegistry.GetBlockId("core:stone");
        a.World.SetBlock(2, 2, 2, stone);

        var start = new Vector3D<float>(2.5f, 10.5f, 2.5f);
        var down = new Vector3D<float>(0, -1, 0);
        Assert.Equal((stone, true), (a.World.GetBlockAt(2, 2, 2), a.Physics.CastRay(start, down, 10).Hit));
        Assert.Equal((0, false), (b.World.GetBlockAt(2, 2, 2), b.Physics.CastRay(start, down, 10).Hit));
    }

    [Fact]
    public void APlayerSeesAndBreaksOnlyBlocksOfTheirWorld()
    {
        using var a = NewSession(1);
        using var b = NewSession(2);
        ushort stone = a.BlockRegistry.GetBlockId("core:stone");
        a.World.SetBlock(2, 2, 2, stone);
        b.World.SetBlock(2, 2, 2, stone);
        var eyes = new System.Numerics.Vector3(2.5f, 5.5f, 2.5f);
        using var player = new PlayerCharacter(eyes, new InputManager(), a.World, a.Physics, a.Rules);
        player.Camera.Rotate(0, 89);

        Assert.True(player.AimRay().Hit);
        a.Rules.Break(2, 2, 2);
        Assert.False(player.AimRay().Hit);
        Assert.Equal(stone, b.World.GetBlockAt(2, 2, 2));
    }

    [Fact]
    public async Task ManyEnginesAtOnceKeepTheirSettings()
    {
        int[] seeds = await Task.WhenAll(Enumerable.Range(1, 8).Select(seed => Task.Run(async () =>
        {
            using var session = NewSession(seed);
            await Task.Yield();
            return session.Context.TerrainGenerator is not null ? session.Settings.Seed : 0;
        }, TestContext.Current.CancellationToken)));
        Assert.Equal(Enumerable.Range(1, 8), seeds);
    }
}
