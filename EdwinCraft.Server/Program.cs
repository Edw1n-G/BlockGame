using System.Runtime.InteropServices;
using EdwinCraft.Core.Common;
using EdwinCraft.Server;

// Dedicated EdwinCraft server: dotnet run --project EdwinCraft.Server -- [--port N] [--seed N] [--max-players N] [--bots N] [--seconds N] [--edits FILE|none] [--npcs 0|1] [--planet 0|1] [--known-players-only 0|1] [--mods DIR|none]
static int Usage(string? error)
{
    if (error != null) Console.Error.WriteLine(error);
    Console.Error.WriteLine("usage: EdwinCraft.Server [--port N] [--seed N] [--max-players N] [--bots N] [--seconds N] [--edits FILE|none] [--npcs 0|1] [--planet 0|1] [--known-players-only 0|1] [--mods DIR|none]");
    Console.Error.WriteLine("  --edits: where block edits are kept (default server-edits-<seed>.bin in the working folder; none = memory only)");
    Console.Error.WriteLine("  --npcs: people and animals that all players share (default 1; 0 = every player has their own)");
    Console.Error.WriteLine("  --planet: 1 makes a new world a whole planet with continents, rivers and its own weather (default 0; then edits are kept in server-planet-<seed>.bin)");
    Console.Error.WriteLine("  --known-players-only: 1 lets in only players who were here before (default 0; also with the commands lock and unlock)");
    Console.Error.WriteLine("  --mods: folder with one folder per mod (default mods in the working folder); settings are read from mod-settings beside it");
    return 2;
}

var options = new ServerOptions();
string? edits = null;
string mods = "mods";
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
        case "--planet" when ok && number is 0 or 1: options = options with { Planet = number == 1 }; break;
        case "--known-players-only" when ok && number is 0 or 1: options = options with { KnownPlayersOnly = number == 1 }; break;
        case "--edits": edits = value; break;
        case "--mods": mods = value; break;
        default: return Usage($"bad option {flag} {value}");
    }
}
options = options with { EditsFile = edits == "none" ? null : edits ?? $"server-{(options.Planet ? "planet" : "edits")}-{options.Seed}.bin" };
if (options is { Planet: true, EditsFile: { } world } && File.Exists(world) && !File.Exists(ServerPlanet.PathFor(world)))
    return Usage($"{world} is a world without a planet; name another file with --edits");
WorldWrap.Configure(options.MapSize);

if (mods != "none")
{
    string folder = Path.GetFullPath(mods);
    EdwinCraft.Core.Content.ContentFolders.UseMods(new(folder, Path.Combine(Path.GetDirectoryName(folder) ?? folder, "mod-settings"), DedicatedServer: true));
}
using var server = new DedicatedServer(options);
if (!server.Start()) return 1;
using var stop = new CancellationTokenSource();
// Every way a server is usually ended saves the world: Ctrl+C, SIGTERM (systemd, Docker, kill, Windows shutting down) and
// SIGHUP (the terminal or console window closes). Windows ends the process as soon as the handler returns, so it waits.
var stopped = new ManualResetEventSlim();
var signals = new[] { PosixSignal.SIGINT, PosixSignal.SIGTERM, PosixSignal.SIGHUP }.Select(signal => PosixSignalRegistration.Create(signal, context =>
{
    context.Cancel = true;
    stop.Cancel();
    if (signal != PosixSignal.SIGINT) stopped.Wait(TimeSpan.FromSeconds(8));
})).ToList();
var console = new ServerConsole(server, stop.Cancel, Console.WriteLine);
console.Listen(Console.In);
Console.WriteLine("[Server] Type \"help\" for the commands.");
server.Run(stop.Token, console.Update);
server.Shutdown();
stopped.Set();
foreach (var signal in signals) signal.Dispose();
return 0;
