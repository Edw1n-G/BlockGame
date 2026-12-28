using EdwinCraft.Core.Blocks;

namespace EdwinCraft.Core.Player;

/// <summary>Finds the tool a walking player works with among those in their equipment places (<see cref="Inventory.Works"/>), so nobody has to switch.</summary>
public static class Toolbox
{
    /// <summary>The fastest worn tool made for <paramref name="block"/>; null means bare hands.</summary>
    public static Tool? For(ushort block, Inventory inventory, BlockRegistry registry)
    {
        Tool? best = null;
        foreach (var tool in registry.Tools)
            if (tool.Speed > (best?.Speed ?? 1) && inventory.Works(tool.Id) && registry.HasTag(block, tool.MineableTag)) best = tool;
        return best;
    }

    /// <summary>The worn tool of each kind, in the order of their kinds.</summary>
    public static IReadOnlyList<Tool> Best(Inventory inventory, BlockRegistry registry) =>
        [.. registry.Tools.Where(tool => inventory.Works(tool.Id))
            .GroupBy(tool => tool.Kind).OrderBy(kind => kind.Key, StringComparer.Ordinal).Select(kind => kind.MaxBy(tool => tool.Speed)!)];
}
