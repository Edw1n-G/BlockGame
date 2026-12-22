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
    public void TheOwnLightAndTheNearestOthersAreShown_BurningOnesFirst()
    {
        var lights = new Vector4[EdwinCraft.Graphics.CarriedLights.Max];
        Vector4 Light(float x, float strength = 1) => new(x, 0, 0, strength);
        CarriedLight.Choose(lights, Light(0), [Light(50), Light(10), Light(30), Light(5, 0), Light(20)], Vector3.Zero);
        Assert.Equal([Light(0), Light(10), Light(20), Light(30)], lights);
        CarriedLight.Choose(lights, Light(0, 0), [Light(5, 0), Light(10, 0.5f)], Vector3.Zero); // The shader stops at the first dark one.
        Assert.Equal([Light(10, 0.5f), default, default, default], lights);
        Assert.Equal(1 - 6 / EdwinCraft.Graphics.CarriedLights.Reach, EdwinCraft.Graphics.CarriedLights.LevelAtViewer([Light(12), Light(6)]), 4);
        string shader = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader", "carried_light.glsl"));
        Assert.Contains($"CARRIED_LIGHTS = {EdwinCraft.Graphics.CarriedLights.Max};", shader);
    }

    [Fact]
    public void AWalkingPlayerHoldsOnlyBlocksTheyHave()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1 });
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics);
        ushort glowing = (ushort)Enumerable.Range(1, session.BlockRegistry.BlockCount - 1)
            .First(id => session.BlockRegistry.GetLightEmission((ushort)id) > 0 && !session.BlockRegistry.IsFluid((ushort)id));
        player.SelectBlock(session.BlockRegistry.GetBlockName(glowing)!);
        Assert.Equal(glowing, player.HeldBlockId); // flying: every block is there
        player.ToggleWalkMode();
        Assert.Equal(0, player.HeldBlockId);
        player.Inventory.Add(glowing);
        Assert.Equal(glowing, player.HeldBlockId);
    }
}
