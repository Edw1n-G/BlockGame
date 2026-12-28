using System.Reflection;
using System.Text;
using EdwinCraft.Core.Content.Mods;

namespace EdwinCraft.Systems;

/// <summary>
/// A feature that registers itself: every class with this interface is found and gets one instance per world, so no list
/// has to be edited. The game's own features and those of mods (the "code" of their mod.json) work alike.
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
/// <param name="Mod">The mod it belongs to; null for one of the game.</param>
public sealed record GameFeature(string Name, int Order, bool Essential, Func<GameWorld, IGameSystem?> Create, ModEntry? Mod = null)
{
    /// <summary>The features of the game and of the loaded mods, in order; at the same place those of the mod loaded first.</summary>
    public static IReadOnlyList<GameFeature> All(ModSet mods)
    {
        var all = Own.ToList();
        foreach (var mod in mods.Mods)
            if (mod.Code is { } code)
                try { all.AddRange(In(code, mod.Id).Select(feature => feature with { Mod = mod, Essential = false })); }
                catch (Exception e) // Whatever its Order does.
                {
                    Console.Error.WriteLine($"[Mods] The features of {mod.Id} cannot be read: {e}");
                    mod.Warn((e.InnerException ?? e).Message);
                }
        return [.. all.OrderBy(feature => feature.Order)];
    }

    /// <summary>Creates it for a world; one of a mod cannot take the game down with it.</summary>
    public IGameSystem? CreateFor(GameWorld game) => Mod == null ? Create(game) : GuardedFeature.Create(this, Mod, game);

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
