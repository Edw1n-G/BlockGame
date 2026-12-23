using EdwinCraft.Core.Settings;
using System.Reflection;

namespace EdwinCraft.Tests;

public class SettingsGroupsTests
{
    private static readonly Type[] Groups = [typeof(IWorldSettings), typeof(ISessionRules), typeof(IClientSettings)];

    [Fact]
    public void EverySettingBelongsToExactlyOneGroup()
    {
        var settings = typeof(GameSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanWrite || p.GetSetMethod(true) != null)
            .Select(p => p.Name).ToArray();
        Assert.True(settings.Length >= 30, $"only {settings.Length} settings found");
        foreach (string name in settings)
        {
            var owners = Groups.Where(g => g.GetProperty(name) != null).Select(g => g.Name).ToArray();
            Assert.True(owners.Length == 1, $"GameSettings.{name} must be in exactly one of IWorldSettings, ISessionRules, IClientSettings (found: {string.Join(", ", owners)})");
        }
    }

    // Parts of the generator that every world has, also one from before they existed. Only benchmarks and tests switch them off.
    private static readonly string[] InEveryWorld = [nameof(IWorldSettings.NaturalTrees), nameof(IWorldSettings.Ores), nameof(IWorldSettings.Lava),
        nameof(IWorldSettings.Structures), nameof(IWorldSettings.Landmarks), nameof(IWorldSettings.Caverns), nameof(IWorldSettings.MoreBiomes)];

    [Fact]
    public void WorldManifestStoresEveryOtherWorldSetting()
    {
        foreach (var property in typeof(IWorldSettings).GetProperties().Where(p => !InEveryWorld.Contains(p.Name)))
            Assert.True(typeof(EdwinCraft.Core.Terrain.Persistence.WorldManifest).GetProperty(property.Name) != null,
                $"world.json does not store IWorldSettings.{property.Name}");
    }
}
