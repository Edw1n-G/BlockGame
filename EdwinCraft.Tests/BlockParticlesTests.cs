using System.Numerics;
using EdwinCraft.Core.Common;

namespace EdwinCraft.Tests;

public class BlockParticlesTests
{
    [Fact]
    public void SpawnedPiecesStartInsideTheBlockFallAndExpire()
    {
        var particles = new BlockParticles(seed: 3);
        particles.Spawn(new Vector3(10, 20, -5), 7);
        Assert.Equal(BlockParticles.PerBlock, particles.Count);
        foreach (var p in particles.Active)
        {
            Assert.InRange(p.Position.X, 10, 11);
            Assert.InRange(p.Position.Y, 20, 21);
            Assert.InRange(p.Position.Z, -5, -4);
            Assert.Equal(7, p.Layer);
            Assert.True(p.Velocity.Y > 0);
            Assert.InRange(p.TextureOffset.X, 0, 0.75f);
        }

        float averageY = particles.Active.ToArray().Average(p => p.Position.Y);
        for (int i = 0; i < 20; i++) particles.Update(0.02f);
        Assert.True(particles.Active.ToArray().Average(p => p.Position.Y) < averageY + 1.5f);
        Assert.All(particles.Active.ToArray(), p => Assert.True(p.Velocity.Y < 4));

        particles.Update(BlockParticles.Lifetime);
        Assert.Equal(0, particles.Count);
    }

    [Fact]
    public void CountNeverExceedsTheCap()
    {
        var particles = new BlockParticles();
        for (int i = 0; i < BlockParticles.MaxParticles; i++) particles.Spawn(Vector3.Zero, 0);
        Assert.Equal(BlockParticles.MaxParticles, particles.Count);
        particles.Clear();
        Assert.Equal(0, particles.Count);
    }

    private static bool Ground(int x, int y, int z) => y < 0;

    [Fact]
    public void DebrisComesToRestOnTheGround_ThenSinksIn()
    {
        var particles = new BlockParticles(seed: 3);
        particles.Spawn(new Vector3(0, 0, 0), 7);
        for (int i = 0; i < 60; i++) particles.Update(0.02f, Ground);
        Assert.Equal(BlockParticles.PerBlock, particles.Count);
        Assert.All(particles.Active.ToArray(), p => { Assert.True(p.Resting); Assert.InRange(p.Position.Y, 0, 0.1f); });

        while (particles.Count == BlockParticles.PerBlock) particles.Update(0.01f, Ground);
        Assert.Contains(particles.Active.ToArray(), p => p.Position.Y < 0);
    }

    [Fact]
    public void DebrisDoesNotFlyIntoWalls_AndFallsOnWhenTheGroundIsDugAway()
    {
        // A shaft one block wide.
        bool Shaft(int x, int y, int z) => y < 0 || x != 0 || z != 0;
        var particles = new BlockParticles(seed: 4);
        particles.Spawn(Vector3.Zero, 0);
        for (int i = 0; i < 50; i++)
        {
            particles.Update(0.02f, Shaft);
            Assert.All(particles.Active.ToArray(), p => { Assert.InRange(p.Position.X, 0, 1); Assert.InRange(p.Position.Z, 0, 1); });
        }
        for (int i = 0; i < 10; i++) particles.Update(0.02f, (_, y, _) => y < -5);
        Assert.All(particles.Active.ToArray(), p => Assert.True(p.Position.Y < -0.1f));
    }

    [Fact]
    public void DropsVanishWhenTheyFallBack_OnGroundOrIntoWater()
    {
        foreach (bool water in new[] { false, true })
        {
            var particles = new BlockParticles(seed: 5);
            particles.Burst(new Vector3(0.5f, 0, 0.5f), 1, 30, 3, 6, wet: true);
            for (int i = 0; i < 5; i++) particles.Update(0.02f, water ? null : Ground, water ? Ground : null);
            Assert.Equal(30, particles.Count);
            Assert.All(particles.Active.ToArray(), p => Assert.True(p.Position.Y > 0));
            for (int i = 0; i < 40; i++) particles.Update(0.02f, water ? null : Ground, water ? Ground : null);
            Assert.Equal(0, particles.Count);
        }
    }
}
