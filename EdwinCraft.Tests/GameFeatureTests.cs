using EdwinCraft.Systems;

namespace EdwinCraft.Tests;

public class GameFeatureTests
{
    [Fact]
    public void EveryFeatureOfTheGameRegistersItselfInItsPlace()
    {
        // The order of creation and of every call: the server's position before the cameras, the cameras before what is drawn.
        Assert.Equal(["multiplayer", "belongings_sync", "chat", "other_players", "trees", "animal_saves", "chest_storage", "items_on_the_ground", "progress_tracker",
            "place_keeper", "impact_effects", "eating_effects", "conversations", "cooking_effects", "combat", "giants", "hand", "carried_light", "camera_rig",
            "door_leaves", "fishes", "fishing", "beekeeping", "maps", "planet_sky", "villages", "traders", "weather", "thunderstorm", "ambience", "world_rules_tick", "growing", "screenshots",
            "distant_sounds", "cave_noises", "birds", "node_editor_session", "performance_tips"], GameFeature.Own.Select(f => f.Name["core:".Length..]));
        Assert.All(GameFeature.Own, f => Assert.InRange(f.Order, 0, 999));
        Assert.Equal(GameFeature.Own.Count, GameFeature.Own.Select(f => f.Order).Distinct().Count());
    }

    [Fact]
    public void EverySystemIsAFeature()
    {
        // One without IGameFeature would silently never run.
        var forgotten = typeof(IGameSystem).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.IsAssignableTo(typeof(IGameSystem)) && !t.IsAssignableTo(typeof(IGameFeature)) && t != typeof(GuardedFeature));
        Assert.Empty(forgotten);
    }

    [Fact]
    public void AModCanSwitchFeaturesOffButNotTheOnesTheGameNeeds()
    {
        var warnings = new List<string>();
        var left = GameFeature.Without(GameFeature.Own, ["core:fishing", "core:camera_rig", "core:flying_pigs"], warnings.Add);
        Assert.Equal(GameFeature.Own.Where(f => f.Name != "core:fishing"), left);
        Assert.Equal(2, warnings.Count);
        Assert.Contains("core:camera_rig", warnings[1 - warnings.FindIndex(w => w.Contains("core:flying_pigs"))]);
    }
}
