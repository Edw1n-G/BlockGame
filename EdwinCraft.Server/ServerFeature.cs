using System.Reflection;
using EdwinCraft.Core.Content.Mods;

namespace EdwinCraft.Server;

/// <summary>
/// What a mod does on the dedicated server. Every class with this interface in the assembly that mod.json names as
/// <c>serverCode</c> gets one instance when the server starts. All calls come from the server's own thread.
/// </summary>
public interface IServerFeature : IServerSystem
{
    /// <summary>The feature for this server, or null when it has nothing to do. Blocks, players and chat are at <see cref="DedicatedServer.Replication"/>.</summary>
    static abstract IServerSystem? Create(DedicatedServer server, ModEntry mod);
}

/// <summary>What the server calls on a running feature.</summary>
public interface IServerSystem
{
    /// <summary>Many times per second, after players and world moved on.</summary>
    void Update(double seconds) { }

    /// <summary>When the server saves: every minute and at the end, if it saves at all.</summary>
    /// <param name="editsFile">The file with the world's changes; files of a feature belong beside it, named after it like the others.</param>
    void Save(string editsFile) { }

    /// <summary>The server stops; players are gone already.</summary>
    void Stop() { }
}

/// <summary>The features of all mods on a server. One that throws is ended, the server goes on.</summary>
internal sealed class ServerFeatures(Action<string> log)
{
    private readonly List<(string Name, IServerSystem Feature)> _running = [];

    public void Start(DedicatedServer server, ModSet mods)
    {
        foreach (var mod in mods.Mods)
            foreach (var type in mod.Code?.GetTypes() ?? [])
                if (type is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false } && type.IsAssignableTo(typeof(IServerFeature)))
                {
                    string name = $"{mod.Id}:{type.Name}";
                    try
                    {
                        if (typeof(ServerFeatures).GetMethod(nameof(Create), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(type)
                            .Invoke(null, BindingFlags.DoNotWrapExceptions, null, [server, mod], null) is IServerSystem feature) _running.Add((name, feature));
                    }
                    catch (Exception e) { log($"[Mods] {name} could not start: {e}"); }
                }
    }

    private static IServerSystem? Create<T>(DedicatedServer server, ModEntry mod) where T : IServerFeature => T.Create(server, mod);

    public void Update(double seconds) => Each(feature => feature.Update(seconds));
    public void Save(string editsFile) => Each(feature => feature.Save(editsFile));

    public void Stop()
    {
        Each(feature => feature.Stop());
        _running.Clear();
    }

    private void Each(Action<IServerSystem> call)
    {
        for (int i = _running.Count - 1; i >= 0; i--)
            try { call(_running[i].Feature); }
            catch (Exception e)
            {
                log($"[Mods] {_running[i].Name} is switched off, because it failed: {e}");
                _running.RemoveAt(i);
            }
    }
}
