using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Cartography;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>The player's map: look around on it, and draw on it by hand with the ink and the paints they carry.</summary>
/// <param name="carried">What the player carries; null when they have every paint.</param>
/// <param name="eye">Where the player is; <paramref name="front"/> is where they look.</param>
internal sealed class MapPage(MapPainter painter, BlockRegistry registry, Func<Inventory?> carried, Vector3 eye, Vector3 front, KeyBindings bindings) : IUiPage
{
    private enum Tool { Move, Paint, Rub }

    /// <summary>Points per cell.</summary>
    private static readonly float[] Zooms = [1, 2, 3, 4, 6, 8];
    private static readonly int[] Brushes = [1, 2, 4, 8];
    private const float WheelPerZoom = 40;

    private readonly PaintedMap _map = painter.Map;
    private Vector2 _center = CellOf(eye);
    private int _zoom = 2, _brush = 2, _paint;
    private Tool _tool;
    private float _wheel;
    private (int X, int Z)? _last;
    private TextureHandle? _picture;
    private (int Left, int Top, int Width, int Height, int Version) _shown;
    private bool _toggled;

    // In cells, but between them as well.
    private static Vector2 CellOf(Vector3 place) => new Vector2(place.X, place.Z) / PaintedMap.CellBlocks;

    public void Draw(Ui ui, Action close)
    {
        if (_toggled) close();
        ui.Horizontal(row =>
        {
            row.Heading(T("map.title"));
            if (row.Button(T("controls.back")).Clicked) close();
            bool itself = _map.DrawsItself;
            if (row.Checkbox(ref itself, T("map.draws_itself")).Changed) _map.DrawsItself = itself;
            if (row.Button("-").Clicked) Zoom(-1, _center);
            if (row.Button("+").Clicked) Zoom(1, _center);
            if (row.Button(T("map.to_me")).Clicked) _center = CellOf(eye);
        });
        ui.Horizontal(DrawTools);
        ui.ColoredLabel(UiTheme.WeakText, Hint());
        DrawMap(ui);
    }

    private string Hint()
    {
        if (_tool == Tool.Paint && painter.Left(_paint, carried()) <= 0) return T("map.paint_empty", registry.GetDisplayName(painter.Paints.All[_paint].Item));
        if (_map.DrawsItself && painter.Left(MapPaints.Ink, carried()) <= 0) return T("map.no_ink");
        return T("map.hint");
    }

    private void DrawTools(Ui row)
    {
        if (UiTheme.Choice(row, T("map.move"), _tool == Tool.Move)) _tool = Tool.Move;
        for (int paint = 0; paint < painter.Paints.All.Count; paint++) DrawPot(row, paint);
        if (UiTheme.Choice(row, T("map.rub"), _tool == Tool.Rub)) _tool = Tool.Rub;
        row.Label(T("map.brush"));
        foreach (int brush in Brushes)
            if (UiTheme.Choice(row, brush.ToString(Culture), _brush == brush)) _brush = brush;
    }

    // A dab of the paint with how many pots are left of it.
    private void DrawPot(Ui row, int paint)
    {
        ushort item = painter.Paints.All[paint].Item;
        float left = painter.Left(paint, carried());
        var (rect, response) = row.AllocateExactSize(new EVec2(34, 22), Sense.Click);
        bool chosen = _tool == Tool.Paint && _paint == paint;
        row.Painter.Rect(rect, CornerRadius.Same(0), UiTheme.Faded(ColorOf(paint), left > 0 ? 1 : 0.25f),
            new Stroke(chosen ? 3 : 1, chosen ? UiTheme.Accent : UiTheme.PanelBorder), StrokeKind.Inside);
        if (left > 0 && !float.IsInfinity(left))
            UiTheme.PaintText(row.Painter, rect.Center, Align2.CenterCenter, MathF.Ceiling(left).ToString(Culture), UiTheme.BodyFont, UiTheme.Text);
        response.OnHoverText(float.IsInfinity(left) ? registry.GetDisplayName(item) : T("map.pots", registry.GetDisplayName(item), left));
        if (response.Clicked) (_tool, _paint) = (Tool.Paint, paint);
    }

    private void DrawMap(Ui ui)
    {
        float frame = 3 * UiTheme.Look.Pixel;
        var (outer, _) = ui.AllocateExactSize(ui.AvailableSize, Sense.Hover);
        var paper = outer.Shrink(frame);
        if (paper.Width < 1 || paper.Height < 1) return;
        ui.Painter.Add(UiSkin.Framed(outer));
        var response = ui.Interact(paper, new Id("map-paper"), Sense.Drag);
        HandleMouse(ui, paper, response);

        float scale = Zooms[_zoom];
        var corner = Corner(paper);
        var (left, top) = ((int)MathF.Floor(corner.X), (int)MathF.Floor(corner.Y));
        var (width, height) = ((int)MathF.Ceiling(paper.Width / scale) + 1, (int)MathF.Ceiling(paper.Height / scale) + 1);
        Refresh(ui.Ctx, (left, top, width, height, _map.Version));
        var painter = ui.PainterAt(paper);
        painter.Image(Egui.Load.SizedTexture.FromHandle(_picture!).Id, Rect.FromMinSize(At(paper, new Vector2(left, top)), new EVec2(width * scale, height * scale)),
            Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)), Color32.White);
        DrawPlayer(painter, paper);
        painter.Text(new EPos2(paper.Center.X, paper.Min.Y + 4), Align2.CenterTop, PlaceTexts.Point(0), UiTheme.HeadingFont, ColorOf(MapPaints.Ink));
        if (_tool != Tool.Move && response.HoverPos is { } mouse) DrawBrush(painter, paper, mouse);
    }

    private void HandleMouse(Ui ui, Rect paper, Response response)
    {
        if (response.Hovered)
        {
            _wheel += ui.Input(input => input.SmoothScrollDelta).Y;
            int steps = (int)(_wheel / WheelPerZoom);
            _wheel -= steps * WheelPerZoom;
            if (steps != 0 && response.HoverPos is { } mouse) Zoom(Math.Sign(steps), PlaceAt(paper, mouse));
        }
        bool drawing = _tool != Tool.Move && response.DraggedBy(PointerButton.Primary);
        if (response.Dragged && !drawing) _center -= new Vector2(response.DragDelta.X, response.DragDelta.Y) / Zooms[_zoom];
        if (!drawing || response.InteractPointerPos is not { } pointer)
        {
            _last = null;
            return;
        }
        var place = PlaceAt(paper, pointer);
        var cell = ((int)MathF.Floor(place.X), (int)MathF.Floor(place.Y));
        painter.Stroke(_last ?? cell, cell, _brush, _tool == Tool.Rub ? null : _paint, carried());
        _last = cell;
    }

    /// <summary>Changes the zoom so that a place stays where it is on the screen.</summary>
    private void Zoom(int steps, Vector2 fixedPlace)
    {
        float before = Zooms[_zoom];
        _zoom = Math.Clamp(_zoom + steps, 0, Zooms.Length - 1);
        _center = fixedPlace + (_center - fixedPlace) * before / Zooms[_zoom];
    }

    private Vector2 Corner(Rect paper) => _center - new Vector2(paper.Width, paper.Height) / 2 / Zooms[_zoom];

    private Vector2 PlaceAt(Rect paper, EPos2 at) => Corner(paper) + new Vector2(at.X - paper.Min.X, at.Y - paper.Min.Y) / Zooms[_zoom];

    private EPos2 At(Rect paper, Vector2 place)
    {
        var from = (place - Corner(paper)) * Zooms[_zoom];
        return new EPos2(paper.Min.X + from.X, paper.Min.Y + from.Y);
    }

    private void Refresh(Context ctx, (int Left, int Top, int Width, int Height, int Version) wanted)
    {
        if (_picture != null && wanted == _shown) return; // Handing a picture to Egui is slow.
        _shown = wanted;
        var image = new ImageData.Color(ColorImage.FromRgbaUnmultiplied(new((nuint)wanted.Width, (nuint)wanted.Height),
            [.. MapPicture.Paint(_map, painter.Paints, wanted.Left, wanted.Top, wanted.Width, wanted.Height)]));
        if (_picture is { } picture) picture.Set(image, TextureOptions.Nearest);
        else _picture = ctx.LoadTexture("map", image, TextureOptions.Nearest);
    }

    private Color32 ColorOf(int paint)
    {
        var color = painter.Paints.All[paint].Color;
        return Color32.FromRgb(color.R, color.G, color.B);
    }

    private void DrawPlayer(Painter painter, Rect paper)
    {
        // In a world that wraps around: the copy nearest to what is looked at.
        var here = WorldWrap.NearestImage(eye, new Vector3(_center.X, 0, _center.Y) * PaintedMap.CellBlocks);
        var at = At(paper, CellOf(here));
        var ahead = new Vector2(front.X, front.Z);
        ahead = ahead.LengthSquared() > 1e-6f ? Vector2.Normalize(ahead) * 16 : new Vector2(0, -16);
        var tail = at - new EVec2(ahead.X / 2, ahead.Y / 2);
        painter.Arrow(tail, new EVec2(ahead.X, ahead.Y), new Stroke(5, Color32.FromBlackAlpha(200)));
        painter.Arrow(tail, new EVec2(ahead.X, ahead.Y), new Stroke(2.5f, UiTheme.Bad));
    }

    private void DrawBrush(Painter painter, Rect paper, EPos2 mouse)
    {
        var place = PlaceAt(paper, mouse);
        int first = -(_brush - 1) / 2;
        var corner = At(paper, new Vector2(MathF.Floor(place.X) + first, MathF.Floor(place.Y) + first));
        painter.RectStroke(Rect.FromMinSize(corner, new EVec2(_brush * Zooms[_zoom], _brush * Zooms[_zoom])), CornerRadius.Same(0), new Stroke(1, Color32.Black), StrokeKind.Outside);
    }

    /// <summary>The key that opened the map closes it, too.</summary>
    public void Pressed(InputButton button) => _toggled |= bindings.For(Actions.OpenMap).Any(chord => chord.Button == button);
}
