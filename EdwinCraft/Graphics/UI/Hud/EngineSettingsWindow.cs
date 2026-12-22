using EdwinCraft.Core.Settings;
using EdwinCraft.Terrain.Selection;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>Debug window with the engine, graphics and sound settings.</summary>
internal sealed class EngineSettingsWindow(HudState hud, GameSettings settings, ChunkRequestor chunkRequestor, Action<float>? setTimeOfDay) : IUiElement
{
    // 24:00 is the next day's 0:00; stopping short keeps the handle from jumping back to the start.
    private const float MaxSliderHour = 23.99f;

    public void Draw(Context ctx)
    {
        new Egui.Containers.Window(T("settings.engine"))
            .Resizable((false, false))
            .Show(ctx, ui =>
            {
                int hdist = settings.RenderDistance;
                int vdist = settings.VerticalRenderDistance;
                if (ui.Add(new Egui.Widgets.Slider<int>(ref hdist, GameSettings.MinimumRenderDistance, 60).Text(T("settings.render_distance.horizontal"))).Changed)
                {
                    settings.SetRenderDistance(hdist);
                    UIManager.NotifyRenderDistanceChanged();
                }
                if (ui.Add(new Egui.Widgets.Slider<int>(ref vdist, GameSettings.MinimumRenderDistance, 30).Text(T("settings.render_distance.vertical"))).Changed)
                {
                    settings.SetVerticalRenderDistance(vdist);
                    UIManager.NotifyRenderDistanceChanged();
                }
                bool fog = settings.Fog;
                if (ui.Checkbox(ref fog, T("settings.fog")).Changed) settings.Fog = fog;
                bool dayNight = settings.DayNight;
                if (ui.Checkbox(ref dayNight, T("settings.day_night")).Changed) settings.DayNight = dayNight;
                if (dayNight)
                {
                    // Jump to any hour, e.g. to check the night look; the cycle keeps running from there.
                    float hours = hud.TimeOfDay * 24f;
                    if (ui.Add(new Egui.Widgets.Slider<float>(ref hours, 0f, MaxSliderHour).Text(T("settings.time_of_day"))).Changed)
                        setTimeOfDay?.Invoke(Math.Clamp(hours, 0f, MaxSliderHour) / 24f);
                }
                bool seeThrough = settings.SeeThroughWater;
                if (ui.Checkbox(ref seeThrough, T("settings.see_through_water")).Changed) settings.SeeThroughWater = seeThrough;
                bool sky = settings.SkyGradient;
                if (ui.Checkbox(ref sky, T("settings.sky_gradient")).Changed) settings.SkyGradient = sky;
                bool clouds = settings.Clouds;
                if (ui.Checkbox(ref clouds, T("settings.clouds")).Changed) settings.Clouds = clouds;
                int grass = settings.GrassDistance;
                if (ui.Add(new Egui.Widgets.Slider<int>(ref grass, 0, GameSettings.MaxGrassDistance).Text(T("settings.grass_distance"))).Changed)
                    settings.SetGrassDistance(grass);
                int shadows = settings.ShadowDistance;
                if (ui.Add(new Egui.Widgets.Slider<int>(ref shadows, 0, GameSettings.MaxShadowDistance).Text(T("settings.shadow_distance"))).Changed)
                    settings.SetShadowDistance(shadows);
                ui.Horizontal(ui =>
                {
                    ui.Label(T("settings.antialiasing"));
                    for (int samples = 1; samples <= GameSettings.MaxAntialiasing; samples *= 2)
                        if (ui.SelectableLabel(settings.Antialiasing == samples, samples == 1 ? T("settings.antialiasing.off") : $"{samples}x").Clicked)
                            settings.SetAntialiasing(samples);
                });
                bool glow = settings.Glow;
                if (ui.Checkbox(ref glow, T("settings.glow")).Changed) settings.Glow = glow;
                bool shine = settings.Shine;
                if (ui.Checkbox(ref shine, T("settings.shine")).Changed) settings.Shine = shine;
                bool retro = settings.RetroLook;
                if (ui.Checkbox(ref retro, T("settings.retro_look")).Changed) settings.RetroLook = retro;
                bool sound = settings.Sound;
                if (ui.Checkbox(ref sound, T("settings.sound")).Changed) settings.Sound = sound;
                bool music = settings.Music;
                if (ui.Checkbox(ref music, T("settings.music")).Changed) settings.Music = music;
                float volume = settings.SoundVolume * 100f;
                if (ui.Add(new Egui.Widgets.Slider<float>(ref volume, 0f, 100f).Text(T("settings.volume"))).Changed)
                    settings.SetSoundVolume(volume / 100f);
                bool weather = settings.Weather;
                if (ui.Checkbox(ref weather, T("settings.weather")).Changed) settings.Weather = weather;
                bool npcs = settings.Npcs;
                if (ui.Checkbox(ref npcs, T("settings.npcs")).Changed) settings.Npcs = npcs;
                bool lod = settings.Lod;
                if (ui.Checkbox(ref lod, T("settings.lod")).Changed)
                {
                    settings.Lod = lod;
                    UIManager.NotifyRenderDistanceChanged();
                }
                int lodDist = settings.Lod1Distance;
                if (ui.Add(new Egui.Widgets.Slider<int>(ref lodDist, GameSettings.MinLod1Distance, GameSettings.MaxLod1Distance).Text(T("settings.lod_distance"))).Changed)
                {
                    settings.SetLod1Distance(lodDist);
                }
                int viewDistance = settings.ViewDistance;
                if (ui.Add(new Egui.Widgets.Slider<int>(ref viewDistance, GameSettings.MinViewDistance, GameSettings.MaxViewDistance).Text(T("settings.view_distance"))).Changed)
                    settings.SetViewDistance(viewDistance);
                bool smooth = settings.SmoothFarTerrain;
                if (ui.Checkbox(ref smooth, T("settings.smooth_far_terrain")).Changed)
                {
                    settings.SmoothFarTerrain = smooth;
                }
                if (ui.Button(T("settings.unload_chunks")).Clicked)
                {
                    chunkRequestor.UnloadAllChunks();
                }
            });
    }
}
