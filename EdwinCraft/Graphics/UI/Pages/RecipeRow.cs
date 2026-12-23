using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>One line of a list of recipes or trades: a button, what one gets, and what it uses up beside what one has.</summary>
internal sealed class RecipeRow(BlockRegistry registry, HotbarIcons icons)
{
    /// <summary>Draws it; true when the button was pressed and the player got the output.</summary>
    /// <param name="inventory">What the player carries; null while flying, when nothing can be made.</param>
    /// <param name="usesKey">Text around the list of what it uses up.</param>
    public bool Draw(Context ctx, Ui list, Inventory? inventory, Recipe recipe, string buttonText, string usesKey)
    {
        bool done = false;
        bool can = inventory != null && Crafting.CanCraft(inventory, recipe);
        list.Horizontal(row =>
        {
            // The button comes first so all buttons line up; greyed out when something is missing.
            row.AddEnabledUi(can, button =>
            {
                if (button.Button(buttonText).Clicked) done = Crafting.TryCraft(inventory!, recipe);
            });
            var (rect, _) = row.AllocateExactSize(new EVec2(HotbarIcons.Size, HotbarIcons.Size), Sense.Hover);
            if (icons.Get(ctx, registry, recipe.Output) is { } icon)
                row.Painter.Image(icon, rect, Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)),
                    can ? Color32.White : Color32.FromRgbaUnmultiplied(255, 255, 255, 90));
            row.Vertical(text =>
            {
                text.ColoredLabel(can ? Color32.White : Color32.FromGray(150), $"{recipe.Count}× {BlockLabel(recipe.Output)}");
                var parts = recipe.Inputs.Select(input => $"{input.Count}× {BlockLabel(input.Block)} ({inventory?.Count(input.Block) ?? 0})");
                text.ColoredLabel(Color32.FromGray(170), T(usesKey, string.Join(" + ", parts)));
            });
        });
        return done;
    }

    private string BlockLabel(ushort id)
    {
        string name = registry.GetBlockName(id) ?? "?";
        int colon = name.IndexOf(':');
        return (colon >= 0 ? name[(colon + 1)..] : name).Replace('_', ' ');
    }
}
