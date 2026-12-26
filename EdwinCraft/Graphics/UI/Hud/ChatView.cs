using EdwinCraft.Networking;
using EdwinCraft.Systems;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>The chat at the lower left: new lines for a few seconds, or the last ones and a text field while it is open.</summary>
internal sealed class ChatView(HudState hud) : IUiElement
{
    private const float Width = 420, SecondsShown = 10, FadeSeconds = 1.5f;
    private const int LinesClosed = 6, LinesOpen = 14;

    public void Draw(Context ctx)
    {
        if (hud.Chat is not { } chat) return;
        var lines = chat.Lines.Skip(chat.Lines.Count - (chat.IsOpen ? LinesOpen : LinesClosed))
            .Where(l => chat.IsOpen || l.Age < SecondsShown).ToList();
        if (lines.Count == 0 && !chat.IsOpen) return;
        // Above the debug windows, which are on this side too.
        new Egui.Containers.Area("chat").At(UiTheme.Look.Places.Chat).Order(Order.Foreground).Interactable(chat.IsOpen)
            .Show(ctx, ui => UiTheme.ShadeFrame(6, chat.IsOpen ? 1 : 0.6f)
                .Show(ui, box =>
                {
                    box.SetMaxWidth(Width);
                    foreach (var line in lines)
                    {
                        float opacity = chat.IsOpen ? 1 : (float)((SecondsShown - line.Age) / FadeSeconds);
                        if (line.Name is { } name) box.ColoredLabel(UiTheme.Faded(UiTheme.Text, opacity), $"{name}: {line.Text}");
                        else box.ColoredLabel(UiTheme.Faded(UiTheme.Accent, opacity), line.Text);
                    }
                    if (!chat.IsOpen) return;
                    string draft = chat.Draft;
                    var field = box.Add(Egui.Widgets.TextEdit.Singleline(ref draft).DesiredWidth(Width).HintText(T("chat.hint")));
                    chat.Draft = draft.Length > Protocol.MaxChatLength ? draft[..Protocol.MaxChatLength] : draft;
                    // Also after a click beside it: there is nothing else to type into.
                    if (!field.HasFocus) field.RequestFocus();
                    chat.AfterTyping();
                }));
    }
}
