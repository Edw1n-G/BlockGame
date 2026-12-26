namespace EdwinCraft.FlameGraphs;

/// <summary>Memory of the process by what the system says it is for; empty where that cannot be asked (Windows).</summary>
/// <param name="Files">Libraries and other files in memory, by name.</param>
internal sealed record NativeMemory(IReadOnlyDictionary<string, long> Files)
{
    public static NativeMemory Read(int processId)
    {
        var files = new Dictionary<string, long>(StringComparer.Ordinal);
        string path = $"/proc/{processId}/smaps";
        return new(File.Exists(path) ? Parse(File.ReadLines(path), files) : files);
    }

    internal static Dictionary<string, long> Parse(IEnumerable<string> lines, Dictionary<string, long> files)
    {
        string? file = null;
        foreach (string line in lines)
        {
            string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // "7f..-7f.. r-xp 00000000 08:01 1234 /usr/lib/libc.so.6", then lines such as "Rss: 12 kB".
            if (words.Length >= 5 && words[0].Contains('-') && !words[0].EndsWith(':'))
                file = words.Length > 5 && words[5].StartsWith('/') && !words[5].StartsWith("/memfd") && !words[5].StartsWith("/dev") ? Path.GetFileName(words[5]) : null;
            else if (file != null && words[0] == "Rss:") files[file] = files.GetValueOrDefault(file) + long.Parse(words[1]) * 1024;
        }
        return files;
    }
}

internal static class MemoryFlames
{
    /// <summary>Memory on the card, and what the game keeps for the card in the computer's memory.</summary>
    /// <param name="processOnCard">By the driver's count; 0 when unknown.</param>
    public static (Flame Vram, Flame Shared) Card(IEnumerable<(string Path, long Bytes, int Count)> uses, bool cardHasMemory, long processOnCard)
    {
        var card = new Flame("Grafikspeicher", Kind.Graphics);
        var shared = new Flame("Für die Grafikkarte", Kind.Graphics);
        foreach (var (path, bytes, count) in uses)
        {
            string[] names = path.Split('/');
            var place = names[0] == "Card" ? card : shared;
            for (int i = 1; i < names.Length; i++)
                place = place.Child(names[i], Kind.Game, i == names.Length - 1 && count > 1 ? $"{count} Stück" : null);
            place.Add(bytes);
        }
        double rest = processOnCard - card.Total;
        if (cardHasMemory && rest > 0) card.Child("Treiber und Bildpuffer des Fensters", Kind.Native, "Zählt der Treiber mit, das Spiel aber nicht").Add(rest);
        // Without memory of its own the card uses the computer's. What nobody has written to yet takes no room there.
        if (!cardHasMemory) shared.Attach(WithoutFree(card));
        return (card, shared);
    }

    private static Flame WithoutFree(Flame flame)
    {
        var copy = new Flame(flame.Name, flame.Kind, flame.Detail);
        copy.Add(flame.Self);
        foreach (var child in flame.Children)
            if (!child.Name.StartsWith("Free ", StringComparison.Ordinal)) copy.Attach(WithoutFree(child));
        return copy;
    }

    public static Flame Process(long workingSet, long managed, Flame liveObjects, Flame shared, NativeMemory native)
    {
        var root = new Flame("Arbeitsspeicher", Kind.Runtime);
        root.Attach(liveObjects);
        double unused = managed - liveObjects.Total;
        if (unused > 0) root.Child("Müll und freier Platz der .NET-Objekte", Kind.Runtime, "Vom Garbage Collector reserviert, aber gerade nicht von lebenden Objekten belegt").Add(unused);
        double left = workingSet - root.Total;
        // The system gives memory only once it is written to, so what the game asked for may not all be there.
        bool sharedFits = shared.Total <= left;
        if (shared.Total > 0 && sharedFits) root.Attach(shared);
        left = workingSet - root.Total;
        var files = root.Child("Programm und Bibliotheken", Kind.Native);
        foreach (var (name, bytes) in native.Files.OrderByDescending(f => f.Value))
        {
            if (bytes > left) break;
            files.Child(name, name.StartsWith("EdwinCraft", StringComparison.Ordinal) ? Kind.Game : Kind.Native).Add(bytes);
            left -= bytes;
        }
        if (left > 0) root.Child("Übriges (Treiber, native Bibliotheken, übersetzter Code)", Kind.Native,
            sharedFits ? "Diesen Teil kann das Werkzeug nicht weiter aufteilen"
                : $"Darin auch, was von {shared.Total / 1048576:N0} MB für die Grafikkarte schon benutzt ist; aufgeteilt steht das unter VRAM").Add(left);
        return root;
    }
}
