using System.Diagnostics;
using System.Globalization;
using EdwinCraft.FlameGraphs;
using Microsoft.Diagnostics.NETCore.Client;

// Records the running game and writes a page with flame graphs. See docs/flame-graphs.md.
double seconds = 20;
int? processId = null;
bool ask = true, open = true;
string output = Path.GetFullPath(Path.Combine("artifacts", "flame-graphs", DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture)));
string? note = null;
for (int i = 0; i < args.Length; i++)
{
    string Value() => ++i < args.Length ? args[i] : throw new ArgumentException($"Wert fehlt für {args[i - 1]}");
    switch (args[i])
    {
        case "--seconds": seconds = double.Parse(Value(), CultureInfo.InvariantCulture); break;
        case "--pid": processId = int.Parse(Value(), CultureInfo.InvariantCulture); break;
        case "--output": output = Path.GetFullPath(Value()); break;
        case "--note": note = Value(); break;
        case "--now": ask = false; break;
        case "--no-browser": open = false; break;
        default:
            Console.Error.WriteLine("Aufruf: [--seconds 20] [--pid N] [--output Ordner] [--note Text] [--now] [--no-browser]");
            return 1;
    }
}
if (seconds is < 1 or > 300) { Console.Error.WriteLine("--seconds muss zwischen 1 und 300 liegen."); return 1; }

processId ??= FindGame();
if (processId is not { } game)
{
    Console.Error.WriteLine("Das Spiel läuft nicht. Starte es und rufe das Werkzeug noch einmal auf.");
    return 1;
}
if (ask)
{
    Console.WriteLine("Geh im Spiel dorthin, wo gemessen werden soll, und drücke dann hier die Eingabetaste.");
    Console.WriteLine($"Danach hast du die {seconds:0} Sekunden der Aufnahme, um ins Spiel zurückzuwechseln und zu spielen.");
    Console.ReadLine();
}
Directory.CreateDirectory(output);
Console.WriteLine($"Aufnahme läuft {seconds:0} Sekunden ...");
var recording = Capture.Run(game, seconds, output);
string page = Page.Write(recording, output, note);
Console.WriteLine($"Fertig: {page}");
if (open) Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
return 0;

static int? FindGame()
{
    foreach (int id in DiagnosticsClient.GetPublishedProcesses())
    {
        try
        {
            using var process = Process.GetProcessById(id);
            if (process.ProcessName == "EdwinCraft") return id;
        }
        catch (ArgumentException) { } // Has ended since.
    }
    return null;
}
