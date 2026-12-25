using EdwinCraft.Core.Settings;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Settings;

/// <summary>How far one sees and how it looks.</summary>
internal sealed class GraphicsTab(GameSettings settings) : ISettingsTab
{
    private const int MaxHorizontal = 60, MaxVertical = 30, MinFrameRate = 30, MaxFrameRate = 360;

    public string Title => T("settings.tab.graphics");

    public void Draw(Ui ui)
    {
        SettingRows.Show(ui, "settings-view", rows =>
        {
            rows.Slider(T("settings.render_distance.horizontal"), settings.RenderDistance, GameSettings.MinimumRenderDistance, MaxHorizontal, chunks => { settings.SetRenderDistance(chunks); UIManager.NotifyRenderDistanceChanged(); });
            rows.Slider(T("settings.render_distance.vertical"), settings.VerticalRenderDistance, GameSettings.MinimumRenderDistance, MaxVertical, chunks => { settings.SetVerticalRenderDistance(chunks); UIManager.NotifyRenderDistanceChanged(); });
            rows.Toggle(T("settings.lod"), settings.Lod, on => { settings.Lod = on; UIManager.NotifyRenderDistanceChanged(); }, T("settings.lod.hint"));
            if (settings.Lod)
            {
                rows.Slider(T("settings.view_distance"), settings.ViewDistance, GameSettings.MinViewDistance, GameSettings.MaxViewDistance, settings.SetViewDistance);
                rows.Slider(T("settings.lod_distance"), settings.Lod1Distance, GameSettings.MinLod1Distance, GameSettings.MaxLod1Distance, settings.SetLod1Distance);
                rows.Toggle(T("settings.smooth_far_terrain"), settings.SmoothFarTerrain, on => settings.SmoothFarTerrain = on);
            }
            rows.Slider(T("settings.grass_distance"), settings.GrassDistance, 0, GameSettings.MaxGrassDistance, settings.SetGrassDistance);
            rows.Toggle(T("settings.fog"), settings.Fog, on => settings.Fog = on);
        });
        ui.Separator();
        SettingRows.Show(ui, "settings-look", rows =>
        {
            rows.Toggle(T("settings.sun_shadows"), settings.SunShadows, on => settings.SunShadows = on, T("settings.sun_shadows.hint"));
            rows.Choice(T("settings.antialiasing"), Antialiasing(), settings.Antialiasing, settings.SetAntialiasing);
            rows.Toggle(T("settings.glow"), settings.Glow, on => settings.Glow = on, T("settings.glow.hint"));
            rows.Toggle(T("settings.shine"), settings.Shine, on => settings.Shine = on, T("settings.shine.hint"));
            rows.Toggle(T("settings.see_through_water"), settings.SeeThroughWater, on => settings.SeeThroughWater = on);
            rows.Toggle(T("settings.sky_gradient"), settings.SkyGradient, on => settings.SkyGradient = on);
            rows.Toggle(T("settings.clouds"), settings.Clouds, on => settings.Clouds = on);
            rows.Toggle(T("settings.retro_look"), settings.RetroLook, on => settings.RetroLook = on, T("settings.retro_look.hint"));
        });
        ui.Separator();
        SettingRows.Show(ui, "settings-screen", rows =>
        {
            rows.Toggle(T("settings.performance_tips"), settings.PerformanceTips, on => settings.PerformanceTips = on, T("settings.performance_tips.hint"));
            rows.Slider(T("settings.render_scale"), settings.RenderScale, GameSettings.MinRenderScale, GameSettings.MaxRenderScale, settings.SetRenderScale, T("settings.render_scale.hint"));
            rows.Slider(T("settings.fov"), settings.FieldOfView, GameSettings.MinFieldOfView, GameSettings.MaxFieldOfView, 1, angle => settings.SetFieldOfView((float)angle));
            rows.Toggle(T("settings.vsync"), settings.VSync, settings.SetVSync, T("settings.vsync.hint"));
            rows.Slider(T("settings.frame_rate"), settings.FrameRate, MinFrameRate, MaxFrameRate, settings.SetFrameRate);
            rows.Choice(T("settings.ui_size"), UiSizes(), settings.UiSize, settings.SetUiSize, T("settings.ui_size.hint"));
            rows.Toggle(T("settings.film_grain"), settings.FilmGrain, on => settings.FilmGrain = on, T("settings.film_grain.hint"));
        });
    }

    private static IEnumerable<(float, string)> UiSizes()
    {
        for (float size = GameSettings.MinUiSize; size <= GameSettings.MaxUiSize; size += 0.5f) yield return (size, $"{size * 100:0} %");
    }

    private static IEnumerable<(int, string)> Antialiasing()
    {
        yield return (1, T("settings.off"));
        for (int samples = 2; samples <= GameSettings.MaxAntialiasing; samples *= 2) yield return (samples, $"{samples}x");
    }
}
