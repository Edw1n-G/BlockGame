using System.Text;

namespace EdwinCraft.Networking;

/// <summary>
/// What players say to each other: the server cleans the text, limits how much one player can say and passes it on to
/// everyone, the sender included, so all see the same lines in the same order. Owner-thread only.
/// </summary>
public sealed class ServerChat
{
    /// <summary>Lines a player may say in a row, and seconds until one more is allowed.</summary>
    public const int Burst = 5;
    public const double SecondsPerLine = 1.5;

    private readonly Dictionary<int, (double Lines, double At)> _allowance = new();
    private readonly List<(string Name, string Text)> _lines = new();
    private double _now;

    /// <summary>Lines dropped because someone said too much at once.</summary>
    public long Dropped { get; private set; }

    /// <summary>Raised for every line that goes out, for the server's log.</summary>
    public event Action<string, string>? Said;

    public void Advance(double seconds) => _now += Math.Max(0, seconds);

    public void Admit(ConnectedPlayer sender, ChatSayPacket packet)
    {
        if (packet.ConnectionGeneration != sender.ConnectionGeneration || Clean(packet.Text) is not { Length: > 0 } text) return;
        double lines = _allowance.TryGetValue(sender.PlayerId, out var last) ? Math.Min(Burst, last.Lines + (_now - last.At) / SecondsPerLine) : Burst;
        if (lines < 1)
        {
            Dropped++;
            return;
        }
        _allowance[sender.PlayerId] = (lines - 1, _now);
        Say(sender.Name, text);
    }

    /// <summary>Sends a line to everyone; an empty name is the server.</summary>
    public void Say(string name, string text)
    {
        _lines.Add((name, text));
        Said?.Invoke(name, text);
    }

    public void Remove(int playerId) => _allowance.Remove(playerId);

    /// <summary>The lines said since the last call.</summary>
    public List<(string Name, string Text)> Drain()
    {
        var lines = new List<(string, string)>(_lines);
        _lines.Clear();
        return lines;
    }

    /// <summary>
    /// The text on one line, without control characters and without those that turn the writing direction around, which
    /// could make a line look like someone else's.
    /// </summary>
    public static string Clean(string text)
    {
        var clean = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (char.IsControl(c) || c is '\u2028' or '\u2029') clean.Append(' ');
            else if (c is not (>= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069' or '\u200e' or '\u200f')) clean.Append(c);
        }
        return clean.ToString().Trim();
    }
}
