using System.Collections.Concurrent;
using System.Globalization;
using EdwinCraft.Networking;

namespace EdwinCraft.Server;

/// <summary>
/// Commands typed into the server's console, one per line. A thread of its own waits for the lines, since reading blocks;
/// they run in <see cref="Update"/> on the server's thread, between two rounds of its loop.
/// </summary>
/// <param name="stop">Ends the server.</param>
public sealed class ServerConsole(DedicatedServer server, Action stop, Action<string> log)
{
    public const string Help = """
        players        who is here, and where
        say TEXT       a line in everyone's chat
        kick NAME      ends a player's connection; they can join again
        forget NAME    ends the connection and deletes the name with its place and belongings
        lock           only players the server knows may join
        unlock         everyone may join
        save           writes the world and the players now
        stop           saves and ends the server
        """;

    private readonly ConcurrentQueue<string> _lines = new();

    /// <summary>Starts reading; ends by itself with the input (a server started without a console has none).</summary>
    public void Listen(TextReader input) => new Thread(() =>
    {
        try { while (input.ReadLine() is { } line) _lines.Enqueue(line); }
        catch (IOException) { }
    }) { IsBackground = true, Name = "Server console" }.Start();

    /// <summary>Runs the lines typed since the last call.</summary>
    public void Update()
    {
        while (_lines.TryDequeue(out string? line)) Execute(line);
    }

    public void Execute(string line)
    {
        string[] parts = line.Trim().Split(' ', 2, StringSplitOptions.TrimEntries);
        string rest = parts.Length > 1 ? parts[1] : "";
        switch (parts[0].ToLowerInvariant())
        {
            case "": break;
            case "help": log(Help); break;
            case "players": List(); break;
            case "say" when ServerChat.Clean(rest) is { Length: > 0 } text:
                server.Replication.Chat.Say("", text.Length > Protocol.MaxChatLength ? text[..Protocol.MaxChatLength] : text);
                break;
            case "kick" when rest.Length > 0:
                log(server.Kick(rest) ? $"{rest} was sent away." : $"Nobody here is called {rest}.");
                break;
            case "forget" when rest.Length > 0:
                log(server.Forget(rest) ? $"{rest} is forgotten, the name is free." : $"The server knows nobody called {rest}.");
                break;
            case "lock":
                server.KnownPlayersOnly = true;
                log("Only players the server knows may join now.");
                break;
            case "unlock":
                server.KnownPlayersOnly = false;
                log("Everyone may join now.");
                break;
            case "save": log(server.SaveEdits() ? "Saved." : "Not saved: no file is set, or it could not be written."); break;
            case "stop": stop(); break;
            default: log($"Unknown or incomplete command: {line.Trim()}. \"help\" lists all commands."); break;
        }
    }

    private void List()
    {
        var players = server.Replication.Network.Players.ToList();
        log(players.Count == 0 ? "Nobody is here." : $"{players.Count} here:");
        foreach (var player in players)
            log($"  {player.Name}" + (server.Replication.Players.StateOf(player.PlayerId) is { } state
                ? string.Create(CultureInfo.InvariantCulture, $" at {state.Feet.X:F0} {state.Feet.Y:F0} {state.Feet.Z:F0}{(state.Walking ? "" : ", flying")}") : ""));
    }
}
