using System.Diagnostics;
using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Vegetation;
using EdwinCraft.Networking;
using EdwinCraft.Server;

namespace EdwinCraft.Tests;

/// <summary>Trunks that stop bodies on a server, the same on both sides.</summary>
public class SharedTrunksTests
{
    private static readonly TreeSpecies Oak = TreeSpecies.LoadAll().Single(s => s.Name == "oak");
    private static GeneratedPlant Tree(int x, int y = 10, float maturity = 1) => new(x, y, 5, Oak, 7, maturity);

    private static SharedTrunks Trunks(Func<int, int, int, bool> isGround, params GeneratedPlant[] plants) =>
        new(tile => SharedTrunks.CellsOf(plants.Where(p => VegetationTile.Of(p.X, p.Y - 1, p.Z) == tile)), isGround);

    [Fact]
    public void TrunksStopBodiesUntilTheTreeIsFelledOrLosesItsGround()
    {
        bool dug = false;
        var trunks = Trunks((x, _, _) => x != 20 || !dug, Tree(5), Tree(20));
        Assert.False(trunks.IsTrunkCell(5, 10, 5)); // Nobody near yet.
        trunks.Prepare(new Vector3(10, 10, 5));
        Assert.True(trunks.IsTrunkCell(5, 10, 5) && trunks.IsTrunkCell(5, 11, 5) && trunks.IsTrunkCell(20, 10, 5));
        Assert.False(trunks.IsTrunkCell(6, 10, 5));
        trunks.Fell(5, 10, 5);
        Assert.False(trunks.IsTrunkCell(5, 10, 5) || trunks.IsTrunkCell(5, 11, 5));
        dug = true;
        Assert.False(trunks.IsTrunkCell(20, 10, 5));
    }

    [Fact]
    public void PlantedTreesStopBodiesOnceTheyAreThickEnough()
    {
        var trunks = new SharedTrunks(_ => [], (_, _, _) => true, (x, y, z, roll) => new GeneratedPlant(x, y, z, Oak, roll, 0));
        trunks.Plant(5, 10, 5, 7);
        Assert.False(trunks.IsTrunkCell(5, 10, 5));
        trunks.Advance(Oak.GrowMinutes * 60);
        Assert.True(trunks.IsTrunkCell(5, 10, 5) && trunks.IsTrunkCell(5, 11, 5));
        trunks.Fell(5, 10, 5);
        Assert.False(trunks.IsTrunkCell(5, 10, 5));

        // Planted again where one was felled, by someone who joined long ago.
        trunks.Plant(5, 10, 5, 7);
        Assert.False(trunks.IsTrunkCell(5, 10, 5));
        trunks.SetAge(5, 10, 5, Oak.GrowMinutes * 60);
        Assert.True(trunks.IsTrunkCell(5, 10, 5));
    }

    [Fact]
    public void APlantedTreeHasTheTrunkTheForestDraws()
    {
        var species = TreeSpecies.LoadAll();
        var forest = new Forest(species, (_, _) => Biome.Forest, new LoadedGround()) { Shared = true };
        using var session = new EngineSession(new GameSettings { Seed = 1 });
        var trunks = new SharedTrunks(session.JobScheduler, new VegetationGenerator(session.TerrainGenerator, species), species, (_, _) => Biome.Forest, (_, _, _) => true);
        for (uint roll = 1; roll <= 5; roll++)
        {
            int x = 40 + (int)roll * 8; // The forest only knows trunks within two regions of the player.
            Assert.True(forest.Plant(x, 10, 5, roll * 9999));
            trunks.Plant(x, 10, 5, roll * 9999);
        }
        int solid = 0;
        for (int i = 0; i < 4; i++)
        {
            forest.Update(new Vector3(64, 12, 5), 80, 64, 700);
            trunks.Advance(700);
            for (int x = 40; x < 90; x++)
            for (int z = 0; z < 10; z++)
            for (int y = 8; y < 18; y++)
            {
                Assert.Equal(forest.IsTrunkCell(x, y, z), trunks.IsTrunkCell(x, y, z));
                if (trunks.IsTrunkCell(x, y, z)) solid++;
            }
        }
        Assert.True(solid > 20);
    }

    private sealed class LoadedGround : IForestTerrain
    {
        public ushort? BlockIfLoaded(int x, int y, int z) => y < 10 ? (ushort)1 : (ushort)0;
        public bool IsSoil(ushort block) => block == 1;
        public bool IsSolid(ushort block) => block == 1;
        public bool IsFluid(ushort block) => false;
    }

    [Fact]
    public void SaplingsAreNoObstacle() => Assert.Empty(SharedTrunks.CellsOf([Tree(5, maturity: 0.05f)]));

    [Fact]
    public void TilesNobodyIsNearAreDroppedAndComeBack()
    {
        var trunks = Trunks((_, _, _) => true, Tree(5));
        trunks.Prepare(new Vector3(5, 100, 5));
        Assert.True(trunks.IsTrunkCell(5, 10, 5));
        for (int i = 1; i <= SharedTrunks.MaxTiles; i++) trunks.Prepare(new Vector3(5, 100 + 256 * i, 5));
        Assert.False(trunks.IsTrunkCell(5, 10, 5));
        trunks.Prepare(new Vector3(5, 100, 5));
        Assert.True(trunks.IsTrunkCell(5, 10, 5));
    }

    [Fact]
    public void EveryBodyKeepsTheTilesAroundIt_HoweverManyThereAre()
    {
        var trunks = Trunks((_, _, _) => true, Tree(5));
        trunks.Bodies = SharedTrunks.MaxTiles;
        trunks.Prepare(new Vector3(5, 100, 5));
        for (int i = 1; i < trunks.Bodies; i++) trunks.Prepare(new Vector3(5, 100 + 256 * i, 5));
        Assert.True(trunks.IsTrunkCell(5, 10, 5));
    }

    [Fact]
    public void AForestThatHasNotGrownHasTheSameTrunks()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1 });
        var generator = new VegetationGenerator(session.TerrainGenerator, TreeSpecies.LoadAll());
        var plants = generator.Generate(new VegetationTile(1, 0, 0)).Where(p => p.Species.Layer == TreeLayer.Tree).ToList();
        Assert.True(plants.Count > 20);
        var forest = new Forest(TreeSpecies.LoadAll(), (_, _) => default, new AllGround(), tile => tile == new VegetationTile(1, 0, 0) ? plants : []);
        var some = plants[plants.Count / 2];
        forest.Update(new Vector3(some.X, some.Y, some.Z), 16, 16, 0);
        var trunks = new SharedTrunks(_ => SharedTrunks.CellsOf(plants), (_, _, _) => true);
        trunks.Prepare(new Vector3(some.X, some.Y, some.Z));
        int solid = 0;
        for (int x = some.X - 12; x <= some.X + 12; x++)
        for (int z = some.Z - 12; z <= some.Z + 12; z++)
        for (int y = some.Y - 10; y <= some.Y + 10; y++)
        {
            Assert.Equal(forest.IsTrunkCell(x, y, z), trunks.IsTrunkCell(x, y, z));
            if (trunks.IsTrunkCell(x, y, z)) solid++;
        }
        Assert.True(solid > 0);
    }

    private sealed class AllGround : IForestTerrain
    {
        public ushort? BlockIfLoaded(int x, int y, int z) => null;
        public bool IsSoil(ushort block) => true;
        public bool IsSolid(ushort block) => true;
        public bool IsFluid(ushort block) => false;
    }

    [Fact]
    public void ADedicatedServerStopsPlayersAtATrunkUntilItIsFelled()
    {
        using var server = new DedicatedServer(new ServerOptions { Port = 0, Bots = 1, Npcs = false }, _ => { });
        Assert.True(server.Start());
        using var session = new EngineSession(new GameSettings { Seed = 1, MapSize = GameSettings.LegacyMapSize });
        var generator = new VegetationGenerator(session.TerrainGenerator, TreeSpecies.LoadAll());
        var tree = generator.Generate(new VegetationTile(1, 0, 0)).First(p => p.Species.Layer == TreeLayer.Tree && p.Maturity > 0.9f && server.Terrain.IsSolidBlock(p.X, p.Y - 1, p.Z));
        var client = server.Bots[0].Network;
        var watch = Stopwatch.StartNew();
        double last = 0;
        void RunUntil(Func<bool> done)
        {
            double until = watch.Elapsed.TotalSeconds + 20;
            while (watch.Elapsed.TotalSeconds < until && !done())
            {
                double now = watch.Elapsed.TotalSeconds;
                server.Update(now - last);
                last = now;
                Thread.Sleep(2);
            }
        }
        RunUntil(() => client.State == ClientState.Playing);
        server.Replication.Players.Teleport(client.Welcome!.PlayerId, new Vector3(tree.X + 2.5f, tree.Y, tree.Z + 0.5f));
        bool Solid() => server.Terrain.IsSolid(tree.X, tree.Y, tree.Z);
        RunUntil(Solid);
        Assert.True(Solid());
        client.Send(new TreeEditsPacket(client.Welcome.ConnectionGeneration, [new TreeEvent(TreeEventKind.Cut, tree.X, tree.Y, tree.Z, 0)]));
        RunUntil(() => !Solid());
        Assert.False(Solid());
        server.Shutdown();
    }
}
