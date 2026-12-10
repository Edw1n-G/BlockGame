using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;
using Silk.NET.Maths;

namespace EdwinCraft.Tests;

/// <summary>Lava: a second fluid that is opaque, glows, burns walking players and fills deep caves.</summary>
public class LavaTests : EngineTestBase
{
    private BlockRegistry Registry => Session.BlockRegistry;
    private ushort Lava => Registry.GetRoleBlock(BlockRoles.Lava);
    private ushort Water => Registry.GetRoleBlock(BlockRoles.Water);

    [Fact]
    public void LavaIsAFluidThatGlowsBurnsAndIsNotSeeThrough()
    {
        Assert.NotEqual(0, Lava);
        Assert.True(Registry.IsFluid(Lava));
        Assert.True(Registry.IsFluid(Water));
        Assert.False(Registry.IsFluid(Stone));
        Assert.False(Registry.IsSolid(Lava));
        Assert.False(Registry.IsSeeThrough(Lava));
        Assert.True(Registry.IsSeeThrough(Water));
        Assert.Equal(BlockRegistry.MaxLight, Registry.GetLightEmission(Lava));
        Assert.True(Registry.GetContactDamage(Lava) > 0);
        Assert.Equal(0, Registry.GetContactDamage(Water));
        Assert.Equal(0, Registry.GetContactDamage(Stone));
    }

    [Fact]
    public void FluidIdStaysWaterEvenThoughLavaSortsFirst()
    {
        Assert.True(Lava < Water, "test assumes lava's ID is lower than water's");
        Assert.Equal(Water, Registry.FluidId);
    }

    [Fact]
    public void BodiesSwimInLavaAndTheCrosshairLooksThroughIt()
    {
        LoadEmptyCube(1);
        PlaceBlock(5, 5, 5, Lava);
        PlaceBlock(5, 4, 5, Stone);
        Assert.True(Session.World.IsFluid(5, 5, 5));
        Assert.False(Session.World.IsSolidForMovement(5, 5, 5));
        var hit = Session.Physics.CastRay(new Vector3D<float>(5.5f, 9.5f, 5.5f), new Vector3D<float>(0, -1, 0), 10f);
        Assert.True(hit.Hit);
        Assert.Equal(new Vector3D<int>(5, 4, 5), hit.HitPosition);
        Assert.False(Session.Rules.IsCollectable(Lava));
        Assert.True(Session.Rules.IsCollectable(Stone));
    }

    [Fact]
    public void ContactDamageHurtsAtOnceThenEveryInterval()
    {
        var health = new PlayerHealth();
        health.Update(0.01f, 0, true, true, false, 4);
        Assert.Equal(PlayerHealth.Max - 4 * PlayerHealth.ContactInterval, health.Health);
        health.Update(PlayerHealth.ContactInterval, 0, true, true, false, 4);
        Assert.Equal(PlayerHealth.Max - 2 * 4 * PlayerHealth.ContactInterval, health.Health);
        // Leaving the lava stops the damage; touching it again hurts at once.
        health.Update(0.3f, 0, true, false, false);
        float before = health.Health;
        health.Update(0.01f, 0, true, true, false, 4);
        Assert.True(health.Health < before);
        // Ten hearts last about five seconds in lava.
        for (int i = 0; i < 600 && !health.IsDead; i++) health.Update(1 / 60f, 0, true, true, false, 4);
        Assert.True(health.IsDead);
    }
}
