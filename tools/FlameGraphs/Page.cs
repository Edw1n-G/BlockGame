using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace EdwinCraft.FlameGraphs;

/// <summary>Writes the page (<c>page.html</c> with the data put in) and the plain text files beside it.</summary>
internal static class Page
{
    /// <summary>Boxes narrower than this share of a graph cannot be seen even when enlarged a few times.</summary>
    private const double Least = 0.0004;
    // Leaves '<' escaped, so no name can end the script the data is in.
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All), MaxDepth = 1024 };

    public static string Write(Recording recording, string folder, string? note)
    {
        (string Id, Flame Flame, string Unit)[] graphs =
        [
            ("cpu", recording.Cpu, "ms"), ("ram", recording.Ram, "bytes"), ("alloc", recording.Allocations, "bytes"),
            ("gpu", recording.Gpu, "us"), ("vram", recording.Vram, "bytes")
        ];
        foreach (var (id, flame, _) in graphs) File.WriteAllText(Path.Combine(folder, $"{id}.folded"), flame.Folded());
        var data = new
        {
            machine = recording.Machine, card = recording.Card, cardHasMemory = recording.CardHasMemory,
            softwareCard = recording.Card.Contains("llvmpipe", StringComparison.OrdinalIgnoreCase),
            seconds = recording.Seconds, frames = recording.Frames, cpuSeconds = recording.CpuSeconds, mainWait = recording.MainWaitShare,
            date = DateTime.Now.ToString("dd.MM.yyyy HH:mm"), note,
            graphs = graphs.ToDictionary(g => g.Id, g => new { unit = g.Unit, root = Node(g.Flame.Without(g.Flame.Total * Least)) })
        };
        using var template = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("page.html")!);
        string page = Path.Combine(folder, "flame-graphs.html");
        File.WriteAllText(page, template.ReadToEnd().Replace("/*DATA*/null", JsonSerializer.Serialize(data, Json)));
        return page;
    }

    /// <summary>[name, own amount, kind, detail, children]: short, as there are thousands.</summary>
    private static object[] Node(Flame flame) =>
        [flame.Name, Math.Round(flame.Self, 3), (int)flame.Kind, flame.Detail == flame.Name ? "" : flame.Detail ?? "", flame.Children.Select(Node).ToArray()];
}
