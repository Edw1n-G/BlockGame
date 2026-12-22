using EdwinCraft.Core.Common;
using EdwinCraft.Input;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Selection;
using EdwinCraft.Terrain.Selection;
using Egui;

using static EdwinCraft.Core.Content.UiText;
namespace EdwinCraft.Graphics.UI
{
    /// <summary>Draws the gameplay overlay and settings using Egui.</summary>
    public class UIManager
    {
        // 24:00 is the next day's 0:00; stopping short keeps the handle from jumping back to the start.
        private const float MaxSliderHour = 23.99f;

        private ChunkRequestor _chunkRequestor;
        private readonly GameSettings _settings;
        private readonly System.Diagnostics.Stopwatch _throughputClock = System.Diagnostics.Stopwatch.StartNew();
        private EdwinCraft.Core.Diagnostics.PipelineCounts _previousCounts;
        private (long Chunks, long Ticks) _previousCost;
        private double? _lastGenerationMs;
        private (long Chunks, long Ticks) _previousUploadCost;
        private double? _lastUploadMs;

        /// <summary>Block edit until the remeshed chunks are on screen: latest and session average and worst.</summary>
        private static string EditLatencyText((long Chunks, long Ticks, long LastTicks, long MaxTicks) edits)
        {
            if (edits.Chunks == 0) return "";
            double toMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            return $"\nEdit to visible  {edits.LastTicks * toMs:F0} ms  (avg {edits.Ticks * toMs / edits.Chunks:F0}, max {edits.MaxTicks * toMs:F0})";
        }
        private double _lastThroughput;
        private string _throughputText = "Chunk throughput: collecting...";
        
        public static event Action? OnRenderDistanceChanged;

        public static void NotifyRenderDistanceChanged() => OnRenderDistanceChanged?.Invoke();


        /// <summary>Whether the debug overlays are drawn; the crosshair, hotbar and pause menu always are.</summary>
        public static bool ShowDebugUi { get; set; } = true;

        /// <summary>Pause menu buttons.</summary>
        public Action? Resume { get; init; }
        public Action? ReturnToMenu { get; init; }
        /// <summary>Switches the terrain back to the world graph after live Node Editor trees.</summary>
        public Action? ShowWorldGraph { get; init; }
        public Action? Quit { get; init; }
        /// <summary>Teleports to typed coordinates; returns false when they cannot be read.</summary>
        public Func<string, bool>? Teleport { get; init; }
        private string _teleportText = "";
        private bool _teleportFailed;

        /// <summary>Makes the last live Node Editor tree the world graph for the next start.</summary>
        public Action? KeepLiveTreeAsWorldGraph { get; init; }
        /// <summary>Sets the time of day (the debug slider).</summary>
        public Action<float>? SetTimeOfDay { get; init; }

        private readonly HudState _hud;

        public UIManager(ChunkRequestor requestor, HudState hud, GameSettings? settings = null)
        {
            _chunkRequestor = requestor;
            _hud = hud;
            _settings = settings ?? EngineContext.Current?.Settings ?? GameSettings.Current;
        }

        private readonly HotbarIcons _hotbarIcons = new();

        /// <summary>One hotbar slot: a dark square with the block's isometric icon, its key in the corner and a yellow frame when selected.</summary>
        private void DrawHotbarSlot(Context ctx, Ui row, global::EdwinCraft.Core.Blocks.BlockRegistry registry, int key, ushort blockId, string label, bool isSelected)
        {
            const float slot = HotbarIcons.Size + 8;
            var (rect, _) = row.AllocateExactSize(new EVec2(slot, slot), Sense.Hover);
            var painter = row.Painter;
            int? carried = _hud.CarriedCount(blockId);
            painter.Rect(rect, CornerRadius.Same(2), Color32.FromBlackAlpha((byte)(isSelected ? 120 : 60)),
                new Stroke(isSelected ? 2 : 1, isSelected ? Color32.FromRgb(255, 220, 80) : Color32.FromGray(90)), StrokeKind.Inside);
            if (_hotbarIcons.Get(ctx, registry, blockId) is { } icon)
            {
                var min = new EPos2(MathF.Round(rect.Min.X + 4), MathF.Round(rect.Min.Y + 4));
                painter.Image(icon, Rect.FromMinSize(min, new EVec2(HotbarIcons.Size, HotbarIcons.Size)),
                    Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)), carried == 0 ? Color32.FromRgbaUnmultiplied(255, 255, 255, 70) : Color32.White);
            }
            // While walking, each slot shows how many of the block the player carries (flying is unlimited).
            if (carried is { } count)
            {
                var corner = new EPos2(rect.Max.X - 3, rect.Max.Y - 1);
                var font = new FontId(13, new FontFamily.Proportional());
                painter.Text(corner + new EVec2(1, 1), Align2.RightBottom, count.ToString(), font, Color32.FromBlackAlpha(220));
                painter.Text(corner, Align2.RightBottom, count.ToString(), font, count == 0 ? Color32.FromGray(120) : Color32.White);
            }
            painter.Text(new EPos2(rect.Min.X + 4, rect.Min.Y + 2), Align2.LeftTop, key.ToString(),
                new FontId(11, new FontFamily.Proportional()), isSelected ? Color32.FromRgb(255, 220, 80) : Color32.FromGray(200));
            // The selected block's name floats above its slot (painted, so it never wraps or resizes the bar).
            if (isSelected)
                painter.Text(new EPos2((rect.Min.X + rect.Max.X) / 2, rect.Min.Y - 10), Align2.CenterBottom, label,
                    new FontId(14, new FontFamily.Proportional()), Color32.FromRgb(255, 220, 80));
        }

        // 7x6 pixel heart; '#' is filled. Drawn as small squares so it matches the blocky look at any UI scale.
        private static readonly string[] HeartPixels = [".##.##.", "#######", "#######", ".#####.", "..###..", "...#..."];
        private static readonly string[] BubblePixels = [".###.", "#..##", "#...#", "#...#", ".###."];
        private const float IconPixel = 2.5f;

        /// <summary>Hearts and air bubbles above the hotbar while walking, a red flash after damage, and a message after dying.</summary>
        private void DrawSurvival(Context ctx)
        {
            var health = _hud.Health;
            if (health == null) return;
            var screen = ctx.ContentRect;
            var painter = ctx.LayerPainter(new LayerId(Order.Background, new Id("survival")));

            if (health.SinceDamage < DamageFlashSeconds)
            {
                byte alpha = (byte)(90 * (1 - health.SinceDamage / DamageFlashSeconds));
                painter.Rect(screen, CornerRadius.Same(0), Color32.FromRgbaUnmultiplied(200, 0, 0, alpha), new Stroke(0, Color32.Transparent), StrokeKind.Inside);
            }

            if (_hud.SecondsSinceDeath is { } sinceDeath && sinceDeath < DeathMessageSeconds)
            {
                var center = new EPos2((screen.Min.X + screen.Max.X) / 2, (screen.Min.Y + screen.Max.Y) / 2 - 60);
                painter.Text(center + new EVec2(2, 2), Align2.CenterCenter, T("hud.died"), new FontId(32, new FontFamily.Proportional()), Color32.FromBlackAlpha(200));
                painter.Text(center, Align2.CenterCenter, T("hud.died"), new FontId(32, new FontFamily.Proportional()), Color32.FromRgb(230, 60, 50));
            }

            if (_hud.Notice is { } notice && _hud.SecondsSinceNotice is { } sinceNotice && sinceNotice < NoticeSeconds)
            {
                var center = new EPos2((screen.Min.X + screen.Max.X) / 2, (screen.Min.Y + screen.Max.Y) / 2 - 60);
                painter.Text(center + new EVec2(2, 2), Align2.CenterCenter, notice, new FontId(24, new FontFamily.Proportional()), Color32.FromBlackAlpha(200));
                painter.Text(center, Align2.CenterCenter, notice, new FontId(24, new FontFamily.Proportional()), Color32.FromRgb(235, 225, 170));
            }

            if (!_hud.IsWalking) return;
            // Centered just above the hotbar.
            float heartWidth = 8 * IconPixel;
            var origin = new EPos2((screen.Min.X + screen.Max.X) / 2 - 5 * heartWidth, screen.Max.Y - 60 - 70);
            int halfHearts = (int)MathF.Ceiling(health.Health);
            for (int i = 0; i < 10; i++)
            {
                var at = origin + new EVec2(i * heartWidth, 0);
                DrawPixels(painter, at, HeartPixels, Color32.FromBlackAlpha(160), outline: true);
                int fill = Math.Clamp(halfHearts - i * 2, 0, 2);
                if (fill > 0) DrawPixels(painter, at, HeartPixels, Color32.FromRgb(220, 30, 40), maxColumn: fill == 2 ? 7 : 4);
            }
            if (health.Air < global::EdwinCraft.Core.Player.PlayerHealth.MaxAir)
            {
                int bubbles = (int)MathF.Ceiling(health.Air / global::EdwinCraft.Core.Player.PlayerHealth.MaxAir * 10);
                for (int i = 0; i < bubbles; i++)
                    DrawPixels(painter, origin + new EVec2(i * heartWidth + IconPixel, -7 * IconPixel), BubblePixels, Color32.FromRgb(150, 200, 255));
            }
        }

        private const float DamageFlashSeconds = 0.4f;
        private const double DeathMessageSeconds = 3;
        private const double NoticeSeconds = 3;

        private static void DrawPixels(Painter painter, EPos2 at, string[] pattern, Color32 color, int maxColumn = int.MaxValue, bool outline = false)
        {
            float grow = outline ? IconPixel * 0.5f : 0;
            for (int y = 0; y < pattern.Length; y++)
            for (int x = 0; x < pattern[y].Length && x < maxColumn; x++)
            {
                if (pattern[y][x] != '#') continue;
                var min = at + new EVec2(x * IconPixel - grow, y * IconPixel - grow);
                painter.Rect(Rect.FromMinSize(min, new EVec2(IconPixel + 2 * grow, IconPixel + 2 * grow)), CornerRadius.Same(0), color,
                    new Stroke(0, Color32.Transparent), StrokeKind.Inside);
            }
        }
        private readonly Minimap _minimap = new();
        private static string BlockLabel(global::EdwinCraft.Core.Blocks.BlockRegistry registry, ushort id)
        {
            string name = registry.GetBlockName(id) ?? "?";
            int colon = name.IndexOf(':');
            return (colon >= 0 ? name[(colon + 1)..] : name).Replace('_', ' ');
        }

        /// <summary>Crafting menu (E while walking): one row per recipe with its result, what it uses and a craft button.</summary>
        private void DrawCrafting(Context ctx)
        {
            var registry = global::EdwinCraft.Core.Blocks.BlockDefinitionLoader.Current;
            var inventory = _hud.Inventory;
            new Egui.Containers.Area("Crafting")
                .Anchor(Align2.CenterCenter, new EVec2(0, -40))
                .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.FromBlackAlpha(220), InnerMargin = Margin.Same(14) }
                    .Show(ui, menu =>
                    {
                        menu.Heading(T("crafting.title"));
                        menu.Label(T("crafting.hint"));
                        menu.Separator();
                        foreach (var recipe in _hud.Recipes)
                        {
                            bool can = inventory != null && global::EdwinCraft.Core.Player.Crafting.CanCraft(inventory, recipe);
                            menu.Horizontal(row =>
                            {
                                // The button comes first so all buttons line up; greyed out when something is missing.
                                row.AddEnabledUi(can, button =>
                                {
                                    if (button.Button(T("crafting.title")).Clicked) global::EdwinCraft.Core.Player.Crafting.TryCraft(inventory!, recipe);
                                });
                                var (rect, _) = row.AllocateExactSize(new EVec2(HotbarIcons.Size, HotbarIcons.Size), Sense.Hover);
                                if (_hotbarIcons.Get(ctx, registry, recipe.Output) is { } icon)
                                    row.Painter.Image(icon, rect, Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)),
                                        can ? Color32.White : Color32.FromRgbaUnmultiplied(255, 255, 255, 90));
                                row.Vertical(text =>
                                {
                                    text.ColoredLabel(can ? Color32.White : Color32.FromGray(150), $"{recipe.Count}× {BlockLabel(registry, recipe.Output)}");
                                    var parts = recipe.Inputs.Select(input =>
                                        $"{input.Count}× {BlockLabel(registry, input.Block)} ({inventory?.Count(input.Block) ?? 0})");
                                    text.ColoredLabel(Color32.FromGray(170), T("crafting.ingredients", string.Join(" + ", parts)));
                                });
                            });
                        }
                    }));
        }

        /// <summary>Key list shown under "Steuerung" in the pause menu, generated from the current bindings (see <see cref="ActionCatalog"/>).</summary>
        public IReadOnlyList<(string Keys, string Label)> Controls { get; init; } = [];

        /// <summary>Draws the overlay inside the integration's active Egui frame.</summary>
        public void Draw(Context ctx)
        {
            ctx.StyleMut((ref Style style) =>
            {
                var visuals = style.Visuals;
                visuals.WindowShadow = Shadow.None;
                visuals.PopupShadow = Shadow.None;
                style.Visuals = visuals;
            });
            
            if (_hud.CraftingOpen)
                DrawCrafting(ctx);
            else if (_hud.Paused)
            {
                new Egui.Containers.Area("PauseMenu")
                    .Anchor(Align2.CenterCenter, new EVec2(0, 0))
                    .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.FromBlackAlpha(220), InnerMargin = Margin.Same(16) }
                        .Show(ui, menu =>
                        {
                            menu.Heading(T("pause.title"));
                            if (menu.Button(T("pause.resume")).Clicked) Resume?.Invoke();
                            if (menu.Button(T("pause.main_menu")).Clicked) ReturnToMenu?.Invoke();
                            if (menu.Button(T("pause.quit")).Clicked) Quit?.Invoke();
                            menu.Separator();
                            menu.Collapsing(T("pause.controls"), help =>
                                new Egui.Grid("controls_grid").Striped(true).Show(help, grid =>
                                {
                                    foreach (var (key, action) in Controls)
                                    {
                                        grid.Label(key);
                                        grid.Label(action);
                                        grid.EndRow();
                                    }
                                }));
                            if (Teleport != null)
                            {
                                menu.Separator();
                                menu.Label(T("pause.teleport"));
                                menu.Horizontal(row =>
                                {
                                    if (row.TextEditSingleline(ref _teleportText).Changed) _teleportFailed = false;
                                    if (row.Button(T("pause.teleport.go")).Clicked) _teleportFailed = !Teleport(_teleportText);
                                });
                                if (_teleportFailed) menu.ColoredLabel(Color32.FromRgb(255, 120, 120), T("pause.teleport.invalid"));
                            }
                            if (_hud.LiveTree is { } liveTree)
                            {
                                menu.Separator();
                                if (_hud.ShowingWorldGraph)
                                    menu.Label(T("pause.live.showing_world_graph"));
                                else if (liveTree != _settings.Worldtype && menu.Button(T("pause.live.show_world_graph")).Clicked)
                                    ShowWorldGraph?.Invoke();
                                if (liveTree == _settings.Worldtype)
                                    menu.Label(T("pause.live.kept"));
                                else if (menu.Button(T("pause.live.keep")).Clicked)
                                    KeepLiveTreeAsWorldGraph?.Invoke();
                            }
                        }));
            }

            new Egui.Containers.Area("crosshair")
                .Anchor(Align2.CenterCenter, new EVec2(0, 0))
                .Show(ctx, ui => { ui.Label("+"); });
        
            if (EdwinCraft.Diagnostics.FrameBenchmarkRun.Options == null)
            {
                var slots = _hud.Hotbar;
                ushort selected = _hud.SelectedBlockId;
                var registry = global::EdwinCraft.Core.Blocks.BlockDefinitionLoader.Current;
                new Egui.Containers.Area("Hotbar")
                    .Anchor(Align2.CenterBottom, new EVec2(0, -60))
                    .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.FromBlackAlpha(170), InnerMargin = Margin.Same(4) }
                        .Show(ui, content => content.Horizontal(row =>
                        {
                            foreach (var (key, id, label) in slots)
                                DrawHotbarSlot(ctx, row, registry, key, id, label, id == selected);
                        })));
            }

            if (EdwinCraft.Diagnostics.FrameBenchmarkRun.Options == null)
                DrawSurvival(ctx);
            if (EdwinCraft.Diagnostics.FrameBenchmarkRun.Options == null && EngineContext.Current is { } engine && _hud.HasPlayer)
                _minimap.Draw(ctx, engine.World, engine.BlockRegistry, _hud.PlayerPosition, _hud.PlayerFront);

            // F3 hides the debug overlays (throughput, settings windows, player information).
            if (!ShowDebugUi) return;

            var provider = EngineContext.Current?.ChunkProvider;
            double now = _throughputClock.Elapsed.TotalSeconds;
            if (provider != null && now - _lastThroughput >= 1)
            {
                var counts = provider.Metrics.Snapshot();
                var delta = counts - _previousCounts;
                double seconds = now - _lastThroughput;
                var queues = provider.JobScheduler!.QueueDepths;
                var cost = provider.Metrics.GenerationCost;
                // Worker time per generated chunk: how expensive the current node tree is (shown while chunks generate).
                if (global::EdwinCraft.Core.Diagnostics.ChunkPipelineMetrics.MillisecondsPerChunk(_previousCost, cost) is { } ms) _lastGenerationMs = ms;
                // Graphics-thread time per uploaded mesh, including any driver stall.
                var uploadCost = provider.Metrics.UploadCost;
                if (global::EdwinCraft.Core.Diagnostics.ChunkPipelineMetrics.MillisecondsPerChunk(_previousUploadCost, uploadCost) is { } uploadMs) _lastUploadMs = uploadMs;
                _throughputText = $"Chunks/s  gen {delta.Generated / seconds:F0}  mesh {delta.Meshed / seconds:F0}  upload {delta.Uploaded / seconds:F0}\nQueues  gen {queues.Generation}  mesh {queues.Mesh + provider.PendingMeshRequests.Count}  upload {provider.UploadQueue.Count}  far mesh {provider.FarPendingMeshRequests.Count}  far upload {provider.FarUploadQueue.Count}" +
                    (_lastGenerationMs is { } last ? $"\nGeneration  {last:F2} ms per chunk" : "") +
                    (_lastUploadMs is { } lastUpload ? $"\nUpload  {lastUpload * 1000:F1} µs per chunk" : "") +
                    EditLatencyText(provider.Metrics.EditLatency);
                _previousCounts = counts; _previousCost = cost; _previousUploadCost = uploadCost; _lastThroughput = now;
            }
            new Egui.Containers.Area("ChunkThroughput")
                .Anchor(Align2.LeftBottom, new EVec2(10, -10))
                .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.Black }
                    .Show(ui, content => { content.SetWidth(350); content.Label(_throughputText); }));

            if (EdwinCraft.Diagnostics.FrameBenchmarkRun.Options == null)
            {
                new Egui.Containers.Window(T("settings.engine"))
                    .Resizable((false, false))
                    .Show(ctx, ui =>
                    {
                        int hdist = _settings.RenderDistance;
                        int vdist = _settings.VerticalRenderDistance;
                        if (ui.Add(new Egui.Widgets.Slider<int>(ref hdist, GameSettings.MinimumRenderDistance, 60).Text(T("settings.render_distance.horizontal"))).Changed)
                        {
                            _settings.SetRenderDistance(hdist);
                            NotifyRenderDistanceChanged();
                        }
                        if (ui.Add(new Egui.Widgets.Slider<int>(ref vdist, GameSettings.MinimumRenderDistance, 30).Text(T("settings.render_distance.vertical"))).Changed)
                        {
                            _settings.SetVerticalRenderDistance(vdist);
                            NotifyRenderDistanceChanged();
                        }
                        bool fog = _settings.Fog;
                        if (ui.Checkbox(ref fog, T("settings.fog")).Changed) _settings.Fog = fog;
                        bool dayNight = _settings.DayNight;
                        if (ui.Checkbox(ref dayNight, T("settings.day_night")).Changed) _settings.DayNight = dayNight;
                        if (dayNight)
                        {
                            // Jump to any hour, e.g. to check the night look; the cycle keeps running from there.
                            float hours = _hud.TimeOfDay * 24f;
                            if (ui.Add(new Egui.Widgets.Slider<float>(ref hours, 0f, MaxSliderHour).Text(T("settings.time_of_day"))).Changed)
                                SetTimeOfDay?.Invoke(Math.Clamp(hours, 0f, MaxSliderHour) / 24f);
                        }
                        bool seeThrough = _settings.SeeThroughWater;
                        if (ui.Checkbox(ref seeThrough, T("settings.see_through_water")).Changed) _settings.SeeThroughWater = seeThrough;
                        bool sky = _settings.SkyGradient;
                        if (ui.Checkbox(ref sky, T("settings.sky_gradient")).Changed) _settings.SkyGradient = sky;
                        bool clouds = _settings.Clouds;
                        if (ui.Checkbox(ref clouds, T("settings.clouds")).Changed) _settings.Clouds = clouds;
                        int grass = _settings.GrassDistance;
                        if (ui.Add(new Egui.Widgets.Slider<int>(ref grass, 0, GameSettings.MaxGrassDistance).Text(T("settings.grass_distance"))).Changed)
                            _settings.SetGrassDistance(grass);
                        bool retro = _settings.RetroLook;
                        if (ui.Checkbox(ref retro, T("settings.retro_look")).Changed) _settings.RetroLook = retro;
                        bool sound = _settings.Sound;
                        if (ui.Checkbox(ref sound, T("settings.sound")).Changed) _settings.Sound = sound;
                        bool music = _settings.Music;
                        if (ui.Checkbox(ref music, T("settings.music")).Changed) _settings.Music = music;
                        float volume = _settings.SoundVolume * 100f;
                        if (ui.Add(new Egui.Widgets.Slider<float>(ref volume, 0f, 100f).Text(T("settings.volume"))).Changed)
                            _settings.SetSoundVolume(volume / 100f);
                        bool weather = _settings.Weather;
                        if (ui.Checkbox(ref weather, T("settings.weather")).Changed) _settings.Weather = weather;
                        bool npcs = _settings.Npcs;
                        if (ui.Checkbox(ref npcs, T("settings.npcs")).Changed) _settings.Npcs = npcs;
                        bool lod = _settings.Lod;
                        if (ui.Checkbox(ref lod, T("settings.lod")).Changed)
                        {
                            _settings.Lod = lod;
                            NotifyRenderDistanceChanged();
                        }
                        int lodDist = _settings.Lod1Distance;
                        if (ui.Add(new Egui.Widgets.Slider<int>(ref lodDist, GameSettings.MinLod1Distance, GameSettings.MaxLod1Distance).Text(T("settings.lod_distance"))).Changed)
                        {
                            _settings.SetLod1Distance(lodDist);
                        }
                        int viewDistance = _settings.ViewDistance;
                        if (ui.Add(new Egui.Widgets.Slider<int>(ref viewDistance, GameSettings.MinViewDistance, GameSettings.MaxViewDistance).Text(T("settings.view_distance"))).Changed)
                            _settings.SetViewDistance(viewDistance);
                        bool smooth = _settings.SmoothFarTerrain;
                        if (ui.Checkbox(ref smooth, T("settings.smooth_far_terrain")).Changed)
                        {
                            _settings.SmoothFarTerrain = smooth;
                        }
                        if (ui.Button(T("settings.unload_chunks")).Clicked)
                        {
                            _chunkRequestor.UnloadAllChunks();
                        }
                    });
            
                new Egui.Containers.Window("PlayerSettings")
                    .Resizable((false, false))
                    .Show(ctx, ui =>
                    {
                        ui.Heading(T("settings.player"));
                        float speed = _settings.PlayerMoveSpeed;
                        if (ui.Add(new Egui.Widgets.Slider<float>(ref speed, 1f, 100f).Text(T("settings.player_speed"))).Changed)
                        {
                            _settings.SetPlayerMoveSpeed(speed);
                        }
                    
                        float sensitivity = _settings.MouseSensitivity;
                        if (ui.Add(new Egui.Widgets.Slider<float>(ref sensitivity, 0.01f, 1f).Text(T("settings.mouse_sensitivity"))).Changed)
                        {
                            _settings.SetMouseSensitivity(sensitivity);
                        }

                        float fov = _settings.FieldOfView;
                        if (ui.Add(new Egui.Widgets.Slider<float>(ref fov, GameSettings.MinFieldOfView, GameSettings.MaxFieldOfView).Text(T("settings.fov"))).Changed)
                        {
                            _settings.SetFieldOfView(fov);
                        }

                        bool invert = _settings.InvertMouseY;
                        if (ui.Checkbox(ref invert, T("settings.invert_mouse_y")).Changed) _settings.InvertMouseY = invert;
                    });
            
            }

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
                                gridUi.Label(_hud.PlayerPosition.X.ToString("0.00"));
                                gridUi.EndRow();

                                gridUi.Label("Y:");
                                gridUi.Label(_hud.PlayerPosition.Y.ToString("0.00"));
                                gridUi.EndRow();

                                gridUi.Label("Z:");
                                gridUi.Label(_hud.PlayerPosition.Z.ToString("0.00"));
                                gridUi.EndRow();

                                gridUi.Label(T("info.chunk"));
                                ChunkCoord currentChunk = _hud.PlayerChunk;
                                gridUi.Label(currentChunk.ToString());
                                gridUi.EndRow();

                                gridUi.Label(T("info.fps"));
                                gridUi.Label(_hud.Fps.ToString("0.00"));
                                gridUi.EndRow();
                                gridUi.Label(T("info.frame_ms"));
                                gridUi.Label(_hud.FrameMilliseconds.ToString("0.00"));
                                gridUi.EndRow();
                                gridUi.Label(T("info.worst_frame_ms"));
                                gridUi.Label(_hud.WorstFrameMilliseconds.ToString("0.00"));
                                gridUi.EndRow();

                                gridUi.Label(T("info.block"));
                                gridUi.Label(_hud.SelectedBlockName);
                                gridUi.EndRow();

                                gridUi.Label(T("info.density_here"));
                                gridUi.Label(_hud.DensityHere is { } density
                                    ? $"{density:0.000} ({(global::EdwinCraft.Core.Terrain.Generation.TerrainGenerator.IsSolid(density) ? "solid" : "air")})" : "-");
                                gridUi.EndRow();

                                gridUi.Label(T("info.aimed_block"));
                                gridUi.Label(_hud.AimedBlock ?? "-");
                                gridUi.EndRow();

                                gridUi.Label(T("info.density_aim"));
                                gridUi.Label(_hud.DensityAimed is { } aimed
                                    ? $"{aimed:0.000} ({(global::EdwinCraft.Core.Terrain.Generation.TerrainGenerator.IsSolid(aimed) ? "solid" : "air")})" : "-");
                                gridUi.EndRow();

                                if (_settings.NodeEditorLink)
                                {
                                    gridUi.Label(T("info.node_editor"));
                                    gridUi.Label(_hud.NodeEditorStatus ?? "-");
                                    gridUi.EndRow();
                                }

                                if (_hud.ServerStatus is { } server)
                                {
                                    gridUi.Label(T("info.server"));
                                    gridUi.Label(server);
                                    gridUi.EndRow();
                                }

                                gridUi.Label(T("info.time"));
                                gridUi.Label(_settings.DayNight ? global::EdwinCraft.Core.Common.DayCycle.Clock(_hud.TimeOfDay) : T("info.off"));
                                gridUi.EndRow();

                                gridUi.Label(T("info.weather"));
                                float rain = _hud.RainIntensity;
                                gridUi.Label(rain > 0 ? T("info.rain", rain) : T("info.clear"));
                                gridUi.EndRow();

                                gridUi.Label(T("info.mode"));
                                gridUi.Label(_hud.IsWalking ? T("info.walking") : T("info.flying"));
                                gridUi.EndRow();
                            });
                    });
                });
        }
    }
}
