using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using Egui;
using Key = Silk.NET.Input.Key;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>Shown to a player who died: why, how long they lived, and where they go on. Closing it is waking up again.</summary>
/// <param name="hasBed">Whether they wake up at a bed instead of the world's start.</param>
/// <param name="wakeUp">Called once the page is closed.</param>
internal sealed class DeathPage(DamageCause cause, double secondsAlive, bool hasBed, Action wakeUp, Action returnToMenu) : IUiPage
{
    private bool _confirmed;

    public void Draw(Ui ui, Action close)
    {
        if (_confirmed) close();
        ui.AddSpace(ui.AvailableHeight * 0.25f);
        ui.VerticalCentered(page =>
        {
            page.Label(new RichText(T("hud.died")).Font(UiTheme.TitleFont).Color(UiTheme.Title));
            page.AddSpace(6);
            page.ColoredLabel(UiTheme.Text, Reason(cause));
            page.ColoredLabel(UiTheme.WeakText, T("death.lived", GoalsPage.PlayTime(secondsAlive)));
            page.AddSpace(12);
            page.ColoredLabel(UiTheme.WeakText, hasBed ? T("death.at_bed") : T("death.at_start"));
            page.AddSpace(12);
            if (page.Button(T("death.wake_up")).Clicked) close();
            page.AddSpace(4);
            if (page.Button(T("pause.main_menu")).Clicked) returnToMenu();
        });
    }

    internal static string Reason(DamageCause cause) => cause switch
    {
        DamageCause.Fall => T("death.fall"),
        DamageCause.Drowning => T("death.drowning"),
        DamageCause.Burning => T("death.burning"),
        DamageCause.Hit => T("death.hit"),
        _ => T("death.other")
    };

    public void Pressed(InputButton button) => _confirmed |= button == Key.Enter || button == Key.KeypadEnter;

    /// <summary>Escape does not wake up by accident.</summary>
    public bool Back() => true;

    public void Closed() => wakeUp();
}
