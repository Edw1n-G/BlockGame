using EdwinCraft.Server;

// Dedicated EdwinCraft server: dotnet run --project EdwinCraft.Server -- [--port N] [--seed N] [--max-players N] [--bots N] [--seconds N] [--edits FILE|none] [--npcs 0|1] [--known-players-only 0|1]
static int Usage(string? error)
{
    if (error != null) Console.Error.WriteLine(error);
    Console.Error.WriteLine("usage: EdwinCraft.Server [--port N] [--seed N] [--max-players N] [--bots N] [--seconds N] [--edits FILE|none] [--npcs 0|1] [--known-players-only 0|1]");
    Console.Error.WriteLine("  --edits: where block edits are kept (default server-edits-<seed>.bin in the working folder; none = memory only)");
    Console.Error.WriteLine("  --npcs: people and animals that all players share (default 1; 0 = every player has their own)");
    Console.Error.WriteLine("  --known-players-only: 1 lets in only players who were here before (default 0; also with the commands lock and unlock)");
    return 2;
}

var options = new ServerOptions();
string? edits = null;
for (int i = 0; i < args.Length; i++)
{
    string flag = args[i];
    if (flag is "-h" or "--help") return Usage(null);
    if (i + 1 >= args.Length) return Usage($"{flag} needs a value");
    string value = args[++i];
    bool ok = int.TryParse(value, out int number);
    switch (flag)
    {
        case "--port" when ok && number is >= 0 and <= 65535: options = options with { Port = number }; break;
        case "--seed" when ok: options = options with { Seed = number }; break;
        case "--max-players" when ok && number is >= 1 and <= 64: options = options with { MaxPlayers = number }; break;
        case "--bots" when ok && number is >= 0 and <= 16: options = options with { Bots = number }; break;
        case "--seconds" when double.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out double seconds) && seconds >= 0:
            options = options with { Seconds = seconds }; break;
        case "--npcs" when ok && number is 0 or 1: options = options with { Npcs = number == 1 }; break;
        case "--known-players-only" when ok && number is 0 or 1: options = options with { KnownPlayersOnly = number == 1 }; break;
        case "--edits": edits = value; break;
        default: return Usage($"bad option {flag} {value}");
    }
}
options = options with { EditsFile = edits == "none" ? null : edits ?? $"server-edits-{options.Seed}.bin" };

using var server = new DedicatedServer(options);
if (!server.Start()) return 1;
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
var console = new ServerConsole(server, stop.Cancel, Console.WriteLine);
console.Listen(Console.In);
Console.WriteLine("[Server] Type \"help\" for the commands.");
server.Run(stop.Token, console.Update);
server.Shutdown();
return 0;
