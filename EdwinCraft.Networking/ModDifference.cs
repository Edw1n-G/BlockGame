namespace EdwinCraft.Networking;

/// <summary>What keeps a player from joining a server with other mods, each as "id version".</summary>
/// <param name="Needed">What the server has and the player lacks, or has in another version or with other settings.</param>
/// <param name="Extra">What the player has and the server does not.</param>
public sealed record ModDifference(string Needed, string Extra)
{
    private const char Separator = '|';
    // Both lists fit a reject packet's detail.
    private const int MaxListLength = Protocol.MaxDetailLength / 2 - 1;

    public static ModDifference Between(string server, string client)
    {
        string[] here = Lines(server), there = Lines(client);
        return new ModDifference(List(here.Except(there)), List(there.ExceptBy(here.Select(IdOf), IdOf)));
    }

    public string ToDetail() => $"{Needed}{Separator}{Extra}";

    public static ModDifference FromDetail(string? detail)
    {
        string[] parts = (detail ?? "").Split(Separator, 2);
        return new ModDifference(parts[0], parts.Length > 1 ? parts[1] : "");
    }

    private static string[] Lines(string mods) => mods.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    private static string IdOf(string line) => line.Split(' ')[0];

    private static string List(IEnumerable<string> lines)
    {
        string text = string.Join(", ", lines).Replace(Separator, '/');
        return text.Length <= MaxListLength ? text : text[..(MaxListLength - 1)] + "…";
    }
}
