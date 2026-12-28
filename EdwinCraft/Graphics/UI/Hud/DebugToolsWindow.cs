using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Selection;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>Debug window with tools that are no settings: nothing here is saved. Settings are on the settings page.</summary>
internal sealed class DebugToolsWindow(HudState hud, GameSettings settings, ChunkRequestor chunkRequestor, Action<float>? setTimeOfDay) : IUiElement
{
    // 24:00 is the next day's 0:00; stopping short keeps the handle from jumping back to the start.
    private const float MaxSliderHour = 23.99f;

    public void Draw(Context ctx)
    {
        new Egui.Containers.Window(T("debug.tools"))
            .Id(new Id("debug-tools"))
            .Resizable((false, false))
            .Show(ctx, ui =>
            {
                if (settings.DayNight)
                {
                    // Jump to any hour, e.g. to check the night look; the cycle keeps running from there.
                    float hours = hud.TimeOfDay * 24f;
                    if (ui.Add(new Egui.Widgets.Slider<float>(ref hours, 0f, MaxSliderHour).Text(T("debug.time_of_day"))).Changed)
                        setTimeOfDay?.Invoke(Math.Clamp(hours, 0f, MaxSliderHour) / 24f);
                }
                if (ui.Button(T("debug.unload_chunks")).Clicked) chunkRequestor.UnloadAllChunks();
            });
    }
}
