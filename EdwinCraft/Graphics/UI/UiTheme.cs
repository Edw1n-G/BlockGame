using System.Collections.Immutable;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Content.Mods;
using Egui;
using Egui.Epaint.Text;

namespace EdwinCraft.Graphics.UI;

/// <summary>
/// Colors, fonts and places of the UI, from <c>Content/Core/Ui/theme.json</c> (<see cref="UiLook"/>), so that no part of
/// the UI has a look of its own. <see cref="Apply"/> gives them to an Egui context; <see cref="UiSkin"/> has the pictures.
/// Static because there is one look, which follows the content in use, and every part of the UI draws with it.
/// </summary>
public static class UiTheme
{
    private const string HeadingFamily = "heading", TitleFamily = "title";

    /// <summary>What every menu fits into, in points.</summary>
    private const float SmallestWidth = 800, SmallestHeight = 600;

    private static ContentSet? _loadedFrom;
    private static UiLook _look = null!;

    /// <summary>The look in use. Read again when the mods have changed.</summary>
    public static UiLook Look
    {
        get
        {
            var content = ContentFolders.Of();
            if (content == _loadedFrom) return _look;
            _look = UiLook.Load(content);
            _loadedFrom = content;
            return _look;
        }
    }

    private static UiColors Colors => _loadedFrom == null ? Look.Colors : _look.Colors;

    public static Color32 PanelFill => Of(Colors.Panel);
    public static Color32 PanelBorder => Of(Colors.Border);
    public static Color32 Text => Of(Colors.Text);
    public static Color32 WeakText => Of(Colors.WeakText);
    public static Color32 Heading => Of(Colors.Heading);
    public static Color32 Title => Of(Colors.Title);
    public static Color32 Accent => Of(Colors.Accent);
    public static Color32 Good => Of(Colors.Good);
    public static Color32 Bad => Of(Colors.Bad);
    public static Color32 Info => Of(Colors.Info);
    public static Color32 Shade => Of(Colors.Shade);
    public static Color32 Key => Of(Colors.Key);
    public static Color32 Button => Of(Colors.Button);

    private static Color32 Of(UiColor color) => Color32.FromRgbaUnmultiplied(color.R, color.G, color.B, color.A);

    /// <summary>The same color, less opaque.</summary>
    public static Color32 Faded(Color32 color, float opacity) => color.GammaMultiply(Math.Clamp(opacity, 0, 1));

    // Text that is painted and not laid out by Egui.
    public static FontId BodyFont => FontId.Proportional(Look.Sizes.Body);
    public static FontId EntryFont => FontId.Proportional(Look.Sizes.Entry);
    public static FontId HeadingFont => new(Look.Sizes.Heading, new FontFamily.Name(HeadingFamily));
    public static FontId TitleFont => new(Look.Sizes.Title, new FontFamily.Name(TitleFamily));

    /// <summary>Font families besides the two of Egui; the fonts of the languages step in for all of them.</summary>
    public static IEnumerable<FontFamily> Families => [new FontFamily.Name(HeadingFamily), new FontFamily.Name(TitleFamily)];

    /// <summary>Text with a hard shadow, to be read on anything.</summary>
    public static void PaintText(Painter painter, EPos2 at, Align2 align, string text, FontId font, Color32 color, float opacity = 1)
    {
        float away = MathF.Max(1, MathF.Round(font.Size / Look.Sizes.Body));
        painter.Text(at + new EVec2(away, away), align, text, font, Faded(Color32.FromBlackAlpha(230), opacity));
        painter.Text(at, align, text, font, Faded(color, opacity));
    }

    /// <summary>A part of a page that is set apart from the rest.</summary>
    public static Egui.Containers.Frame Panel(float margin = 10) => new()
    {
        Fill = PanelFill, Stroke = new Stroke(1, PanelBorder), CornerRadius = CornerRadius.Same(0), InnerMargin = Margin.Same((sbyte)margin),
    };

    /// <summary>Behind text that lies directly on the world.</summary>
    public static Egui.Containers.Frame ShadeFrame(float margin, float opacity = 1) => new() { Fill = Faded(Shade, opacity), InnerMargin = Margin.Same((sbyte)margin) };

    /// <summary>A button that stays pressed while it is the chosen one of a group.</summary>
    public static bool Choice(Ui ui, string text, bool chosen) => ui.Add(new Egui.Widgets.Button(text).Selected(chosen)).Clicked;

    /// <summary>Where the look wants something: for an area that finds its own size.</summary>
    public static Egui.Containers.Area At(this Egui.Containers.Area area, UiPlace place) => area.Anchor(AlignOf(place.Anchor), new EVec2(place.X, place.Y));

    /// <summary>Where the look wants something of this size.</summary>
    public static Rect RectAt(UiPlace place, Rect screen, EVec2 size)
    {
        int column = (int)place.Anchor % 3, row = (int)place.Anchor / 3;
        return Rect.FromMinSize(new EPos2(
            MathF.Round(screen.Min.X + (screen.Width - size.X) * column / 2 + place.X),
            MathF.Round(screen.Min.Y + (screen.Height - size.Y) * row / 2 + place.Y)), size);
    }

    private static Align2 AlignOf(UiAnchor anchor) => anchor switch
    {
        UiAnchor.TopLeft => Align2.LeftTop, UiAnchor.Top => Align2.CenterTop, UiAnchor.TopRight => Align2.RightTop,
        UiAnchor.Left => Align2.LeftCenter, UiAnchor.Right => Align2.RightCenter,
        UiAnchor.BottomLeft => Align2.LeftBottom, UiAnchor.Bottom => Align2.CenterBottom, UiAnchor.BottomRight => Align2.RightBottom,
        _ => Align2.CenterCenter,
    };

    /// <summary>Gives the look to a new context. The fonts of the languages come after it (<see cref="LanguageFonts"/>).</summary>
    public static void Apply(Context ctx)
    {
        AddFonts(ctx);
        UiSkin.Load(ctx);
        ctx.SetTheme(ThemePreference.Dark);
        ctx.StyleMutOf(Theme.Dark, (ref Style style) => Change(ref style));
    }

    /// <summary>The largest half step up to <paramref name="chosen"/> with which every menu still fits.</summary>
    internal static float SizeFor(float chosen, float width, float height) =>
        Math.Clamp(MathF.Floor(MathF.Min(width / SmallestWidth, height / SmallestHeight) * 2) / 2, 1, chosen);

    private static void AddFonts(Context ctx)
    {
        // Families of our own start with what Egui has, so letters that a font of the look lacks are still there.
        var fonts = new FontDefinitions();
        var builtIn = fonts.Families[new FontFamily.Proportional()];
        foreach (var family in Families) fonts.Families = fonts.Families.SetItem(family, builtIn);
        ctx.SetFonts(fonts);

        var names = Look.Fonts;
        Add(names.Body, [new FontFamily.Proportional(), new FontFamily.Monospace(), .. Families]);
        Add(names.Heading, [new FontFamily.Name(HeadingFamily)]);
        Add(names.Title, [new FontFamily.Name(TitleFamily)]);

        // The last one added for a family is asked first.
        void Add(string file, FontFamily[] families) => ctx.AddFont(new FontInsert($"look/{families.Length}/{families[0]}/{file}",
            FontData.FromOwned([.. File.ReadAllBytes(UiLook.FontOf(ContentFolders.Of(), file))]),
            [.. families.Select(family => default(InsertFontFamily) with { Family = family, Priority = FontPriority.Highest })]));
    }

    private static void Change(ref Style style)
    {
        var body = BodyFont;
        style.TextStyles = style.TextStyles
            .SetItem(new TextStyle.Body(), body).SetItem(new TextStyle.Button(), body).SetItem(new TextStyle.Small(), body)
            .SetItem(new TextStyle.Monospace(), new FontId(body.Size, new FontFamily.Monospace()))
            .SetItem(new TextStyle.Heading(), HeadingFont);
        style.AnimationTime = 0; // Nothing glides on an old console.

        var spacing = style.Spacing;
        spacing.ButtonPadding = new EVec2(8, 3);
        spacing.InteractSize = new EVec2(spacing.InteractSize.X, 22);
        spacing.Scroll = ScrollStyle.Solid with { BarWidth = 8 };
        style.Spacing = spacing;

        var visuals = style.Visuals;
        var square = CornerRadius.Same(0);
        visuals.WindowShadow = Shadow.None;
        visuals.PopupShadow = Shadow.None;
        visuals.WindowCornerRadius = visuals.MenuCornerRadius = square;
        visuals.WindowFill = visuals.PanelFill = Of(Colors.Field);
        visuals.WindowStroke = new Stroke(2, PanelBorder);
        visuals.ExtremeBgColor = Of(Colors.Field);
        visuals.FaintBgColor = Faded(Button, 0.5f);
        visuals.WarnFgColor = Accent;
        visuals.ErrorFgColor = Bad;
        visuals.HyperlinkColor = Info;
        visuals.HandleShape = new HandleShape.Rect { AspectRatio = 0.5f };
        visuals.SliderTrailingFill = true;
        visuals.Selection = new Selection { BgFill = Of(Colors.Chosen), Stroke = new Stroke(1, Text) };

        var widgets = visuals.Widgets;
        widgets.Noninteractive = Widget(widgets.Noninteractive, Of(Colors.Field), PanelBorder, Text);
        widgets.Inactive = Widget(widgets.Inactive, Button, PanelBorder, Text);
        widgets.Hovered = Widget(widgets.Hovered, Of(Colors.ButtonHovered), Title, Text);
        widgets.Active = Widget(widgets.Active, Of(Colors.ButtonPressed), Accent, Text);
        widgets.Open = Widget(widgets.Open, Of(Colors.ButtonPressed), PanelBorder, Text);
        visuals.Widgets = widgets;
        style.Visuals = visuals;

        WidgetVisuals Widget(WidgetVisuals widget, Color32 fill, Color32 border, Color32 text) => widget with
        {
            BgFill = fill, WeakBgFill = fill, BgStroke = new Stroke(1, border), FgStroke = new Stroke(1, text), CornerRadius = square, Expansion = 0,
        };
    }
}
