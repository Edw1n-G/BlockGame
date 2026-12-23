using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>Crafting menu (while walking): the worn tools to repair (<see cref="RepairRows"/>), then one row per recipe with its result, what it uses and buttons to make it once or as often as possible.</summary>
internal sealed class CraftingMenu(HudState hud, BlockRegistry registry, HotbarIcons icons, ItemInfo info, KeyBindings bindings) : IUiElement
{
    private static readonly Color32 Faint = Color32.FromGray(150);
    private const float Width = 420;
    private readonly RepairRows _repairs = new(hud, registry, icons);
    private readonly SearchField _search = new();
    private bool _onlyPossible;

    public void Draw(Context ctx)
    {
        var inventory = hud.Inventory;
        new Egui.Containers.Area("Crafting")
            .Anchor(Align2.CenterCenter, new EVec2(0, -40))
            .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.FromBlackAlpha(220), InnerMargin = Margin.Same(14) }
                .Show(ui, menu =>
                {
                    menu.SetWidth(Width);
                    menu.Heading(T("crafting.title"));
                    menu.Label(T("crafting.hint", KeyNames.List([.. bindings.For(Actions.ToggleCrafting), .. bindings.For(Actions.Close)])));
                    menu.Horizontal(row =>
                    {
                        _search.Draw(row);
                        row.Checkbox(ref _onlyPossible, T("crafting.only_possible"));
                    });
                    menu.Separator();
                    // More recipes than fit on a small window: the list scrolls, the heading stays. It keeps its size, so
                    // the search field does not move away while one types.
                    Egui.Containers.ScrollArea.Vertical.AutoShrink((false, false)).MaxHeight(ctx.ContentRect.Height * 0.5f).Show(menu, list =>
                    {
                        bool any = _repairs.Draw(ctx, list, _onlyPossible, Matches);
                        foreach (var recipe in hud.Recipes)
                        {
                            if (!_search.IsEmpty && !Found(recipe)) continue;
                            bool atStation = recipe.Station == 0 || hud.Stations.Contains(recipe.Station);
                            int most = inventory != null && atStation ? Crafting.MostCrafts(inventory, recipe) : 0;
                            if (_onlyPossible && most == 0) continue;
                            any = true;
                            Row(ctx, list, recipe, inventory, most, atStation);
                        }
                        if (!any) list.ColoredLabel(Faint, _search.IsEmpty ? T("crafting.nothing_possible") : T("inventory.nothing_found"));
                    });
                }));
    }

    /// <summary>A recipe is found by what it makes and by what it uses.</summary>
    private bool Found(Recipe recipe) =>
        Matches(recipe.Output) || recipe.Inputs.Any(input => Matches(input.Block));

    private bool Matches(ushort block) => info.Matches(block, _search.Text);

    private void Row(Context ctx, Ui list, Recipe recipe, Inventory? inventory, int most, bool atStation) => list.Horizontal(row =>
    {
        bool can = most > 0;
        // The buttons come first so they all line up; greyed out when something is missing.
        row.AddEnabledUi(can, button =>
        {
            if (button.Button(T("crafting.title")).Clicked) Crafting.TryCraft(inventory!, recipe);
        });
        row.AddEnabledUi(most > 1, button =>
        {
            if (button.Button(T("crafting.all")).Clicked)
                for (int i = 0; i < most; i++) Crafting.TryCraft(inventory!, recipe);
        });
        var (rect, icon) = row.AllocateExactSize(new EVec2(HotbarIcons.Size, HotbarIcons.Size), Sense.Hover);
        info.OnHover(icon, recipe.Output);
        if (icons.Get(ctx, registry, recipe.Output) is { } picture)
            row.Painter.Image(picture, rect, Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)),
                can ? Color32.White : Color32.FromRgbaUnmultiplied(255, 255, 255, 90));
        row.Vertical(text =>
        {
            text.ColoredLabel(can ? Color32.White : Faint, $"{recipe.Count}× {registry.GetDisplayName(recipe.Output)}");
            Ingredients(text, registry, inventory, recipe.Inputs, atStation ? (ushort)0 : recipe.Station);
        });
    });

    /// <summary>What something is made from and how much of it is carried, and the block that is missing nearby (0: none).</summary>
    internal static void Ingredients(Ui text, BlockRegistry registry, Inventory? inventory, IEnumerable<(ushort Block, int Count)> inputs, ushort missingStation)
    {
        var parts = inputs.Select(input => $"{input.Count}× {registry.GetDisplayName(input.Block)} ({inventory?.Count(input.Block) ?? 0})");
        text.ColoredLabel(Color32.FromGray(170), T("crafting.ingredients", string.Join(" + ", parts)));
        if (missingStation != 0) text.ColoredLabel(Color32.FromRgb(230, 170, 90), T("crafting.needs_station", registry.GetDisplayName(missingStation)));
    }
}
