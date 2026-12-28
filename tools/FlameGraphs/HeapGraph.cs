namespace EdwinCraft.FlameGraphs;

/// <summary>
/// The objects alive at one moment, as the garbage collector lists them: all objects, then what they point to in the same
/// order. Each object counts once, at the end of the shortest way from a root to it.
/// </summary>
internal sealed class HeapGraph
{
    private readonly List<(ulong Address, long Size, ulong Type, int Edges)> _objects = [];
    private readonly List<ulong> _edges = [];
    private readonly List<(ulong Address, string Name)> _roots = [];
    private readonly Dictionary<ulong, (string Name, bool Array, ulong[] Arguments)> _types = [];
    // Longer chains (linked lists) are cut; what follows belongs to the last box.
    private const int Deepest = 40;

    public int Count => _objects.Count;
    public void AddObject(ulong address, long size, ulong type, int edges) => _objects.Add((address, size, type, edges));
    public void AddEdge(ulong target) => _edges.Add(target);
    public void AddRoot(ulong address, string name) => _roots.Add((address, name));
    public void AddType(ulong id, string name, bool array, ulong[] arguments) => _types[id] = (name, array, arguments);

    public Flame Build(string name)
    {
        var index = new Dictionary<ulong, int>(_objects.Count);
        var firstEdge = new int[_objects.Count + 1];
        for (int i = 0; i < _objects.Count; i++)
        {
            index[_objects[i].Address] = i;
            firstEdge[i + 1] = firstEdge[i] + _objects[i].Edges;
        }
        var root = new Flame(name, Kind.Runtime);
        var places = new Flame?[_objects.Count];
        var depths = new byte[_objects.Count];
        var queue = new Queue<int>();
        // Named roots first: "static field X" says more than "handle".
        foreach (var (address, rootName) in _roots.OrderBy(r => r.Name.StartsWith("Static", StringComparison.Ordinal) ? 0 : 1))
            if (index.TryGetValue(address, out int i) && places[i] == null) Reach(i, root.Child(rootName, Kind.Runtime), 0);
        while (queue.TryDequeue(out int i))
            for (int e = firstEdge[i]; e < Math.Min(firstEdge[i + 1], _edges.Count); e++)
                if (index.TryGetValue(_edges[e], out int target) && places[target] == null) Reach(target, places[i]!, depths[i]);
        for (int i = 0; i < places.Length; i++)
            if (places[i] == null) root.Child("Ohne bekannten Besitzer", Kind.Runtime).Child(NameOf(_objects[i].Type), Kind.Data).Add(_objects[i].Size);
        return root;

        void Reach(int i, Flame parent, byte depth)
        {
            string type = NameOf(_objects[i].Type);
            // An object of the same class as its owner (list nodes) is not another level.
            var place = depth >= Deepest || parent.Name == type ? parent
                : parent.Child(type, type.StartsWith("EdwinCraft.", StringComparison.Ordinal) ? Kind.Game : Kind.Data);
            place.Add(_objects[i].Size);
            (places[i], depths[i]) = (place, (byte)Math.Min(depth + 1, Deepest));
            queue.Enqueue(i);
        }
    }

    private readonly Dictionary<ulong, string> _names = [];

    private string NameOf(ulong id)
    {
        if (_names.TryGetValue(id, out string? known)) return known;
        return _names[id] = Make(id, 0);

        string Make(ulong type, int depth)
        {
            if (!_types.TryGetValue(type, out var t)) return "?";
            string[] arguments = depth > 3 ? [] : [.. t.Arguments.Select(a => Make(a, depth + 1))];
            if (t.Array && arguments.Length == 1) return arguments[0] + "[]";
            int tick = t.Name.IndexOf('`');
            if (tick < 0 || arguments.Length == 0) return t.Name;
            // What follows the first tick names a class nested in a generic one: "Dictionary`2+Entry".
            string nested = string.Concat(t.Name[tick..].SkipWhile(c => c != '+'));
            return $"{t.Name[..tick]}{nested}<{string.Join(", ", arguments.Select(a => a[(a.LastIndexOf('.') + 1)..]))}>";
        }
    }
}
