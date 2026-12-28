using EdwinCraft.Core.Diagnostics;
using EdwinCraft.Core.Settings;
using EdwinCraft.Diagnostics;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.UI.Hud;
using static EdwinCraft.Core.Diagnostics.PerformanceTipKind;

namespace EdwinCraft.Tests;

public class PerformanceTipsTests
{
    private readonly PerformanceAdvisor _advisor = new();

    /// <summary>The defaults of the game on a 60 Hz screen.</summary>
    private static PerformanceSetup Setup(Action<GameSettings>? change = null, int? hz = 60, bool rays = true)
    {
        var settings = new GameSettings();
        change?.Invoke(settings);
        return PerformanceSetup.Of(settings, hz, (1920, 1080), rays);
    }

    private PerformanceTipKind[] Tips(PerformanceSample sample, PerformanceSetup setup) => [.. _advisor.Judge(sample, setup).Tips.Select(tip => tip.Kind)];

    [Theory]
    [InlineData(16.7, true, 60, 120)] // VSync on a 60 Hz screen
    [InlineData(20, true, 50, 120)] // a slower screen
    [InlineData(33.3, false, 60, 30)] // the player's own cap
    [InlineData(6.9, true, 144, 120)]
    [InlineData(12, true, 144, 120)] // smooth, though the screen could show more
    public void WaitingForTheScreenOrTheCapIsNoBottleneck(double frame, bool vsync, int hz, int cap)
    {
        var report = _advisor.Judge(new(frame, 5, 5), Setup(s => { s.VSync = vsync; s.FrameRate = cap; }, hz));
        Assert.Equal(Bottleneck.None, report.Bottleneck);
        Assert.Empty(report.Tips);
        Assert.Equal(1000 / frame, report.FramesPerSecond, 3);
    }

    [Theory]
    [InlineData(40, 5, 38.0, false, Bottleneck.Graphics)]
    [InlineData(33.3, 5, 18.0, true, Bottleneck.Graphics)]
    [InlineData(40, 38, 12.0, false, Bottleneck.Processor)]
    [InlineData(33.3, 9, 8.8, true, Bottleneck.Screen)] // what E measured, with a guess for the processor
    [InlineData(33.3, 9, 8.8, false, Bottleneck.Outside)]
    [InlineData(40, 5, null, false, Bottleneck.Graphics)] // no clock, but nothing else is waited for
    [InlineData(33.3, 5, null, true, Bottleneck.Screen)]
    public void FindsWhatLimitsTheFrameRate(double frame, double cpu, double? gpu, bool vsync, Bottleneck expected)
    {
        var report = _advisor.Judge(new(frame, cpu, gpu), Setup(s => s.VSync = vsync));
        Assert.Equal(expected, report.Bottleneck);
        Assert.InRange(report.Tips.Count, 1, PerformanceAdvisor.MostTips);
    }

    [Fact]
    public void GraphicsTipsNameWhatCostsMostAndOnlyWhatIsOn()
    {
        var slow = new PerformanceSample(40, 5, 38, 2);
        Assert.Equal([ShadowsOff, RenderScale, PerformanceTipKind.Antialiasing], Tips(slow, Setup(s => s.VSync = false)));
        // A card without rays draws no shadows, whatever the setting says.
        Assert.DoesNotContain(ShadowsOff, Tips(slow, Setup(rays: false)));
        // Measured: most of the time is grass.
        Assert.Equal(new(GrassDistance, 32), _advisor.Judge(slow with { GrassMs = 30 }, Setup()).Tips[0]);
        Assert.Equal(GrassOff, Tips(slow with { GrassMs = 30 }, Setup(s => s.GrassDistance = 16))[0]);
        // With everything that costs pixels turned down, the distances are left.
        Assert.Equal([ViewDistance, PerformanceTipKind.RenderDistance], Tips(slow with { GrassMs = null }, Setup(s =>
        {
            s.SunShadows = s.VSync = s.Shine = s.Glow = false;
            s.SetAntialiasing(1); s.SetRenderScale(GameSettings.MinRenderScale);
        })));
    }

    [Fact]
    public void ThereIsAlwaysATipLeft()
    {
        var setup = Setup(s =>
        {
            s.SunShadows = s.Glow = s.Shine = s.VSync = s.Lod = false;
            s.SetAntialiasing(1); s.SetGrassDistance(0); s.SetRenderScale(GameSettings.MinRenderScale); s.SetRenderDistance(5);
        });
        Assert.Equal([ClosePrograms], Tips(new(40, 5, 38), setup));
        Assert.Equal([ClosePrograms], Tips(new(40, 38, 5), setup));
        Assert.Equal([ClosePrograms], Tips(new(40, 5, 5), setup));
    }

    [Fact]
    public void ProcessorTipsStartWithProgramsThatReallyTakeTime()
    {
        var slow = new PerformanceSample(40, 38, 5, OthersLoad: 0.4);
        Assert.Equal(new(CloseBusyPrograms, 40), _advisor.Judge(slow, Setup()).Tips[0]);
        Assert.DoesNotContain(CloseBusyPrograms, Tips(slow with { OthersLoad = 0.1 }, Setup()));
        Assert.Equal(new(PerformanceTipKind.RenderDistance, 15), _advisor.Judge(slow with { OthersLoad = null }, Setup()).Tips[0]);
    }

    [Fact]
    public void VSyncIsNamedWhenItMakesAFrameWaitForAnotherTurn()
    {
        Assert.Contains(VSyncOff, Tips(new(33.3, 5, 18), Setup()));
        Assert.DoesNotContain(VSyncOff, Tips(new(33.3, 5, 32), Setup()));
        Assert.DoesNotContain(VSyncOff, Tips(new(33.3, 5, 18), Setup(s => s.VSync = false)));
        Assert.Equal([VSyncOff], Tips(new(33.3, 9, 8.8), Setup()));
    }

    [Fact]
    public void TheWatchJudgesRegularlyAndNotWhileLoadingOrAfterABreak()
    {
        var watch = new PerformanceWatch(_advisor);
        var setup = Setup(s => s.VSync = false);
        var fast = new PerformanceSample(10, 5, 5);
        var slow = new PerformanceSample(40, 5, 38);
        void Add(int times, PerformanceSample sample, bool loaded = true) { for (int i = 0; i < times; i++) watch.Add(sample, setup, loaded); }

        Add(PerformanceWatch.SkippedAfterBreak, slow);
        Add(PerformanceWatch.LongestLoading - 1, slow, loaded: false);
        Add(PerformanceWatch.SamplesPerReport - 1, fast);
        Assert.Null(watch.Report);
        Add(1, slow); // One bad second does not count.
        Assert.Equal(Bottleneck.None, watch.Report!.Bottleneck);

        // Loading in the middle of the game counts: it is slow for the player.
        Add(PerformanceWatch.SamplesPerReport, slow, loaded: false);
        Assert.Equal(Bottleneck.Graphics, watch.Report!.Bottleneck);

        watch.Interrupt();
        Add(PerformanceWatch.SkippedAfterBreak, slow);
        Add(PerformanceWatch.SamplesPerReport - 1, fast);
        Assert.Equal(Bottleneck.Graphics, watch.Report!.Bottleneck);
        Add(1, fast);
        Assert.Equal(Bottleneck.None, watch.Report!.Bottleneck);

        // Advice for other settings is worth nothing.
        setup = setup with { SunShadows = false };
        Add(1, slow);
        Assert.Null(watch.Report);
    }

    [Fact]
    public void WhoeverNeverStopsLoadingGetsAReportToo()
    {
        var watch = new PerformanceWatch(_advisor);
        for (int i = 0; i < PerformanceWatch.SkippedAfterBreak + PerformanceWatch.LongestLoading + PerformanceWatch.SamplesPerReport; i++)
        {
            Assert.Null(watch.Report);
            watch.Add(new(40, 38, 5), Setup(), loaded: false);
        }
        Assert.NotNull(watch.Report);
    }

    [Fact]
    public void OtherProgramsAreWhatIsLeftOfTheBusyTime()
    {
        (TimeSpan, TimeSpan)? times = (TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(10));
        var now = TimeSpan.Zero;
        var load = new SystemLoad(() => times, () => now, cores: 4);
        Assert.Null(load.Others());
        // In 2 seconds 4 cores can work 8: 5 were used, 1 of them by the game.
        (times, now) = ((TimeSpan.FromSeconds(105), TimeSpan.FromSeconds(11)), TimeSpan.FromSeconds(2));
        Assert.Equal(0.5, load.Others()!.Value, 3);
        times = null;
        now += TimeSpan.FromSeconds(1);
        Assert.Null(load.Others());
    }

    [Fact]
    public void TheComputerTellsHowBusyItIs()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return;
        var load = new SystemLoad();
        load.Others();
        Thread.Sleep(50);
        Assert.InRange(load.Others()!.Value, 0, 1);
        Assert.Equal(TimeSpan.FromSeconds(1.25), SystemLoad.ParseProcStat("cpu  50 20 30 9999 8888 10 15 25 0 0"));
        Assert.Null(SystemLoad.ParseProcStat("intr 1 2 3"));
    }

    [Fact]
    public void EveryBottleneckAndTipHasAText()
    {
        foreach (string language in new[] { "de", "en" })
        {
            string file = Path.Combine(AppContext.BaseDirectory, "Content", "Core", "Text", $"{language}.json");
            var texts = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            Assert.All(Enum.GetValues<Bottleneck>(), bottleneck => Assert.Contains(PerformanceView.BottleneckKey(bottleneck), texts));
            Assert.All(Enum.GetValues<PerformanceTipKind>(), kind => Assert.Contains(PerformanceView.TipKey(kind), texts));
        }
    }

    [Theory]
    [InlineData(100, 1921, 1081)]
    [InlineData(75, 1440, 810)]
    [InlineData(50, 960, 540)]
    public void TheResolutionChangesOnlyBelowAHundredPercent(int percent, uint width, uint height) =>
        Assert.Equal((width, height), HdrPostProcess.SceneSize(1921, 1081, percent));

    [Fact]
    public void ResolutionAndTipsAreSaved()
    {
        var settings = new GameSettings { PerformanceTips = true };
        Assert.Equal(100, settings.RenderScale);
        settings.SetRenderScale(10);
        Assert.Equal(GameSettings.MinRenderScale, settings.RenderScale);
        var loaded = new GameSettings();
        Assert.False(loaded.PerformanceTips);
        UserSettings.From(settings).ApplyTo(loaded);
        Assert.Equal((50, true), (loaded.RenderScale, loaded.PerformanceTips));
        Assert.Equal((50, true), (settings.Clone().RenderScale, settings.Clone().PerformanceTips));
    }
}
