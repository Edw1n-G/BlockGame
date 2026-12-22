using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>What the menu shows of an open furnace besides its contents.</summary>
/// <param name="State">Whether it burns, and how far it is when that is known (a server does not tell).</param>
public sealed record FurnaceView(Smelting Smelting, Func<(bool Burning, FurnaceFire? Fire)> State);

/// <summary>An open furnace: what is to be melted, the fuel and what is done, beside what the player carries that fits into it.</summary>
internal sealed class FurnaceMenu(HudState hud, BlockRegistry registry, HotbarIcons icons, KeyBindings bindings) : IUiElement
{
    private const float ColumnWidth = 320;
    private static readonly Color32 Faint = Color32.FromGray(150), Flame = Color32.FromRgb(255, 150, 50);

    public void Draw(Context ctx)
    {
        if (hud.Chest is not { Furnace: { } furnace } view || hud.Inventory is not { } inventory) return;
        var smelting = furnace.Smelting;
        var (burning, fire) = furnace.State();
        new Egui.Containers.Area("Furnace")
            .Anchor(Align2.CenterTop, new EVec2(0, 60))
            .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.FromBlackAlpha(220), InnerMargin = Margin.Same(14) }
                .Show(ui, menu =>
                {
                    menu.SetWidth(2 * ColumnWidth);
                    menu.Label(T("crafting.hint", KeyNames.List([.. bindings.For(Actions.ToggleCrafting), .. bindings.For(Actions.Close)])));
                    menu.Separator();
                    menu.Columns(2, sides =>
                    {
                        var left = sides[0];
                        left.Heading(T("furnace.title"));
                        left.ColoredLabel(burning ? Flame : Faint, !burning ? T("furnace.cold")
                            : fire is { } known ? T("furnace.burning_for", MathF.Ceiling(known.BurnSeconds)) : T("furnace.burning"));
                        var items = view.Contents.Items;
                        Group(ctx, left, T("furnace.input"), items.Where(i => smelting.RecipeFor(i.Block) != null), (block, n) => view.Move(block, -n),
                            block => fire is { } f && f.Smelting == block && smelting.RecipeFor(block) is { } recipe ? f.Progress / recipe.Seconds : null);
                        Group(ctx, left, T("furnace.fuel"), items.Where(i => smelting.FuelSeconds(i.Block) > 0), (block, n) => view.Move(block, -n));
                        Group(ctx, left, T("furnace.done"), items.Where(i => !smelting.Accepts(i.Block)), (block, n) => view.Move(block, -n));

                        var right = sides[1];
                        right.Heading(T("chest.inventory"));
                        var fitting = inventory.Items.Where(i => smelting.Accepts(i.Block)).ToList();
                        if (fitting.Count == 0) right.ColoredLabel(Faint, T("furnace.nothing_to_put"));
                        Egui.Containers.ScrollArea.Vertical.MaxHeight(ctx.ContentRect.Height * 0.4f).Show(right, list =>
                        {
                            foreach (var (block, count) in fitting) Row(ctx, list, block, count, T("furnace.put"), T("furnace.put_all"), (b, n) => view.Move(b, n), null);
                        });
                        right.Separator();
                        foreach (var recipe in smelting.Recipes)
                            right.ColoredLabel(Faint, T("furnace.recipe", registry.GetDisplayName(recipe.Input), registry.GetDisplayName(recipe.Output)));
                    });
                }));
    }

    private void Group(Context ctx, Ui side, string title, IEnumerable<(ushort Block, int Count)> items, Action<ushort, int> take,
        Func<ushort, float?>? progress = null)
    {
        side.Separator();
        side.Label(title);
        bool any = false;
        foreach (var (block, count) in items)
        {
            any = true;
            Row(ctx, side, block, count, T("furnace.take"), T("furnace.take_all"), take, progress?.Invoke(block));
        }
        if (!any) side.ColoredLabel(Faint, "–");
    }

    private void Row(Context ctx, Ui list, ushort block, int count, string one, string all, Action<ushort, int> move, float? progress) =>
        list.Horizontal(row =>
        {
            // The buttons come first so they all line up.
            if (row.Button(one).Clicked) move(block, 1);
            if (row.Button(all).Clicked) move(block, count);
            var (rect, _) = row.AllocateExactSize(new EVec2(HotbarIcons.Size, HotbarIcons.Size), Sense.Hover);
            if (icons.Get(ctx, registry, block) is { } icon)
                row.Painter.Image(icon, rect, Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)), Color32.White);
            if (progress is { } done)
                row.Painter.Rect(Rect.FromMinSize(new EPos2(rect.Min.X, rect.Max.Y - 4), new EVec2(rect.Width * Math.Clamp(done, 0, 1), 4)),
                    CornerRadius.Same(0), Flame, new Stroke(0, Color32.Transparent), StrokeKind.Inside);
            row.Label($"{count}× {registry.GetDisplayName(block)}");
        });
}
