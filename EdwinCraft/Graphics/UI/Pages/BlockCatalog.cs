using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>The flying player's inventory: every block there is, above the bar. A click puts a block into the selected slot.</summary>
internal sealed class BlockCatalog(HudState hud, SlotPainter slots, ItemInfo info, KeyBindings bindings, HotbarActions hotbar) : IUiElement
{
    private readonly SearchField _search = new();

    public void Draw(Context ctx) => new Egui.Containers.Area("BlockCatalog")
        .Anchor(Align2.CenterCenter, new EVec2(0, -20))
        .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.FromBlackAlpha(220), InnerMargin = Margin.Same(14) }
            .Show(ui, menu =>
            {
                MenuHeading.Draw(menu, T("inventory.all_blocks"), T("inventory.hint_all"), bindings, Actions.ToggleInventory);
                _search.Draw(menu);
                var found = _search.IsEmpty ? hud.Choices : [.. hud.Choices.Where(block => info.Matches(block, _search.Text))];
                if (found.Count == 0) menu.ColoredLabel(UiTheme.WeakText, T("inventory.nothing_found"));
                Egui.Containers.ScrollArea.Vertical.MaxHeight(ctx.ContentRect.Height * 0.45f).Show(menu, list =>
                {
                    foreach (var blocks in found.Chunk(Inventory.RowSlots))
                        list.Horizontal(row =>
                        {
                            foreach (ushort block in blocks)
                                if (info.OnHover(slots.Draw(ctx, row, block, null, Sense.Click), block).Clicked) hotbar.ChooseBlock(block);
                        });
                });
                menu.Separator();
                menu.Label(T("inventory.bar"));
                menu.Horizontal(row =>
                {
                    foreach (var (key, block, _) in hud.Hotbar)
                        if (info.OnHover(slots.Draw(ctx, row, block, null, Sense.Click, key, key - 1 == hud.SelectedSlot), block).Clicked) hotbar.SelectSlot(key - 1);
                });
            }));
}
