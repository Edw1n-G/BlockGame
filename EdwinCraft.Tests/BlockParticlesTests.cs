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
}
