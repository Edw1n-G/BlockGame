using EdwinCraft.Core.Settings;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>The pause menu. What its buttons do belongs to the game and comes in as callbacks.</summary>
public sealed class PauseMenu(HudState hud, GameSettings settings) : IUiElement
{
    public Action? Resume { get; init; }
    public Action? ReturnToMenu { get; init; }
    /// <summary>Switches the terrain back to the world graph after live Node Editor trees.</summary>
    public Action? ShowWorldGraph { get; init; }
    /// <summary>Opens the controls page.</summary>
    public Action? OpenControls { get; init; }
    /// <summary>Opens the settings page.</summary>
    public Action? OpenSettings { get; init; }
    /// <summary>Opens the page with goals and statistics.</summary>
    public Action? OpenGoals { get; init; }
    /// <summary>Opens the list of places.</summary>
    public Action? OpenPlaces { get; init; }
    public Action? Quit { get; init; }
    /// <summary>Teleports to typed coordinates; returns false when they cannot be read.</summary>
    public Func<string, bool>? Teleport { get; init; }
    /// <summary>Changes how much the world hurts; null when that is not this player's choice.</summary>
    public Action<Difficulty>? SetDifficulty { get; init; }
    private string _teleportText = "";
    private bool _teleportFailed;

    /// <summary>Makes the last live Node Editor tree the world graph for the next start.</summary>
    public Action? KeepLiveTreeAsWorldGraph { get; init; }

    public void Draw(Context ctx)
    {
        new Egui.Containers.Area("PauseMenu")
            .Anchor(Align2.CenterCenter, new EVec2(0, 0))
            .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.FromBlackAlpha(220), InnerMargin = Margin.Same(16) }
                .Show(ui, menu =>
                {
                    menu.Heading(T("pause.title"));
                    if (menu.Button(T("pause.resume")).Clicked) Resume?.Invoke();
                    if (menu.Button(T("pause.main_menu")).Clicked) ReturnToMenu?.Invoke();
                    if (menu.Button(T("pause.quit")).Clicked) Quit?.Invoke();
                    menu.Separator();
                    if (menu.Button(T("pause.goals")).Clicked) OpenGoals?.Invoke();
                    if (menu.Button(T("pause.places")).Clicked) OpenPlaces?.Invoke();
                    if (menu.Button(T("menu.settings")).Clicked) OpenSettings?.Invoke();
                    if (menu.Button(T("pause.controls")).Clicked) OpenControls?.Invoke();
                    if (SetDifficulty != null)
                    {
                        menu.Separator();
                        var difficulty = settings.Difficulty;
                        if (WorldRules.DrawDifficulty(menu, ref difficulty)) SetDifficulty(difficulty);
                    }
                    if (Teleport != null)
                    {
                        menu.Separator();
                        menu.Label(T("pause.teleport"));
                        menu.Horizontal(row =>
                        {
                            if (row.TextEditSingleline(ref _teleportText).Changed) _teleportFailed = false;
                            if (row.Button(T("pause.teleport.go")).Clicked) _teleportFailed = !Teleport(_teleportText);
                        });
                        if (_teleportFailed) menu.ColoredLabel(Color32.FromRgb(255, 120, 120), T("pause.teleport.invalid"));
                    }
                    if (hud.LiveTree is { } liveTree)
                    {
                        menu.Separator();
                        if (hud.ShowingWorldGraph)
                            menu.Label(T("pause.live.showing_world_graph"));
                        else if (liveTree != settings.Worldtype && menu.Button(T("pause.live.show_world_graph")).Clicked)
                            ShowWorldGraph?.Invoke();
                        if (liveTree == settings.Worldtype)
                            menu.Label(T("pause.live.kept"));
                        else if (menu.Button(T("pause.live.keep")).Clicked)
                            KeepLiveTreeAsWorldGraph?.Invoke();
                    }
                }));
    }
}
