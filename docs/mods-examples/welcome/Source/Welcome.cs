using EdwinCraft.Core.Content.Mods;
using EdwinCraft.Server;

namespace Welcome;

/// <summary>Greets players in the chat. The server finds this class by its interface.</summary>
public sealed class Welcome(DedicatedServer server, string text) : IServerFeature
{
    private readonly HashSet<int> _greeted = [];

    public static IServerSystem? Create(DedicatedServer server, ModEntry mod) => new Welcome(server, mod.Settings.Text("text"));

    public void Update(double seconds)
    {
        var here = server.Replication.Network.Players;
        // Whoever left is greeted again next time.
        _greeted.IntersectWith(here.Select(player => player.PlayerId));
        foreach (var player in here)
            // Without a name in front a line is one of the server.
            if (_greeted.Add(player.PlayerId)) server.Replication.Chat.Say("", text.Replace("{0}", player.Name));
    }
}
