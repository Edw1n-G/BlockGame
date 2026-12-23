using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>Crafting menu (while walking): one row per recipe with its result, what it uses and a craft button.</summary>
internal sealed class CraftingMenu(HudState hud, BlockRegistry registry, HotbarIcons icons, KeyBindings bindings) : IUiElement
{
    private readonly RecipeRow _row = new(registry, icons);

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
                        foreach (var recipe in hud.Recipes) _row.Draw(ctx, list, inventory, recipe, T("crafting.title"), "crafting.ingredients");
                    });
                }));
    }
}
