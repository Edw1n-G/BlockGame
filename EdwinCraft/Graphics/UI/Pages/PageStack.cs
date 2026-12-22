using EdwinCraft.Input;
using Egui;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>The open pages; only the top one is drawn and gets input. Escape goes back one page.</summary>
public sealed class PageStack(InputManager input)
{
    private const float Margin = 12;
    private readonly Stack<IUiPage> _pages = new();

    public IUiPage? Current => _pages.TryPeek(out var page) ? page : null;

    public void Open(IUiPage page)
    {
        _pages.Push(page);
        input.RawInput = OnInput;
    }

    public void Close()
    {
        if (!_pages.TryPop(out var page)) return;
        if (_pages.Count == 0) input.RawInput = null;
        page.Closed();
    }

    /// <summary>Closes every page; call when the state that owns the stack ends.</summary>
    public void CloseAll()
    {
        while (_pages.Count > 0) Close();
    }

    /// <summary>Draws the top page over the whole window; false when none is open.</summary>
    public bool Draw(Context ctx)
    {
        if (Current is not { } page) return false;
        bool close = false;
        var screen = ctx.ContentRect;
        ctx.LayerPainter(new LayerId(Order.Background, new Id("page-background")))
            .RectFilled(screen, CornerRadius.Same(0), UiTheme.PageFill);
        var inner = screen.Shrink(Margin);
        new Egui.Containers.Area("page").FixedPos(inner.Min).Constrain(false).FadeIn(false).Show(ctx, ui =>
        {
            ui.SetWidth(inner.Width);
            ui.SetMaxHeight(inner.Height);
            page.Draw(ui, () => close = true);
        });
        if (close) Close();
        return true;
    }

    private void OnInput(InputButton button)
    {
        if (Current is not { } page) return;
        if (button != Silk.NET.Input.Key.Escape) page.Pressed(button);
        else if (!page.Back()) Close();
    }
}
