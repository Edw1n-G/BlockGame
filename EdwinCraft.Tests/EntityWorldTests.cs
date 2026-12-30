using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Entities;
using System.Numerics;

namespace EdwinCraft.Tests;

public class EntityWorldTests
{
    private static readonly CharacterModel Model = CharacterModel.Parse(
        """{ "parts": [ { "name": "body", "shapes": [ { "type": "box", "from": [-0.2, 0, -0.2], "to": [0.2, 1.6, 0.2] } ] } ] }""", "walker");

    private static Npc NewNpc(Vector3 feet) => new(Model, feet, (_, y, _) => y < 0, (_, _, _) => false, new Random(3));

    [Fact]
    public void EntitiesGetUniqueIdsThatAreNotReused()
    {
        var world = new EntityWorld();
        var a = world.Add(NewNpc(Vector3.Zero));
        var b = world.Add(NewNpc(Vector3.One));
        Assert.Equal(1, a.Id);
        Assert.Equal(2, b.Id);
        world.Remove(a);
        Assert.Equal(3, world.Add(NewNpc(Vector3.Zero)).Id);
        Assert.Throws<InvalidOperationException>(() => world.Add(b));
    }

    [Fact]
    public void TickMovesEveryEntityAndSnapshotsInterpolate()
    {
        var world = new EntityWorld();
        var falling = world.Add(NewNpc(new Vector3(0.5f, 5, 0.5f)));
        world.Tick(1 / 60f);
        Assert.True(falling.Body.Position.Y < 5);
        var snapshots = new List<EntitySnapshot>();
        world.Snapshot(snapshots, 0.5f);
        var snapshot = Assert.Single(snapshots);
        Assert.Equal(falling.Id, snapshot.Id);
        Assert.Equal("walker", snapshot.Kind);
        Assert.Equal(Vector3.Lerp(falling.PreviousPosition, falling.Body.Position, 0.5f), snapshot.Feet);
    }

    [Fact]
    public void PopulationSpawnsIntoAndRemovesFromTheEntityWorld()
    {
        var entities = new EntityWorld();
        bool Ground(int x, int y, int z) => y < 10;
        var population = new NpcPopulation([Model], Ground, (_, _, _) => false, Ground, new Random(1), entities) { MaxCount = 2 };
        for (int i = 0; i < 100; i++) population.Update(0.05f, new Vector3(0, 10, 0));
        Assert.Equal(2, entities.Count);
        population.Update(0.05f, new Vector3(5000, 10, 0));
        Assert.All(entities.All, e => Assert.True(e.Body.Position.X > 4000));
        population.Clear();
        Assert.Equal(0, entities.Count);
    }

    [Fact]
    public void PlacesAroundManyPlayersAreNotAllSearchedInTheSameTick()
    {
        var asked = new List<Vector3>();
        var population = new NpcPopulation([Model], (_, _, _) => false, (_, _, _) => false, (_, _, _) => false, new Random(1),
            housesNear: (place, _) => { asked.Add(place); return []; });
        var players = Enumerable.Range(0, 30).Select(i => new Vector3(i * 500, 10, 0)).ToArray();
        int most = 0;
        for (int i = 0; i < 30; i++)
        {
            int before = asked.Count;
            population.Update(1 / 60f, players);
            most = Math.Max(most, asked.Count - before);
        }
        Assert.Equal(players, asked);
        Assert.Equal(1, most);
    }
}
