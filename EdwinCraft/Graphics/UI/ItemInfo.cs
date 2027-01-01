using System.Globalization;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Player;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI;

/// <summary>What the menus tell about an item under the mouse: its name and what it is good for.</summary>
internal sealed class ItemInfo(BlockRegistry registry, HudState hud)
{
    /// <summary>What the item is good for, one line each; empty for a plain block that no tool breaks faster.</summary>
    public IReadOnlyList<string> Lines(ushort item)
    {
        var lines = new List<string>();
        if (registry.Tools.FirstOrDefault(tool => tool.Id == item) is { } own)
        {
            lines.Add(T(KeyFor("item.tool", own.Kind), own.Speed));
            if (own.Uses > 0) lines.Add(T("item.uses", Math.Max(1, (int)MathF.Round(own.Uses * (hud.ToolWear?.Left(own) ?? 1))), own.Uses));
        }
        if (registry.GetFood(item) is > 0 and var food) lines.Add(T("item.food", food / 2));
        if (registry.GetFuel(item) is > 0 and var fuel) lines.Add(T("item.fuel", fuel));
        if (registry.Tools.FirstOrDefault(tool => registry.HasTag(item, tool.MineableTag)) is { } helps)
            lines.Add(Toolbox.Needed(item, registry) is { } needed ? T("item.needs_tool", registry.GetDisplayName(needed.Id)) : T(KeyFor("item.mined_with", helps.Kind)));
        if (registry.GetBlockName(item) is { } name && All.ContainsKey($"item.hint.{name}")) lines.Add(T($"item.hint.{name}"));
        return lines;
    }

    /// <summary>Shows the name and the <see cref="Lines"/> while the mouse is over a slot; returns the response for chaining.</summary>
    public Response OnHover(Response response, ushort item) => item == 0 ? response : response.OnHoverUi(tip => Describe(tip, item));

    /// <summary>The name and the <see cref="Lines"/> of an item, one below the other.</summary>
    public void Describe(Ui ui, ushort item)
    {
        ui.ColoredLabel(UiTheme.Text, registry.GetDisplayName(item));
        foreach (string line in Lines(item)) ui.ColoredLabel(UiTheme.WeakText, line);
    }

    /// <summary>Whether the item's name has every word of the search in it, whatever the case and the accents.</summary>
    public bool Matches(ushort item, string search) => item != 0 && Matches(registry.GetDisplayName(item), search);

    internal static bool Matches(string name, string search) => search.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
        CultureInfo.InvariantCulture.CompareInfo.IndexOf(name, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);

    // A mod's own kind of tool has no text of its own.
    private static string KeyFor(string key, string kind) => All.ContainsKey($"{key}.{kind}") ? $"{key}.{kind}" : key;
}
