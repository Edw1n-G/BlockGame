using System.Diagnostics;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Graphics.UI.Pages;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.MainMenu;

/// <summary>Shown before a new world starts: calculates its planet in the background and shows the map as it grows.</summary>
internal sealed class PlanetPage : IUiPage
{
    private const float BarHeight = 14, LineHeight = 30, LongestSide = 900;

    private readonly Action _enter;
    private readonly CancellationTokenSource _cancel = new();
    private readonly Task _work;
    private readonly Stopwatch _time = Stopwatch.StartNew();
    // Written by the calculation, read by the page: each a whole object that never changes.
    private volatile PlanetProgress _progress = new(PlanetStage.Continents, 0, null);
    private volatile PlanetPicture? _latest;
    private PlanetPicture? _shown;
    private TextureHandle? _texture;

    public PlanetPage(PlanetStore store, Action enter)
    {
        _enter = enter;
        _work = Task.Run(() =>
        {
            store.Make(progress =>
            {
                _progress = progress;
                if (progress.Picture != null) _latest = progress.Picture;
            }, _cancel.Token);
            _time.Stop();
        });
    }

    public void Draw(Ui ui, Action close)
    {
        ui.Horizontal(row =>
        {
            row.Heading(T("planet.title"));
            if (row.Button(T("controls.back")).Clicked) close();
            if (_work.IsCompletedSuccessfully && row.Button(T("planet.enter")).Clicked) _enter();
        });
        if (_work.Exception?.InnerException is { } problem)
        {
            ui.ColoredLabel(UiTheme.Bad, T("planet.failed", problem.Message));
            return;
        }
        ui.Label(_work.IsCompleted ? T("planet.done", (int)Math.Ceiling(_time.Elapsed.TotalSeconds)) : NameOf(_progress.Stage));
        DrawBar(ui, _progress.Done);
        if (_work.IsCompleted)
        {
            ui.ColoredLabel(UiTheme.Info, T("planet.preview"));
            ui.ColoredLabel(UiTheme.WeakText, T("planet.legend"));
        }
        DrawPicture(ui);
    }

    private static string NameOf(PlanetStage stage) => stage switch
    {
        PlanetStage.Continents => T("planet.stage.continents"),
        PlanetStage.Mountains => T("planet.stage.mountains"),
        PlanetStage.Rivers => T("planet.stage.rivers"),
        PlanetStage.Climate => T("planet.stage.climate"),
        PlanetStage.Places => T("planet.stage.places"),
        _ => T("planet.stage.roads")
    };

    private static void DrawBar(Ui ui, float done)
    {
        var (rect, _) = ui.AllocateExactSize(new EVec2(MathF.Min(ui.AvailableSize.X, LongestSide), BarHeight), Sense.Hover);
        ui.Painter.Rect(rect, CornerRadius.Same(0), UiTheme.Shade, new Stroke(1, UiTheme.PanelBorder), StrokeKind.Outside);
        ui.Painter.Rect(Rect.FromMinSize(rect.Min, new EVec2(rect.Width * done, BarHeight)), CornerRadius.Same(0), UiTheme.Accent, new Stroke(0, UiTheme.Accent), StrokeKind.Inside);
    }

    private void DrawPicture(Ui ui)
    {
        if (_latest is not { } picture) return;
        if (picture != _shown)
        {
            _shown = picture;
            var image = new ImageData.Color(ColorImage.FromRgbaUnmultiplied(new((nuint)picture.Size, (nuint)picture.Size), [.. picture.Rgba]));
            if (_texture is { } texture) texture.Set(image, TextureOptions.Linear);
            else _texture = ui.Ctx.LoadTexture("planet", image, TextureOptions.Linear);
        }
        float side = MathF.Min(LongestSide, MathF.Min(ui.AvailableSize.X, ui.AvailableSize.Y - LineHeight));
        if (side < 1) return;
        var (rect, _) = ui.AllocateExactSize(new EVec2(side, side), Sense.Hover);
        ui.Painter.Image(Egui.Load.SizedTexture.FromHandle(_texture!).Id, rect, Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)), Color32.White);
    }

    public void Pressed(Input.InputButton button) { }

    /// <summary>Leaving the page stops the calculation. The game may start only after that, or both would use all cores.</summary>
    public void Closed()
    {
        _cancel.Cancel();
        try { _work.Wait(); }
        catch (AggregateException) { } // Cancelled, or a failure that the page has shown.
        _cancel.Dispose();
    }
}
