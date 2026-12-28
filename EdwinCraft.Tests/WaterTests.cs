using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Generation;
using Silk.NET.Maths;

namespace EdwinCraft.Tests;

public class WaterTests
{
    [Fact]
    public void AirBelowSeaLevelBecomesWaterAndNothingElseChanges()
    {
        // Without houses: their wells hold water above the sea.
        using var wet = new EngineSession(new GameSettings { Seed = 1, Worldtype = TestHelpers.SeaWorld, Caves = false, Structures = false });
        using var dry = new EngineSession(new GameSettings { Seed = 1, Worldtype = TestHelpers.SeaWorld, Water = false, Caves = false, Structures = false });
        var registry = wet.BlockRegistry;
        ushort water = registry.GetBlockId("core:water"), dirt = registry.GetBlockId("core:dirt"), grass = registry.GetBlockId("core:grass");
        int waterBlocks = 0;
        for (int cx = -6; cx <= 6; cx++) for (int cy = -3; cy <= 1; cy++) for (int cz = -6; cz <= 6; cz++)
        {
            var coord = new ChunkCoord(cx, cy, cz, 0);
            var a = wet.TerrainGenerator.GenerateChunk(coord);
            var b = dry.TerrainGenerator.GenerateChunk(coord);
            for (int x = 0; x < 16; x++) for (int y = 0; y < 16; y++) for (int z = 0; z < 16; z++)
            {
                int worldY = cy * 16 + y;
                ushort wetBlock = a.GetBlock(x, y, z), dryBlock = b.GetBlock(x, y, z);
                if (wetBlock == water)
                {
                    waterBlocks++;
                    Assert.True(worldY < TerrainGenerator.SeaLevel);
                    Assert.True(dryBlock == 0 || registry.GetBlockName(dryBlock)!.StartsWith("core:tree"));
                }
                else if (dryBlock == grass && wetBlock == dirt)
                    Assert.True(worldY < TerrainGenerator.SeaLevel - 1); // Sea floor.
                else if (dryBlock == 0)
                    Assert.True(worldY >= TerrainGenerator.SeaLevel || wetBlock != 0);
            }
        }
        Assert.True(waterBlocks > 1000, $"Expected a sea in the sample, found {waterBlocks} water blocks.");
    }

    [Fact]
    public void RaysAndWalkingPassThroughWaterAndSwimmingRises()
    {
        using var session = new EngineSession(new GameSettings());
        var registry = session.BlockRegistry;
        ushort water = registry.GetBlockId("core:water");
        var pool = new ushort[ChunkData.BlockCount];
        for (int x = 0; x < 16; x++) for (int z = 0; z < 16; z++)
        {
            pool[ChunkData.ToIndex(x, 0, z)] = registry.GetBlockId("core:stone");
            for (int y = 1; y < 8; y++) pool[ChunkData.ToIndex(x, y, z)] = water;
        }
        var coord = new ChunkCoord(0, 0, 0, 0);
        session.ChunkProvider.Chunkdata[coord] = new ChunkData(coord, pool);

        var hit = session.Physics.CastRay(new Vector3D<float>(8.5f, 9.5f, 8.5f), new Vector3D<float>(0, -1, 0), 12);
        Assert.True(hit.Hit);
        Assert.Equal(0, hit.HitPosition.Y);
        Assert.False(session.World.IsSolidForMovement(8, 4, 8));
        Assert.True(session.World.IsFluid(8, 4, 8));

        var body = new PlayerBody(new Vector3(8.5f, 6, 8.5f), session.World.IsSolidForMovement, session.World.IsFluid);
        body.Step(0.05f, default, jump: false);
        Assert.True(body.VerticalVelocity >= -PlayerBody.SinkSpeed);
        for (int i = 0; i < 240; i++) body.Step(1f / 60, default, jump: false);
        Assert.Equal(1, body.Position.Y, 3); // Sank to the pool floor.
        for (int i = 0; i < 60; i++) body.Step(1f / 60, default, jump: true);
        Assert.True(body.Position.Y > 4, $"y={body.Position.Y}");
    }
}
