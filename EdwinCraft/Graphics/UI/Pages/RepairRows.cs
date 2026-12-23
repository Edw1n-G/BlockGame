using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>The part of the crafting menu that makes worn tools like new: one row per worn tool, nothing at all without one.</summary>
internal sealed class RepairRows(HudState hud, BlockRegistry registry, HotbarIcons icons)
{
    /// <summary>Draws the rows of the tools that <paramref name="matches"/> lets through; returns whether there were any.</summary>
    public bool Draw(Context ctx, Ui list, bool onlyPossible, Func<ushort, bool> matches)
    {
        if (hud.Inventory is not { } inventory || hud.ToolWear is not { } wear) return false;
        bool any = false;
        // A list of its own, since a repair changes what it is made from.
        foreach (var repair in ToolRepair.For(registry.Tools, inventory, wear, hud.Recipes).ToArray())
        {
            if (!matches(repair.Tool.Id)) continue;
            bool atStation = repair.Station == 0 || hud.Stations.Contains(repair.Station);
            bool can = atStation && repair.CanDo(inventory);
            if (onlyPossible && !can) continue;
            any = true;
            Row(ctx, list, repair, inventory, wear, can, atStation);
        }
        if (any) list.Separator();
        return any;
    }

    private void Row(Context ctx, Ui list, ToolRepair repair, Inventory inventory, ToolWear wear, bool can, bool atStation) => list.Horizontal(row =>
    {
        row.AddEnabledUi(can, button =>
        {
            if (button.Button(T("crafting.repair")).Clicked) repair.TryDo(inventory, wear);
        });
        var (rect, _) = row.AllocateExactSize(new EVec2(HotbarIcons.Size, HotbarIcons.Size), Sense.Hover);
        if (icons.Get(ctx, registry, repair.Tool.Id) is { } icon)
            row.Painter.Image(icon, rect, Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)), Color32.White);
        row.Vertical(text =>
        {
            // A tool that still works has more than nothing left.
            text.Label(T("crafting.repair_left", registry.GetDisplayName(repair.Tool.Id), Math.Max(1, (int)MathF.Round(wear.Left(repair.Tool) * 100))));
            CraftingMenu.Ingredients(text, registry, inventory, repair.Inputs, atStation ? (ushort)0 : repair.Station);
        });
    });
}
