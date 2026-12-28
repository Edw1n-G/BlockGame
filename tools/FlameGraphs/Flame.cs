using System.Globalization;
using System.Text;

namespace EdwinCraft.FlameGraphs;

/// <summary>What a frame belongs to; the page gives each its color.</summary>
public enum Kind { Game, Runtime, Graphics, Native, Data }

/// <summary>One box of a flame graph. Its width is its own amount and that of everything above it.</summary>
public sealed class Flame(string name, Kind kind = Kind.Game, string? detail = null)
{
    private readonly Dictionary<string, Flame> _children = new(StringComparer.Ordinal);

    public string Name => name;
    public Kind Kind => kind;
    /// <summary>Shown when the box is chosen, such as the full name of a method.</summary>
    public string? Detail => detail;
    public double Self { get; private set; }
    public double Total => Self + _children.Values.Sum(c => c.Total);
    public IEnumerable<Flame> Children => _children.Values.OrderByDescending(c => c.Total);

    public void Add(double amount) => Self += amount;

    public Flame Child(string childName, Kind childKind = Kind.Game, string? childDetail = null)
    {
        if (!_children.TryGetValue(childName, out var child)) _children[childName] = child = new(childName, childKind, childDetail);
        return child;
    }

    /// <summary>Puts a finished graph in as a box.</summary>
    public void Attach(Flame child) => _children.Add(child.Name, child);

    /// <summary>A copy in which boxes narrower than <paramref name="least"/> are one box per parent.</summary>
    public Flame Without(double least)
    {
        var copy = new Flame(name, kind, detail);
        copy.Add(Self);
        double small = 0;
        int count = 0;
        foreach (var child in Children)
        {
            double total = child.Total;
            if (total >= least) copy.Attach(child.Without(least));
            else (small, count) = (small + total, count + 1);
        }
        if (small > 0) copy.Child($"{count} kleinere", Kind.Data).Add(small);
        return copy;
    }

    /// <summary>Lines of "a;b;c amount", which other flame graph programs read.</summary>
    public string Folded()
    {
        var text = new StringBuilder();
        Write(this, "");
        return text.ToString();

        void Write(Flame flame, string parents)
        {
            string path = parents + flame.Name.Replace(';', ',').Replace('\n', ' ');
            if (flame.Self > 0) text.Append(path).Append(' ').Append(Math.Round(flame.Self).ToString(CultureInfo.InvariantCulture)).Append('\n');
            foreach (var child in flame.Children) Write(child, path + ";");
        }
    }
}
