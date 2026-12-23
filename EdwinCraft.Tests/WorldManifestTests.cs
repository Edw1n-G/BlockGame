using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Persistence;

namespace EdwinCraft.Tests;

public sealed class WorldManifestTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("world-manifest-");

    [Fact]
    public void RoundTripsAndReopensTheWorldWithItsOwnShape()
    {
        var created = new GameSettings { Seed = 7, MapSize = 250, WrapWorld = true, Trees = false, Caves = true, Biomes = false, Water = true };
        var manifest = WorldManifest.From(created, timeOfDay: 0.75f, weatherSeconds: 123.5);
        Assert.True(manifest.TrySave(_dir.FullName));

        var loaded = WorldManifest.TryLoad(_dir.FullName);
        Assert.NotNull(loaded);
        Assert.Equal(manifest, loaded);

        // The menu now shows other toggles; opening the world restores the ones it was made with.
        var menu = new GameSettings { Seed = 7, MapSize = 100, WrapWorld = false, Trees = true, Biomes = true, Water = false };
        loaded!.ApplyTo(menu);
        Assert.Equal((250, true, false, false, true), (menu.MapSize, menu.WrapWorld, menu.Trees, menu.Biomes, menu.Water));
    }

    [Fact]
    public void AWorldKeepsItsChoiceOfHunger_WhichIsOnAtFirst()
    {
        var settings = new GameSettings();
        Assert.True(settings.Hunger);
        (WorldManifest.From(settings) with { Hunger = false }).ApplyTo(settings);
        Assert.False(settings.Hunger);
        (WorldManifest.From(settings) with { Hunger = null }).ApplyTo(settings);
        Assert.True(settings.Hunger);
        WorldManifest.From(new GameSettings()).ApplyTo(settings);
        Assert.True(settings.Hunger);
    }

    [Fact]
    public void MissingBrokenOrNewerFilesLoadAsNull()
    {
        Assert.Null(WorldManifest.TryLoad(_dir.FullName));
        File.WriteAllText(Path.Combine(_dir.FullName, WorldManifest.FileName), "{");
        Assert.Null(WorldManifest.TryLoad(_dir.FullName));
        File.WriteAllText(Path.Combine(_dir.FullName, WorldManifest.FileName), $"{{\"Version\":{WorldManifest.CurrentVersion + 1}}}");
        Assert.Null(WorldManifest.TryLoad(_dir.FullName));
    }

    [Fact]
    public void TimeWrapsIntoOneDayAndBadClocksAreDropped()
    {
        (WorldManifest.From(new GameSettings(), timeOfDay: 2.25f, weatherSeconds: -4)).TrySave(_dir.FullName);
        var loaded = WorldManifest.TryLoad(_dir.FullName)!;
        Assert.Equal(0.25f, loaded.TimeOfDay!.Value, 5);
        Assert.Null(loaded.WeatherSeconds);
    }

    [Fact]
    public void WorldsMadeByOlderVersionsGetEverythingNew()
    {
        // Older files also said what they had to go without; that no longer counts.
        File.WriteAllText(Path.Combine(_dir.FullName, WorldManifest.FileName),
            """{"Version":1,"Seed":1,"MapSize":250,"Trees":true,"Caves":true,"Biomes":true,"Water":true,"Ores":false,"Caverns":false}""");
        var settings = new GameSettings();
        WorldManifest.TryLoad(_dir.FullName)!.ApplyTo(settings);
        Assert.True(settings is { NaturalTrees: true, Ores: true, Lava: true, Structures: true, Landmarks: true, Caverns: true, MoreBiomes: true, Hunger: true });
    }

    public void Dispose() => _dir.Delete(true);
}
