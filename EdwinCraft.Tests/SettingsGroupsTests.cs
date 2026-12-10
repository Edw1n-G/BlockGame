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

    [Fact]
    public void WorldManifestStoresEveryWorldSetting()
    {
        foreach (var property in typeof(IWorldSettings).GetProperties())
            Assert.True(typeof(EdwinCraft.Core.Terrain.Persistence.WorldManifest).GetProperty(property.Name) != null,
                $"world.json does not store IWorldSettings.{property.Name}");
    }
}
