using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>Debug overlay: position, frame times, aimed block, weather and mode.</summary>
internal sealed class PlayerInformationView(HudState hud, GameSettings settings, KeyBindings bindings) : IUiElement
{
    public void Draw(Context ctx)
    {
        new Egui.Containers.Area("PlayerInformation")
            .Anchor(Align2.RightTop, new EVec2(-10, 10))
            .Show(ctx, ui =>
            {
                var backgroundFrame = new Egui.Containers.Frame
                {
                    Fill = Color32.Black,
                    CornerRadius = new CornerRadius { Nw = 5, Ne = 5, Sw = 5, Se = 5 }
                };

                backgroundFrame.Show(ui, frameUi =>
                {
                    frameUi.Heading(T("info.title"));

                    new Egui.Grid("player_info_grid")
                        .Striped(true)
                        .Show(frameUi, gridUi =>
                        {
                            gridUi.Label("X:");
                            gridUi.Label(hud.PlayerPosition.X.ToString("0.00"));
                            gridUi.EndRow();

                            gridUi.Label("Y:");
                            gridUi.Label(hud.PlayerPosition.Y.ToString("0.00"));
                            gridUi.EndRow();

                            gridUi.Label("Z:");
                            gridUi.Label(hud.PlayerPosition.Z.ToString("0.00"));
                            gridUi.EndRow();

                            gridUi.Label(T("info.chunk"));
                            ChunkCoord currentChunk = hud.PlayerChunk;
                            gridUi.Label(currentChunk.ToString());
                            gridUi.EndRow();

                            gridUi.Label(T("info.fps"));
                            gridUi.Label(hud.Fps.ToString("0.00"));
                            gridUi.EndRow();
                            gridUi.Label(T("info.frame_ms"));
                            gridUi.Label(hud.FrameMilliseconds.ToString("0.00"));
                            gridUi.EndRow();
                            gridUi.Label(T("info.worst_frame_ms"));
                            gridUi.Label(hud.WorstFrameMilliseconds.ToString("0.00"));
                            gridUi.EndRow();
                            if (hud.GpuTimes is { } gpu)
                            {
                                Milliseconds(gridUi, T("info.gpu_ms"), gpu.Frame);
                                Milliseconds(gridUi, T("info.gpu_terrain"), gpu.Terrain);
                                Milliseconds(gridUi, T("info.gpu_shadows"), gpu.Shadows);
                                Milliseconds(gridUi, T("info.gpu_grass"), gpu.Grass);
                                Milliseconds(gridUi, T("info.gpu_objects"), gpu.Objects);
                            }

                            gridUi.Label(T("info.block"));
                            gridUi.Label(hud.SelectedBlockName);
                            gridUi.EndRow();

                            gridUi.Label(T("info.density_here"));
                            gridUi.Label(hud.DensityHere is { } density
                                ? $"{density:0.000} ({(TerrainGenerator.IsSolid(density) ? "solid" : "air")})" : "-");
                            gridUi.EndRow();

                            gridUi.Label(T("info.aimed_block"));
                            gridUi.Label(hud.AimedBlock ?? "-");
                            gridUi.EndRow();

                            gridUi.Label(T("info.density_aim"));
                            gridUi.Label(hud.DensityAimed is { } aimed
                                ? $"{aimed:0.000} ({(TerrainGenerator.IsSolid(aimed) ? "solid" : "air")})" : "-");
                            gridUi.EndRow();

                            if (settings.NodeEditorLink)
                            {
                                gridUi.Label(T("info.node_editor"));
                                gridUi.Label(hud.NodeEditorStatus ?? "-");
                                gridUi.EndRow();
                            }

                            if (hud.ServerStatus is { } server)
                            {
                                gridUi.Label(T("info.server"));
                                gridUi.Label(server);
                                gridUi.EndRow();
                            }

                            gridUi.Label(T("info.time"));
                            gridUi.Label(settings.DayNight ? DayCycle.Clock(hud.TimeOfDay) : T("info.off"));
                            gridUi.EndRow();

                            gridUi.Label(T("info.weather"));
                            float rain = hud.RainIntensity;
                            gridUi.Label(rain > 0 ? T("info.rain", rain) : T("info.clear"));
                            gridUi.EndRow();

                            gridUi.Label(T("info.mode", KeyNames.List(bindings.For(Actions.ToggleWalkMode))));
                            gridUi.Label(hud.IsWalking ? T("info.walking") : T("info.flying"));
                            gridUi.EndRow();
                        });
                });
            });
    }

    private static void Milliseconds(Ui ui, string label, double? value)
    {
        ui.Label(label);
        ui.Label(value?.ToString("0.00") ?? "-");
        ui.EndRow();
    }
}
