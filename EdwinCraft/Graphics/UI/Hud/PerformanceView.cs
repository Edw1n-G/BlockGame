using EdwinCraft.Core.Diagnostics;
using EdwinCraft.Core.Settings;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>What slows the game down and up to three settings that help, while <see cref="GameSettings.PerformanceTips"/> is on.</summary>
/// <param name="paused">Whether a menu is open, which needs the room.</param>
/// <param name="report">The last judgement; null while it is still measured.</param>
internal sealed class PerformanceView(GameSettings settings, Func<bool> paused, Func<PerformanceReport?> report) : IUiElement
{
    private const float Width = 250;

    public void Draw(Context ctx)
    {
        if (!settings.PerformanceTips || paused()) return;
        new Egui.Containers.Area("performance-tips")
            .At(UiTheme.Look.Places.Performance)
            .Interactable(false)
            .Show(ctx, ui => UiTheme.ShadeFrame(6).Show(ui, content =>
            {
                content.SetMaxWidth(Width);
                if (report() is not { } found)
                {
                    content.ColoredLabel(UiTheme.WeakText, T("performance.measuring"));
                    return;
                }
                content.ColoredLabel(found.Bottleneck == Bottleneck.None ? UiTheme.Good : UiTheme.Accent,
                    T(BottleneckKey(found.Bottleneck), Math.Max(1, Math.Round(found.FramesPerSecond))));
                foreach (var tip in found.Tips) content.Label("- " + T(TipKey(tip.Kind), tip.Value));
            }));
    }

    internal static string BottleneckKey(Bottleneck bottleneck) => "performance." + bottleneck.ToString().ToLowerInvariant();
    internal static string TipKey(PerformanceTipKind kind) => "performance.tip." + kind.ToString().ToLowerInvariant();
}
