using EdwinCraft.Core.Blocks;

namespace EdwinCraft.Graphics.UI.Pages;

internal static class ItemTexts
{
    /// <summary>What lists call a block or item: its name without the pack it comes from.</summary>
    public static string Label(BlockRegistry registry, ushort id)
    {
        string name = registry.GetBlockName(id) ?? "?";
        int colon = name.IndexOf(':');
        return (colon >= 0 ? name[(colon + 1)..] : name).Replace('_', ' ');
    }
}
