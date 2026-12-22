using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>An open chest as the menu shows it.</summary>
/// <param name="Move">Moves an amount of a block: positive into the chest, negative into the inventory.</param>
/// <param name="Furnace">Set when it is a furnace.</param>
public sealed record ChestView(Inventory Contents, Action<ushort, int> Move, FurnaceView? Furnace = null);

/// <summary>An open chest beside the player's inventory; each row has buttons that move one or all of a block to the other side.</summary>
internal sealed class ChestMenu(HudState hud, BlockRegistry registry, HotbarIcons icons, KeyBindings bindings) : IUiElement
{
    private const float ColumnWidth = 320;

    public void Draw(Context ctx)
    {
        if (hud.Chest is not { } chest || hud.Inventory is not { } inventory) return;
        new Egui.Containers.Area("Chest")
            // Held at the top, so the buttons stay under the mouse while the lists get longer and shorter.
            .Anchor(Align2.CenterTop, new EVec2(0, 60))
            .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.FromBlackAlpha(220), InnerMargin = Margin.Same(14) }
                .Show(ui, menu =>
                {
                    menu.SetWidth(2 * ColumnWidth);
                    menu.Label(T("crafting.hint", KeyNames.List([.. bindings.For(Actions.ToggleCrafting), .. bindings.For(Actions.Close)])));
                    menu.Separator();
                    menu.Columns(2, sides =>
                    {
                        Side(ctx, sides[0], T("chest.title"), chest.Contents, T("chest.empty"), T("chest.take"), T("chest.take_all"), (block, amount) => chest.Move(block, -amount));
                        Side(ctx, sides[1], T("chest.inventory"), inventory, T("chest.nothing_carried"), T("chest.put"), T("chest.put_all"), chest.Move);
                    });
                }));
    }

    private void Side(Context ctx, Ui side, string title, Inventory from, string empty, string one, string all, Action<ushort, int> move)
    {
        side.Heading(title);
        Egui.Containers.ScrollArea.Vertical.MaxHeight(ctx.ContentRect.Height * 0.55f).Show(side, list =>
        {
            var items = from.Items;
            if (items.Count == 0) list.ColoredLabel(Color32.FromGray(150), empty);
            foreach (var (block, count) in items)
                list.Horizontal(row =>
                {
                    // The buttons come first so they all line up.
                    if (row.Button(one).Clicked) move(block, 1);
                    if (row.Button(all).Clicked) move(block, count);
                    var (rect, _) = row.AllocateExactSize(new EVec2(HotbarIcons.Size, HotbarIcons.Size), Sense.Hover);
                    if (icons.Get(ctx, registry, block) is { } icon)
                        row.Painter.Image(icon, rect, Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)), Color32.White);
                    row.Label($"{count}× {registry.GetDisplayName(block)}");
                });
        });
    }
}
