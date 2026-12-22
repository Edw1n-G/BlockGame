using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>Crafting menu (while walking): one row per recipe with its result, what it uses and a craft button.</summary>
internal sealed class CraftingMenu(HudState hud, BlockRegistry registry, HotbarIcons icons, KeyBindings bindings) : IUiElement
{
    public void Draw(Context ctx)
    {
        var inventory = hud.Inventory;
        new Egui.Containers.Area("Crafting")
            .Anchor(Align2.CenterCenter, new EVec2(0, -40))
            .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.FromBlackAlpha(220), InnerMargin = Margin.Same(14) }
                .Show(ui, menu =>
                {
                    menu.Heading(T("crafting.title"));
                    menu.Label(T("crafting.hint", KeyNames.List([.. bindings.For(Actions.ToggleCrafting), .. bindings.For(Actions.Close)])));
                    menu.Separator();
                    // More recipes than fit on a small window: the list scrolls, the heading stays.
                    Egui.Containers.ScrollArea.Vertical.MaxHeight(ctx.ContentRect.Height * 0.6f).Show(menu, list =>
                    {
                        foreach (var recipe in hud.Recipes)
                        {
                            bool can = inventory != null && Crafting.CanCraft(inventory, recipe);
                            list.Horizontal(row =>
                            {
                                // The button comes first so all buttons line up; greyed out when something is missing.
                                row.AddEnabledUi(can, button =>
                                {
                                    if (button.Button(T("crafting.title")).Clicked) Crafting.TryCraft(inventory!, recipe);
                                });
                                var (rect, _) = row.AllocateExactSize(new EVec2(HotbarIcons.Size, HotbarIcons.Size), Sense.Hover);
                                if (icons.Get(ctx, registry, recipe.Output) is { } icon)
                                    row.Painter.Image(icon, rect, Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)),
                                        can ? Color32.White : Color32.FromRgbaUnmultiplied(255, 255, 255, 90));
                                row.Vertical(text =>
                                {
                                    text.ColoredLabel(can ? Color32.White : Color32.FromGray(150), $"{recipe.Count}× {BlockLabel(recipe.Output)}");
                                    var parts = recipe.Inputs.Select(input =>
                                        $"{input.Count}× {BlockLabel(input.Block)} ({inventory?.Count(input.Block) ?? 0})");
                                    text.ColoredLabel(Color32.FromGray(170), T("crafting.ingredients", string.Join(" + ", parts)));
                                });
                            });
                        }
                    });
                }));
    }

    private string BlockLabel(ushort id)
    {
        string name = registry.GetBlockName(id) ?? "?";
        int colon = name.IndexOf(':');
        return (colon >= 0 ? name[(colon + 1)..] : name).Replace('_', ' ');
    }
}
