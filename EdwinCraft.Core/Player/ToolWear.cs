using EdwinCraft.Core.Blocks;

namespace EdwinCraft.Core.Player;

/// <summary>
/// How worn the player's tools are. Only one tool of each kind and material is in use at a time, however many are
/// carried, so one number per item is enough and tools stack like everything else. It belongs to the player and not to
/// the stack: putting a tool into a chest and taking it out again does not mend it.
/// </summary>
public sealed class ToolWear
{
    private readonly Dictionary<ushort, int> _used = new();

    /// <summary>What is left of the tool in use, from 1 (new) down to 0; 1 for a tool that lasts.</summary>
    public float Left(Tool tool) => tool.Uses <= 0 ? 1 : 1 - (float)_used.GetValueOrDefault(tool.Id) / tool.Uses;

    /// <summary>The tool did its work once. When it is worn out, it leaves the inventory and the next one is new; returns whether that happened.</summary>
    public bool Use(Tool tool, Inventory inventory)
    {
        if (tool.Uses <= 0) return false;
        int used = _used.GetValueOrDefault(tool.Id) + 1;
        if (used < tool.Uses)
        {
            _used[tool.Id] = used;
            return false;
        }
        _used.Remove(tool.Id);
        return inventory.TryTake(tool.Id);
    }

    /// <summary>Makes the tool in use like new.</summary>
    public void Mend(Tool tool) => _used.Remove(tool.Id);

    /// <summary>The worn tools and how often each was used, in the order of the block IDs; a copy.</summary>
    public IReadOnlyList<(ushort Item, int Uses)> Used => [.. _used.OrderBy(u => u.Key).Select(u => (u.Key, u.Value))];

    /// <summary>Uses by tool name for saving; null when nothing is worn.</summary>
    public Dictionary<string, int>? ToNames(BlockRegistry registry) => _used.Count == 0 ? null
        : _used.Where(u => registry.GetBlockName(u.Key) != null).ToDictionary(u => registry.GetBlockName(u.Key)!, u => u.Value);

    /// <summary>Replaces the wear from saved names; what is no tool any more is skipped, and no tool is quite worn out.</summary>
    public void LoadNames(IReadOnlyDictionary<string, int>? saved, BlockRegistry registry)
    {
        _used.Clear();
        foreach (var (name, used) in saved ?? new Dictionary<string, int>())
            if (used > 0 && registry.TryGetBlockId(name, out ushort id) && registry.Tools.FirstOrDefault(t => t.Id == id) is { Uses: > 0 } tool)
                _used[id] = Math.Min(used, tool.Uses - 1);
    }
}
