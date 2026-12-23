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
        bool opened = frame > _lastFrame + 1;
        if (opened) _text = "";
        _lastFrame = frame;
        var field = row.Add(Egui.Widgets.TextEdit.Singleline(ref _text).HintText(T("controls.search")).DesiredWidth(Width));
        // It would still have the keyboard from last time, and the key that opened the menu would not close it.
        if (opened) field.SurrenderFocus();
    }
}
