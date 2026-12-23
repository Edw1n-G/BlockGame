using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>What the menu shows of an open furnace besides its contents.</summary>
/// <param name="State">Whether it burns, and how far it is when that is known (a server does not tell).</param>
public sealed record FurnaceView(Smelting Smelting, Func<(bool Burning, FurnaceFire? Fire)> State);

/// <summary>
/// An open furnace above the player's backpack and bar: what is to be melted, the fuel and what is done have slots of their
/// own. Stacks move like in a chest; the furnace itself sorts them and gives back what does not fit.
/// </summary>
internal sealed class FurnaceMenu(HudState hud, BlockRegistry registry, SlotPainter slots, ItemInfo info, KeyBindings bindings, HotbarActions hotbar) : IUiElement
{
    private const int SlotsPerGroup = 3;
    private const float GroupGap = 20;
    private static readonly Color32 Faint = Color32.FromGray(150), Flame = Color32.FromRgb(255, 150, 50);

    private readonly StackHand _hand = new(hud, slots, info, hotbar);

    public void Draw(Context ctx)
    {
        if (hud.Chest is not { Furnace: { } furnace } view || hud.Inventory is not { } inventory) return;
        var smelting = furnace.Smelting;
        var (burning, fire) = furnace.State();
        _hand.Begin(ctx, view.Contents);
        new Egui.Containers.Area("Furnace")
            .Anchor(Align2.CenterCenter, new EVec2(0, 0))
            .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.FromBlackAlpha(220), InnerMargin = Margin.Same(14) }
                .Show(ui, menu =>
                {
                    MenuHeading.Draw(menu, T("furnace.title"), T("inventory.hint"), bindings, Actions.ToggleInventory);
                    menu.ColoredLabel(burning ? Flame : Faint, !burning ? T("furnace.cold")
                        : fire is { } known ? T("furnace.burning_for", MathF.Ceiling(known.BurnSeconds)) : T("furnace.burning"));
                    menu.Horizontal(row =>
                    {
                        Group(ctx, row, T("furnace.input"), view, item => smelting.RecipeFor(item) != null, (ui, rect, item) =>
                        {
                            if (fire is { } f && f.Smelting == item && smelting.RecipeFor(item) is { } recipe) Progress(ui, rect, f.Progress / recipe.Seconds);
                        });
                        row.AddSpace(GroupGap);
                        Group(ctx, row, T("furnace.fuel"), view, item => smelting.FuelSeconds(item) > 0);
                        row.AddSpace(GroupGap);
                        Group(ctx, row, T("furnace.done"), view, item => !smelting.Accepts(item));
                    });
                    menu.ColoredLabel(Faint, string.Join("  ·  ", smelting.Recipes.Select(recipe =>
                        T("furnace.recipe", registry.GetDisplayName(recipe.Input), registry.GetDisplayName(recipe.Output)))));
                    menu.Separator();
                    menu.Horizontal(row => _hand.BackpackHeading(row, inventory));
                    ChestMenu.Rows(menu, "carried-slots", list => _hand.Backpack(ctx, list, inventory, view.Move));
                    menu.Separator();
                    _hand.Bar(ctx, menu, inventory, view.Move);
                }));
        _hand.End(ctx, inventory, view.Move);
    }

    // The stacks of one kind, filled up with empty slots to whole rows.
    private void Group(Context ctx, Ui row, string title, ChestView view, Func<ushort, bool> belongs, Action<Ui, Rect, ushort>? overlay = null) => row.Vertical(side =>
    {
        side.Label(title);
        var contents = view.Contents;
        var which = Enumerable.Range(0, contents.Slots.Count).Where(slot => contents.Slots[slot] is { IsEmpty: false } stack && belongs(stack.Item)).ToList();
        while (which.Count == 0 || which.Count % SlotsPerGroup != 0) which.Add(contents.Slots.Count);
        _hand.ChestSlots(ctx, side, contents, which, SlotsPerGroup, view.Move, overlay);
    });

    private static void Progress(Ui row, Rect slot, float done) =>
        row.Painter.Rect(Rect.FromMinSize(new EPos2(slot.Min.X + 2, slot.Max.Y - 5), new EVec2((slot.Width - 4) * Math.Clamp(done, 0, 1), 3)),
            CornerRadius.Same(0), Flame, new Stroke(0, Color32.Transparent), StrokeKind.Inside);
}
