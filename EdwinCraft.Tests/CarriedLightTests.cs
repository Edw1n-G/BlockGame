using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Input;
using EdwinCraft.Player;
using EdwinCraft.Systems;

namespace EdwinCraft.Tests;

public class CarriedLightTests
{
    [Fact]
    public void TheLightComesAndGoesInAMomentAndStopsAtItsTarget()
    {
        float light = 0;
        light = CarriedLight.Fade(light, 0.9f, 0.1f);
        Assert.InRange(light, 0.1f, 0.6f);
        for (int i = 0; i < 10; i++) light = CarriedLight.Fade(light, 0.9f, 0.1f);
        Assert.Equal(0.9f, light);
        light = CarriedLight.Fade(light, 0, 0.1f);
        Assert.InRange(light, 0.1f, 0.8f);
        Assert.Equal(0, CarriedLight.Fade(light, 0, 1));
    }

    [Fact]
    public void TheNearestBurningLightsOfOthersAreShown()
    {
        Vector4 Light(float x, float strength = 1) => new(x, 0, 0, strength);
        Assert.Equal([Light(10), Light(20), Light(30)],
            CarriedLight.Nearest([Light(50), Light(10), Light(30), Light(5, 0), Light(20)], l => l, Vector3.Zero));
        Assert.Equal(1 - 6 / EdwinCraft.Graphics.CarriedLights.Reach, EdwinCraft.Graphics.CarriedLights.LevelAt(Light(6), Vector3.Zero), 4);
        string shader = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader", "carried_light.glsl"));
        Assert.Contains($"CARRIED_LIGHTS = {EdwinCraft.Graphics.CarriedLights.Max};", shader);
        Assert.Contains($"LIGHT_WAYS_SIZE = {EdwinCraft.Core.Terrain.LightWays.Size}.0, LIGHT_WAYS_CUBES = {EdwinCraft.Graphics.LightWaysTexture.Cubes}.0;", shader);
    }

    [Fact]
    public void WallsStopTheLight_AndItFadesAroundTheirEnd()
    {
        var ways = new EdwinCraft.Core.Terrain.LightWays();
        // A floor, and a wall at x 3 that ends at z 4.
        ways.Compute(new Vector3(0.5f, 1.5f, 0.5f), (x, y, z) => y >= 0 && !(x == 3 && z < 4));
        (int Light, int Open) At(int x, int y, int z)
        {
            var o = ways.Origin;
            int i = ((z - o.Z) * 32 + y - o.Y) * 32 + x - o.X;
            return (ways.Cells[i * 2], ways.Cells[i * 2 + 1]);
        }
        Assert.Equal((255, 255), At(0, 1, 0));
        Assert.Equal((255, 255), At(-8, 5, 7)); // In the open, also off the straight lines.
        Assert.Equal((255, 255), At(2, 0, 0));
        Assert.Equal((0, 0), At(3, 1, 0)); // The wall itself and the ground.
        Assert.Equal((0, 0), At(0, -1, 0));
        Assert.Equal(0, At(4, 1, 0).Light); // Right behind the wall, eight steps around its end.
        Assert.InRange(At(4, 1, 2).Light, 1, 200);
        Assert.Equal(255, At(4, 1, 4).Light);
        Assert.Equal((1f, 0f, 0f), (ways.At(new Vector3(2.9f, 0.1f, -5)), ways.At(new Vector3(4.5f, 1, 0.5f)), ways.At(new Vector3(99, 1, 0))));
        // A closed room keeps the light out completely.
        ways.Compute(new Vector3(0.5f, 1.5f, 0.5f), (x, y, z) => Math.Max(Math.Max(Math.Abs(x), Math.Abs(y - 1)), Math.Abs(z)) != 2);
        Assert.Equal((255, 255), At(1, 0, -1));
        Assert.Equal((0, 0), At(3, 1, 0));
    }

    [Fact]
    public void AWalkingPlayerHoldsOnlyBlocksTheyHave()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1 });
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics, session.Rules);
        ushort glowing = (ushort)Enumerable.Range(1, session.BlockRegistry.BlockCount - 1)
            .First(id => session.BlockRegistry.GetLightEmission((ushort)id) > 0 && !session.BlockRegistry.IsFluid((ushort)id));
        player.SelectBlock(session.BlockRegistry.GetBlockName(glowing)!);
        Assert.Equal(glowing, player.SelectedBlockId); // flying: every block is there
        player.ToggleWalkMode();
        Assert.Equal(0, player.SelectedBlockId);
        player.Inventory.Add(glowing);
        Assert.Equal(glowing, player.SelectedBlockId);
    }
}
