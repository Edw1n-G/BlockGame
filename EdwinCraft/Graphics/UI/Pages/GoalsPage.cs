using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using Egui;
using Egui.Containers;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>What the player did in this world: numbers at the top, below them the goals with the next one marked.</summary>
/// <param name="closed">Called once the page is closed.</param>
internal sealed class GoalsPage(PlayerProgress progress, Inventory inventory, KeyBindings bindings, bool canFly, Action? closed = null) : IUiPage
{
    private const int Numbers = 6;
    private bool _toggled;

    public void Draw(Ui ui, Action close)
    {
        if (_toggled) close();
        ui.Horizontal(row =>
        {
            row.Heading(T("goals.title"));
            if (row.Button(T("controls.back")).Clicked) close();
        });
        ui.Separator();
        DrawNumbers(ui, progress.Stats);
        ui.AddSpace(8);
        ui.Label(T("goals.count", progress.Goals.Count(progress.IsReached), progress.Goals.Count));
        if (canFly) ui.ColoredLabel(UiTheme.WeakText, T("goals.walking", KeyNames.List(bindings.For(Actions.ToggleWalkMode))));
        ui.AddSpace(4);
        var next = progress.Next;
        ScrollArea.Vertical.AutoShrink((false, false)).Show(ui, list =>
        {
            foreach (var goal in progress.Goals) DrawGoal(list, goal, goal == next);
        });
    }

    private static void DrawNumbers(Ui ui, PlayerStats stats) => UiTheme.Panel().Show(ui, panel => panel.Horizontal(row =>
    {
        // Side by side whatever the window's width.
        float width = row.AvailableWidth / Numbers - row.Spacing.ItemSpacing.X;
        Number(row, width, T("stats.play_time"), PlayTime(stats.PlaySeconds));
        Number(row, width, T("stats.distance"), stats.Distance < 1000 ? T("stats.metres", stats.Distance) : T("stats.kilometres", stats.Distance / 1000));
        Number(row, width, T("stats.broken"), stats.BlocksBroken.ToString("N0", Culture));
        Number(row, width, T("stats.placed"), stats.BlocksPlaced.ToString("N0", Culture));
        Number(row, width, T("stats.eaten"), stats.Eaten.ToString("N0", Culture));
        Number(row, width, T("stats.deaths"), stats.Deaths.ToString("N0", Culture));
    }));

    private static void Number(Ui row, float width, string name, string value) => row.Vertical(cell =>
    {
        cell.SetWidth(width);
        cell.ColoredLabel(UiTheme.WeakText, name);
        cell.ColoredLabel(UiTheme.Text, value);
    });

    internal static string PlayTime(double seconds)
    {
        long minutes = (long)(seconds / 60);
        return minutes < 60 ? T("stats.minutes", minutes) : T("stats.hours", minutes / 60, minutes % 60);
    }

    private void DrawGoal(Ui list, Goal goal, bool isNext)
    {
        bool reached = progress.IsReached(goal);
        string title = T(goal.TitleKey);
        if (reached) title = T("goals.done", title);
        else if (goal.Kind == GoalKind.Have && goal.Count > 1) title = T("goals.carried", title, PlayerProgress.Carried(goal, inventory), goal.Count);
        list.ColoredLabel(reached ? UiTheme.Good : isNext ? UiTheme.Accent : UiTheme.Text, isNext ? T("goals.next", title) : title);
        if (!reached) list.ColoredLabel(UiTheme.WeakText, T(goal.HintKey));
        list.AddSpace(4);
    }

    /// <summary>The key that opened the page closes it, too.</summary>
    public void Pressed(InputButton button) => _toggled |= bindings.For(Actions.ToggleGoals).Any(chord => chord.Button == button);

    public void Closed() => closed?.Invoke();
}
