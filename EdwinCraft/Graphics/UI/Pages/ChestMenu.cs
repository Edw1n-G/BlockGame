using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>An open chest as the menu shows it.</summary>
/// <param name="Furnace">Set when it is a furnace.</param>
public sealed record ChestView(Inventory Contents, ChestMove Move, FurnaceView? Furnace = null);

/// <summary>An open chest above the player's backpack and bar; stacks move between them like inside the inventory.</summary>
internal sealed class ChestMenu(HudState hud, SlotPainter slots, ItemInfo info, KeyBindings bindings, HotbarActions hotbar) : IUiElement
{
    /// <summary>Three rows of slots with the gaps between them; more scroll.</summary>
    private const float ThreeRows = 3 * SlotPainter.Size + 12;

    private readonly StackHand _hand = new(hud, slots, info, hotbar);

    public void Draw(Context ctx)
    {
        if (hud.Chest is not { } chest || hud.Inventory is not { } inventory) return;
        _hand.Begin(ctx, chest.Contents);
        new Egui.Containers.Area("Chest")
            .Anchor(Align2.CenterCenter, new EVec2(0, 0))
            .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.FromBlackAlpha(220), InnerMargin = Margin.Same(14) }
                .Show(ui, menu =>
                {
                    MenuHeading.Draw(menu, T("chest.title"), T("inventory.hint"), bindings, Actions.ToggleInventory);
                    Rows(menu, "chest-slots", list => _hand.Chest(ctx, list, chest.Contents, chest.Move));
                    menu.Horizontal(row =>
                    {
                        if (row.Button(T("chest.take_everything")).Clicked)
                            foreach (var (block, count) in chest.Contents.Items) chest.Move(block, -count);
                        _hand.BackpackHeading(row, inventory);
                    });
                    Rows(menu, "carried-slots", list => _hand.Backpack(ctx, list, inventory, chest.Move));
                    menu.Separator();
                    _hand.Bar(ctx, menu, inventory, chest.Move);
                }));
        _hand.End(ctx, inventory, chest.Move);
    }

    /// <summary>Rows of slots of which three are seen at once.</summary>
    internal static void Rows(Ui menu, string id, Action<Ui> content) =>
        Egui.Containers.ScrollArea.Vertical.IdSalt(id).MaxHeight(ThreeRows).Show(menu, content);
}
