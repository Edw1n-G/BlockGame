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
