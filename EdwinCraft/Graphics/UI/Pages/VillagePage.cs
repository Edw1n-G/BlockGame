using System.Numerics;
using EdwinCraft.Core.Societies;
using EdwinCraft.Input;
using Egui;
using Egui.Containers;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>
/// What a visitor learns in a settlement: its people, what its leader is after, the stores, who works at what, the fields,
/// what is known of the neighbours and what happened lately. Who is somewhere else is only told the way to the nearest.
/// </summary>
internal sealed class VillagePage : IUiPage
{
    private const float ColumnGap = 24;

    private readonly SocietyRules _rules;
    private readonly IReadOnlyList<Settlement> _all;
    private readonly SettlementView? _here;
    private readonly Settlement? _nearest;
    private readonly Vector3 _way;
    private readonly KeyBindings _bindings;
    private readonly News? _news;
    private bool _toggled;

    /// <param name="inside">Whether the player is in the nearest settlement.</param>
    /// <param name="way">From the player to its middle.</param>
    /// <param name="news">What had happened there when the player came back.</param>
    public VillagePage(SocietyRounds rounds, Settlement? nearest, bool inside, Vector3 way, News? news, KeyBindings bindings)
    {
        (_rules, _all, _nearest, _way, _news, _bindings) = (rounds.Rules, rounds.Settlements, nearest, way, news, bindings);
        if (inside) _here = nearest!.Look(_rules);
    }

    public void Draw(Ui ui, Action close)
    {
        if (_toggled) close();
        ui.Horizontal(row =>
        {
            row.Heading(_here == null ? T("village.title") : _nearest!.Name);
            if (row.Button(T("controls.back")).Clicked) close();
        });
        ui.Separator();
        if (_nearest == null) ui.Label(T("village.none"));
        else if (_here is not { } here) ui.Label(T("village.nearest", _nearest.Name, PlaceTexts.Describe(_way)));
        else ScrollArea.Vertical.AutoShrink((false, false)).Show(ui, all => DrawVillage(all, _nearest, here));
    }

    private void DrawVillage(Ui ui, Settlement place, SettlementView here)
    {
        var ledger = here.Ledger;
        ui.Label(T("village.people", T($"society.kind.{place.Kind.ToString().ToLowerInvariant()}"), MathF.Round(ledger.People), ledger.Housing));
        ui.ColoredLabel(UiTheme.WeakText, Named("leader", place.Leader.Id));
        float days = ledger.Stock[_rules.Food] / MathF.Max(1, ledger.People);
        ui.ColoredLabel(days < 1 ? UiTheme.Bad : days < 3 ? UiTheme.Accent : UiTheme.Good, T(here.Hungry ? "village.hungry" : "village.food_days", days));
        ui.Label(ledger.Project < 0 ? T("village.no_project")
            : T("village.project", Named("building", _rules.Buildings[ledger.Project].Id), 100 * (1 - ledger.WorkLeft / _rules.Buildings[ledger.Project].Effort)));
        if (_news != null) ui.ColoredLabel(UiTheme.Accent, NewsTexts.OnPage(_news, _rules));
        ui.AddSpace(8);
        ui.Horizontal(row =>
        {
            float width = row.AvailableWidth / 3 - ColumnGap;
            Column(row, width, "village.stores", list => DrawStores(list, ledger));
            Column(row, width, "village.jobs", list => DrawJobs(list, ledger));
            Column(row, width, "village.buildings", list => DrawBuildings(list, ledger));
        });
        ui.AddSpace(8);
        ui.Horizontal(row =>
        {
            float width = row.AvailableWidth / 3 - ColumnGap;
            Column(row, width, "village.fields", list => DrawFields(list, ledger));
            Column(row, width, "village.neighbours", list => DrawNeighbours(list, place, here));
            Column(row, width, "village.deeds", list => DrawDeeds(list, place, here));
        });
    }

    private static void Column(Ui row, float width, string title, Action<Ui> draw) => row.Vertical(cell =>
    {
        cell.SetWidth(width);
        cell.ColoredLabel(UiTheme.Heading, T(title));
        draw(cell);
    });

    private static string Named(string what, string id) => T($"society.{what}.{id}");

    private void DrawStores(Ui list, Ledger ledger)
    {
        for (int i = 0; i < _rules.Goods.Count; i++)
        {
            bool scarce = ledger.Stock[i] < 0.5f * _rules.Goods[i].NeedOf(ledger.People);
            list.ColoredLabel(scarce ? UiTheme.Bad : UiTheme.Text, T("village.stock", Named("good", _rules.Goods[i].Id), ledger.Stock[i], ledger.RoomOf(i)));
        }
        for (int quality = _rules.Tools.Count - 1; quality >= 0; quality--)
        {
            float count = 0;
            for (int kind = 0; kind < _rules.ToolKinds.Count; kind++) count += ledger.ToolsOf(kind, quality);
            if (count >= 1) list.Label(T("village.tools", Named("tool", _rules.Tools[quality].Id), count));
        }
    }

    private void DrawJobs(Ui list, Ledger ledger)
    {
        for (int i = 0; i < _rules.Jobs.Count; i++)
            if (ledger.Workers * ledger.Shares[i] is >= 0.5f and var people) list.Label(T("village.count", Named("job", _rules.Jobs[i].Id), people));
    }

    private void DrawBuildings(Ui list, Ledger ledger)
    {
        for (int i = 0; i < _rules.Buildings.Count; i++)
            if (ledger.Built[i] > 0) list.Label(T("village.count", Named("building", _rules.Buildings[i].Id), ledger.Built[i]));
    }

    private void DrawFields(Ui list, Ledger ledger)
    {
        bool any = false;
        for (int crop = 0; crop < _rules.Crops.Count; crop++)
        {
            float growing = 0, ripe = 0, next = float.MaxValue;
            foreach (var sowing in ledger.Sown)
            {
                if (sowing.Crop != crop) continue;
                if (sowing.Grown >= 1) ripe += sowing.Plots;
                else
                {
                    growing += sowing.Plots;
                    next = MathF.Min(next, (1 - sowing.Grown) * _rules.Crops[crop].Seconds / _rules.Buildings[sowing.Field].Field!.Pace);
                }
            }
            if (growing + ripe < 0.5f) continue;
            any = true;
            string name = Named("crop", _rules.Crops[crop].Id);
            if (growing >= 0.5f) list.Label(T("village.growing", name, growing, MathF.Ceiling(next / 60)));
            if (ripe >= 0.5f) list.ColoredLabel(UiTheme.Good, T("village.ripe", name, ripe));
        }
        if (!any) list.ColoredLabel(UiTheme.WeakText, T("village.fallow"));
    }

    private void DrawNeighbours(Ui list, Settlement place, SettlementView here)
    {
        bool any = false;
        for (int i = 0; i < place.Neighbours.Count; i++)
        {
            if (here.Beliefs[i].Last is not { } last) continue;
            any = true;
            list.Label(T("village.neighbour", _all[place.Neighbours[i].To].Name, MathF.Round(last.People), Ago(here.Round - last.Round)));
        }
        if (!any) list.ColoredLabel(UiTheme.WeakText, T("village.alone"));
    }

    private void DrawDeeds(Ui list, Settlement place, SettlementView here)
    {
        if (here.Deeds.Count == 0) list.ColoredLabel(UiTheme.WeakText, T("village.quiet"));
        for (int i = here.Deeds.Count - 1; i >= Math.Max(0, here.Deeds.Count - 10); i--)
        {
            var deed = here.Deeds[i];
            string text = deed.Kind switch
            {
                DeedKind.Built => T("village.deed.built", Named("building", _rules.Buildings[deed.What].Id)),
                DeedKind.FirstTrade => T("village.deed.first_trade", _all[place.Neighbours[deed.What].To].Name),
                DeedKind.Hunger => T("village.deed.hunger"),
                DeedKind.Grown => T("village.deed.grown", deed.What),
                DeedKind.NewTools => T("village.deed.new_tools", Named("tool", _rules.Tools[deed.What].Id)),
                _ => ""
            };
            list.ColoredLabel(deed.Kind == DeedKind.Hunger ? UiTheme.Bad : UiTheme.Text, T("village.deed", Ago(here.Round - deed.Round), text));
        }
    }

    // A round is an hour of the game's day.
    private static string Ago(int rounds) => rounds < 1 ? T("village.now")
        : rounds < SocietyRounds.RoundsPerDay ? T("village.hours_ago", rounds) : T("village.days_ago", rounds / SocietyRounds.RoundsPerDay);

    /// <summary>The key that opened the page closes it, too.</summary>
    public void Pressed(InputButton button) => _toggled |= _bindings.For(Actions.ToggleVillages).Any(chord => chord.Button == button);
}
