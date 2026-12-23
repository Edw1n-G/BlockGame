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
    /// <summary>Room for the hotbar and the hearts below.</summary>
    private const float FromBottom = 140;

    public void Draw(Context ctx)
    {
        if (hud.Chat is not { } chat) return;
        var lines = chat.Lines.Skip(chat.Lines.Count - (chat.IsOpen ? LinesOpen : LinesClosed))
            .Where(l => chat.IsOpen || l.Age < SecondsShown).ToList();
        if (lines.Count == 0 && !chat.IsOpen) return;
        // Above the debug windows, which are on this side too.
        new Egui.Containers.Area("chat").Anchor(Align2.LeftBottom, new EVec2(12, -FromBottom)).Order(Order.Foreground).Interactable(chat.IsOpen)
            .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.FromBlackAlpha(chat.IsOpen ? (byte)200 : (byte)110), InnerMargin = Margin.Same(6) }
                .Show(ui, box =>
                {
                    box.SetMaxWidth(Width);
                    foreach (var line in lines)
                    {
                        byte alpha = chat.IsOpen ? (byte)255 : (byte)(255 * Math.Clamp((SecondsShown - line.Age) / FadeSeconds, 0, 1));
                        if (line.Name is { } name) box.ColoredLabel(Color32.FromRgbaUnmultiplied(240, 240, 240, alpha), $"{name}: {line.Text}");
                        else box.ColoredLabel(Color32.FromRgbaUnmultiplied(235, 225, 170, alpha), line.Text);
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
