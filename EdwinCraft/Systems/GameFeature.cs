using System.Reflection;
using System.Text;

namespace EdwinCraft.Systems;

/// <summary>
/// A feature that registers itself: every class with this interface is found and gets one instance per world, so no list
/// has to be edited. The game's own features and those of mods work alike.
/// </summary>
public interface IGameFeature : IGameSystem
{
    /// <summary>The place in the order of creation and of every call; the game's own lie between 0 and 999.</summary>
    static virtual int Order => 1000;

    /// <summary>Whether the game cannot do without it, so that no mod may switch it off.</summary>
    static virtual bool Essential => false;

    /// <summary>The feature for this world, or null where it has nothing to do. Those with a lower <see cref="Order"/> are there already (<see cref="GameWorld.Find{T}"/>).</summary>
    static abstract IGameSystem? Create(GameWorld game);
}

/// <summary>What is known about a feature before a world opens.</summary>
/// <param name="Name">Pack and class name: "core:door_leaves".</param>
public sealed record GameFeature(string Name, int Order, bool Essential, Func<GameWorld, IGameSystem?> Create)
{
    /// <summary>The features of the game itself, in order.</summary>
    public static IReadOnlyList<GameFeature> Own { get; } = In(typeof(GameFeature).Assembly, Core.Content.ContentFolders.CoreNamespace);

    /// <summary>All features of an assembly, in order.</summary>
    public static IReadOnlyList<GameFeature> In(Assembly assembly, string pack)
    {
        // The static members of the interface can only be read through a type parameter.
        var describe = typeof(GameFeature).GetMethod(nameof(Describe), BindingFlags.NonPublic | BindingFlags.Static)!;
        return [.. assembly.GetTypes().Where(type => type is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false } && type.IsAssignableTo(typeof(IGameFeature)))
            .Select(type => (GameFeature)describe.MakeGenericMethod(type).Invoke(null, [pack])!)
            .OrderBy(feature => feature.Order).ThenBy(feature => feature.Name, StringComparer.Ordinal)];
    }

    private static GameFeature Describe<T>(string pack) where T : IGameFeature => new($"{pack}:{SnakeCase(typeof(T).Name)}", T.Order, T.Essential, T.Create);

    /// <summary>Those that are not switched off. Names that do not exist and essential features are told and otherwise ignored.</summary>
    public static IReadOnlyList<GameFeature> Without(IReadOnlyList<GameFeature> features, IEnumerable<string> removed, Action<string> warn)
    {
        var off = new HashSet<string>();
        foreach (string name in removed)
        {
            var feature = features.FirstOrDefault(f => f.Name == name);
            if (feature == null) warn($"there is no feature '{name}' to switch off");
            else if (feature.Essential) warn($"the game cannot do without '{name}'");
            else off.Add(name);
        }
        return [.. features.Where(f => !off.Contains(f.Name))];
    }

    private static string SnakeCase(string name)
    {
        var text = new StringBuilder();
        foreach (char c in name)
        {
            if (char.IsUpper(c) && text.Length > 0) text.Append('_');
            text.Append(char.ToLowerInvariant(c));
        }
        return text.ToString();
    }
}
