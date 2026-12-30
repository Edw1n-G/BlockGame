using EdwinCraft.Core.Player;

namespace EdwinCraft.Tests;

public class PlayerHealthTests
{
    private const float Step = 0.05f;

    // Simulates a fall from startY down to groundY at a steady pace, then landing.
    private static void Fall(PlayerHealth health, float startY, float groundY, bool landInFluid = false)
    {
        for (float y = startY; y > groundY; y -= 0.5f)
            health.Update(Step, y, onGround: false, bodyInFluid: false, eyesInFluid: false);
        health.Update(Step, groundY, onGround: !landInFluid, bodyInFluid: landInFluid, eyesInFluid: false);
        if (landInFluid) health.Update(Step, groundY, onGround: true, bodyInFluid: true, eyesInFluid: false);
    }

    [Fact]
    public void ShortFallsAreFree()
    {
        var health = new PlayerHealth();
        Fall(health, 13, 10);
        Assert.Equal(PlayerHealth.Max, health.Health);
    }

    [Fact]
    public void EachBlockPastThreeCostsHalfAHeart()
    {
        var health = new PlayerHealth();
        Fall(health, 20, 10);   // 10 blocks: 7 damage
        Assert.Equal(PlayerHealth.Max - 7, health.Health);
    }

    [Fact]
    public void JumpingOnTheSpotDoesNotHurt()
    {
        var health = new PlayerHealth();
        health.Update(Step, 10, true, false, false);
        foreach (float y in new[] { 10.5f, 11.2f, 11.26f, 11f, 10.4f })
            health.Update(Step, y, false, false, false);
        health.Update(Step, 10, true, false, false);
        Assert.Equal(PlayerHealth.Max, health.Health);
    }

    [Fact]
    public void WaterBreaksTheFall()
    {
        var health = new PlayerHealth();
        Fall(health, 60, 0, landInFluid: true);
        Assert.Equal(PlayerHealth.Max, health.Health);
    }

    [Fact]
    public void ResetFallForgetsTheHeightBeforeATeleport()
    {
        var health = new PlayerHealth();
        health.Update(Step, 100, false, false, false);
        health.ResetFall();
        health.Update(Step, 10, true, false, false);
        Assert.Equal(PlayerHealth.Max, health.Health);
    }

    [Fact]
    public void DrowningStartsWhenTheAirRunsOut()
    {
        var health = new PlayerHealth();
        for (float t = 0; t < PlayerHealth.MaxAir - 0.5f; t += Step)
            health.Update(Step, 0, true, true, eyesInFluid: true);
        Assert.Equal(PlayerHealth.Max, health.Health);
        Assert.InRange(health.Air, 0.01f, 1f);
        for (float t = 0; t < 2.6f; t += Step)
            health.Update(Step, 0, true, true, eyesInFluid: true);
        Assert.Equal(PlayerHealth.Max - 2 * PlayerHealth.DrowningDamage, health.Health);
    }

    [Fact]
    public void AirRefillsQuicklyAboveWater()
    {
        var health = new PlayerHealth();
        for (float t = 0; t < 5; t += Step) health.Update(Step, 0, true, true, eyesInFluid: true);
        for (float t = 0; t < 1.1f; t += Step) health.Update(Step, 0, true, false, eyesInFluid: false);
        Assert.Equal(PlayerHealth.MaxAir, health.Air);
    }

    [Fact]
    public void HealthRegeneratesAfterAQuietPeriod()
    {
        var health = new PlayerHealth();
        health.TakeDamage(4);
        for (float t = 0; t < PlayerHealth.RegenDelay - 0.1f; t += Step) health.Update(Step, 0, true, false, false);
        Assert.Equal(PlayerHealth.Max - 4, health.Health);
        for (float t = 0; t < PlayerHealth.RegenInterval * 2 + 0.3f; t += Step) health.Update(Step, 0, true, false, false);
        Assert.Equal(PlayerHealth.Max - 2, health.Health);
    }

    [Fact]
    public void DeathStopsUpdatesUntilReset()
    {
        var health = new PlayerHealth();
        float damage = 0;
        health.Damaged += amount => damage += amount;
        health.TakeDamage(100);
        Assert.True(health.IsDead);
        Assert.Equal(PlayerHealth.Max, damage); // only the health actually lost is reported
        health.Reset();
        Assert.False(health.IsDead);
        Assert.Equal(PlayerHealth.Max, health.Health);
    }

    [Theory]
    [InlineData(null, PlayerHealth.Max)]
    [InlineData(7f, 7f)]
    [InlineData(0f, PlayerHealth.Max)]
    [InlineData(-3f, PlayerHealth.Max)]
    [InlineData(99f, PlayerHealth.Max)]
    [InlineData(float.NaN, PlayerHealth.Max)]
    public void RestoreKeepsValidSavedHealth(float? saved, float expected)
    {
        var health = new PlayerHealth();
        health.Restore(saved);
        Assert.Equal(expected, health.Health);
    }

    [Fact]
    public void RemembersWhatHurt()
    {
        var health = new PlayerHealth();
        Fall(health, 20, 10);
        Assert.Equal(DamageCause.Fall, health.LastCause);
        health.Update(Step, 0, true, false, false, contactDamage: 4);
        Assert.Equal(DamageCause.Burning, health.LastCause);
        health.TakeDamage(100, DamageCause.Hit);
        // The dead are not hurt again.
        health.TakeDamage(1, DamageCause.Fall);
        Assert.Equal(DamageCause.Hit, health.LastCause);
    }

    private static void Wait(PlayerHealth health, float seconds)
    {
        for (float t = 0; t < seconds; t += 0.05f) health.Update(0.05f, 0, true, false, false);
    }

    [Fact]
    public void HungerEmptiesTheFoodAndStarvingNeverKills()
    {
        var health = new PlayerHealth { Hunger = true };
        Wait(health, PlayerHealth.HungerInterval * 5);
        Assert.Equal(PlayerHealth.Max - 5, health.Food, 0.1f);
        Assert.Equal(PlayerHealth.Max, health.Health);
        Wait(health, PlayerHealth.HungerInterval * 16 + PlayerHealth.StarvingInterval * 30);
        Assert.Equal((0, PlayerHealth.StarvedHealth), (health.Food, health.Health));
    }

    [Fact]
    public void AHungryPlayerHealsOnlyAfterEating()
    {
        var health = new PlayerHealth { Hunger = true };
        health.Restore(10, 4);
        Wait(health, 30);
        Assert.Equal(10, health.Health);
        Assert.True(health.CanEat);
        health.Eat(10);
        Assert.Equal(10, health.Health); // food fills up first
        float fed = health.Food;
        Wait(health, 31);
        Assert.InRange(health.Health, 19, 20);
        Assert.InRange(fed - health.Food, 5, 6.5f);
    }

    [Fact]
    public void OnHardAFedPlayerHeals_AndAHungryOneDoesNot()
    {
        var health = new PlayerHealth { Hunger = true, Difficulty = EdwinCraft.Core.Settings.Difficulty.Hard };
        health.Restore(10, 4);
        Wait(health, 30);
        Assert.Equal(10, health.Health);
        health.Eat(10);
        Wait(health, 31);
        Assert.InRange(health.Health, 19, 20);
    }

    [Fact]
    public void WithoutHungerFoodStaysAndEatingHeals()
    {
        var health = new PlayerHealth();
        Wait(health, 200);
        Assert.Equal(PlayerHealth.Max, health.Food);
        Assert.False(health.CanEat);
        health.TakeDamage(5);
        Assert.True(health.CanEat);
        health.Eat(3);
        Assert.Equal(PlayerHealth.Max - 2, health.Health);
    }

    [Theory]
    [InlineData(null, PlayerHealth.Max)]
    [InlineData(0f, 0f)]
    [InlineData(7.5f, 7.5f)]
    [InlineData(-1f, PlayerHealth.Max)]
    [InlineData(float.NaN, PlayerHealth.Max)]
    public void RestoreKeepsValidSavedFood(float? saved, float expected)
    {
        var health = new PlayerHealth();
        health.Restore(10, saved);
        Assert.Equal(expected, health.Food);
    }
}
