using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>A search field of an in-game menu; it is empty again when the menu is opened the next time.</summary>
internal sealed class SearchField
{
    private const float Width = 150;
    private string _text = "";
    private ulong _lastFrame;

    public string Text => _text.Trim();
    public bool IsEmpty => Text.Length == 0;

    public void Draw(Ui row)
    {
        ulong frame = row.Ctx.CumulativeFrameNr;
        if (frame > _lastFrame + 1) _text = "";
        _lastFrame = frame;
        row.Add(Egui.Widgets.TextEdit.Singleline(ref _text).HintText(T("controls.search")).DesiredWidth(Width));
    }
}
