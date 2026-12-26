using EdwinCraft.Core.Settings;

namespace EdwinCraft.Core.Diagnostics;

/// <summary>Averages over one second of play.</summary>
/// <param name="FrameMs">From one frame to the next, with all waiting.</param>
/// <param name="CpuMs">What the main thread worked for a frame, without waiting for the card, the screen or the frame cap.</param>
/// <param name="GpuMs">What the graphics card worked for a frame; null when it has no clock.</param>
/// <param name="GrassMs">The part of <paramref name="GpuMs"/> for grass blades; null when none are drawn.</param>
/// <param name="OthersLoad">The part of all processor cores that other programs use, 0 to 1; null when unknown.</param>
public readonly record struct PerformanceSample(double FrameMs, double CpuMs, double? GpuMs = null, double? GrassMs = null, double? OthersLoad = null);

/// <summary>What frame times depend on. A change of any of it makes earlier measurements worthless.</summary>
/// <param name="ScreenHz">Pictures per second of the screen; null when unknown.</param>
/// <param name="CanCastShadows">Whether the card can trace rays; without them <see cref="IClientSettings.SunShadows"/> does nothing.</param>
public sealed record PerformanceSetup(int? ScreenHz, (int Width, int Height) Window, bool CanCastShadows,
    bool VSync, int FrameRate, int RenderDistance, int VerticalRenderDistance, bool Lod, int ViewDistance, int Lod1Distance, int GrassDistance,
    bool SunShadows, int Antialiasing, int RenderScale, bool Glow, bool Shine, bool RetroLook)
{
    public static PerformanceSetup Of(IClientSettings s, int? screenHz, (int Width, int Height) window, bool canCastShadows) =>
        new(screenHz, window, canCastShadows, s.VSync, s.FrameRate, s.RenderDistance, s.VerticalRenderDistance, s.Lod, s.ViewDistance,
            s.Lod1Distance, s.GrassDistance, s.SunShadows, s.Antialiasing, s.RenderScale, s.Glow, s.Shine, s.RetroLook);
}

/// <summary>What keeps the game from running smoothly.</summary>
public enum Bottleneck
{
    /// <summary>Nothing: it is as fast as wanted, or as the player allows.</summary>
    None,
    Graphics,
    Processor,
    /// <summary>Both are fast enough, but each picture waits for the screen (VSync) and often misses its turn.</summary>
    Screen,
    /// <summary>Both are fast enough and nothing in the game waits: something outside takes the time.</summary>
    Outside
}

/// <summary>What a player can do. The text is <c>performance.tip.*</c>, with <see cref="PerformanceTip.Value"/> as {0}.</summary>
public enum PerformanceTipKind
{
    ShadowsOff, Antialiasing, AntialiasingOff, RenderScale, GrassDistance, GrassOff, ViewDistance, RenderDistance, ShineOff, GlowOff, RetroLook, VSyncOff,
    /// <summary>Other programs use <see cref="PerformanceTip.Value"/> percent of the processor.</summary>
    CloseBusyPrograms,
    ClosePrograms
}

/// <param name="Value">What to set it to; 0 where there is nothing to say.</param>
public readonly record struct PerformanceTip(PerformanceTipKind Kind, int Value = 0);

/// <param name="Tips">One to three, the most helpful first; none without a <see cref="Bottleneck"/>.</param>
public sealed record PerformanceReport(double FramesPerSecond, Bottleneck Bottleneck, IReadOnlyList<PerformanceTip> Tips);

/// <summary>
/// Finds out from frame times what slows the game down and which settings help most. Holds no state;
/// <see cref="PerformanceWatch"/> collects the times.
/// </summary>
public sealed class PerformanceAdvisor
{
    /// <summary>Frames per second that count as smooth, unless the screen or the player's frame cap allows fewer.</summary>
    public const double SmoothRate = 60;
    public const int MostTips = 3;
    /// <summary>Times swing a little: a frame may take this much longer than wanted.</summary>
    private const double Tolerance = 1.1;
    /// <summary>A part that takes more than this of the wanted time leaves no room for the smallest delay.</summary>
    private const double Budget = 0.9;
    /// <summary>With VSync, a frame this much longer than the work in it mostly waits for the screen's next turn.</summary>
    private const double WaitsForScreen = 1.25;
    /// <summary>From here on other programs take cores that the game would use.</summary>
    private const double BusyOthers = 0.25;

    private const int LowestRenderDistance = 8, LowestViewDistance = 1024, LowestGrassDistance = 16, ScaleStep = 25;

    public PerformanceReport Judge(in PerformanceSample sample, PerformanceSetup setup)
    {
        double rate = 1000 / sample.FrameMs;
        double wanted = 1000 / WantedRate(setup);
        var bottleneck = Find(sample, setup, wanted);
        return new(rate, bottleneck, bottleneck == Bottleneck.None ? [] : Tips(bottleneck, sample, setup));
    }

    /// <summary>A screen or a cap below the smooth rate is no fault to complain about.</summary>
    private static double WantedRate(PerformanceSetup setup)
    {
        int? limit = setup.VSync ? setup.ScreenHz : setup.FrameRate;
        return limit is > 0 ? Math.Min(SmoothRate, limit.Value) : SmoothRate;
    }

    private static Bottleneck Find(in PerformanceSample sample, PerformanceSetup setup, double wanted)
    {
        if (sample.FrameMs <= wanted * Tolerance) return Bottleneck.None;
        double budget = wanted * Budget;
        if (sample.GpuMs is { } gpu && gpu > budget && gpu >= sample.CpuMs) return Bottleneck.Graphics;
        if (sample.CpuMs > budget) return Bottleneck.Processor;
        if (setup.VSync) return Bottleneck.Screen;
        // Without VSync only the card is waited for, so it is the card even where it cannot be measured.
        return sample.GpuMs == null ? Bottleneck.Graphics : Bottleneck.Outside;
    }

    private static List<PerformanceTip> Tips(Bottleneck bottleneck, in PerformanceSample sample, PerformanceSetup setup)
    {
        var tips = bottleneck switch
        {
            Bottleneck.Graphics => ForGraphics(sample, setup),
            Bottleneck.Processor => ForProcessor(sample, setup),
            _ => []
        };
        // VSync shows a picture only at the screen's turns: a little too slow becomes half as fast.
        if (setup.VSync && sample.FrameMs > WaitsForScreen * Math.Max(sample.CpuMs, sample.GpuMs ?? sample.FrameMs))
            tips.Insert(Math.Min(tips.Count, MostTips - 1), new(PerformanceTipKind.VSyncOff));
        else if (bottleneck == Bottleneck.Screen) tips.Add(new(PerformanceTipKind.VSyncOff));
        if (bottleneck is Bottleneck.Screen or Bottleneck.Outside && BusyProgramsTip(sample) is { } busy) tips.Add(busy);
        if (tips.Count == 0) tips.Add(new(PerformanceTipKind.ClosePrograms));
        if (tips.Count > MostTips) tips.RemoveRange(MostTips, tips.Count - MostTips);
        return tips;
    }

    /// <summary>
    /// One step down for everything the card draws, by how much of its time that saves. The parts are estimates: on an
    /// RTX 5070 Ti shadows took half of the time and 4x smoothing a third of the rest; only grass is measured.
    /// </summary>
    private static List<PerformanceTip> ForGraphics(in PerformanceSample sample, PerformanceSetup s)
    {
        var steps = new List<(double Saves, PerformanceTip Tip)>();
        if (s.SunShadows && s.CanCastShadows) steps.Add((0.5, new(PerformanceTipKind.ShadowsOff)));
        if (s.GrassDistance > 0 && sample is { GrassMs: { } grass, GpuMs: > 0 and { } all })
        {
            // Half as far is a quarter of the area.
            int next = s.GrassDistance / 2;
            steps.Add(next >= LowestGrassDistance ? (grass / all * 0.75, new(PerformanceTipKind.GrassDistance, next)) : (grass / all, new(PerformanceTipKind.GrassOff)));
        }
        // The PS1 look has few pixels and none of these.
        if (!s.RetroLook)
        {
            if (s.Antialiasing > 2) steps.Add((0.2, new(PerformanceTipKind.Antialiasing, s.Antialiasing / 2)));
            else if (s.Antialiasing == 2) steps.Add((0.15, new(PerformanceTipKind.AntialiasingOff)));
            if (s.RenderScale > GameSettings.MinRenderScale)
                steps.Add((0.25, new(PerformanceTipKind.RenderScale, Math.Max(GameSettings.MinRenderScale, s.RenderScale - ScaleStep))));
            if (s.Shine) steps.Add((0.05, new(PerformanceTipKind.ShineOff)));
            if (s.Glow) steps.Add((0.04, new(PerformanceTipKind.GlowOff)));
            steps.Add((0, new(PerformanceTipKind.RetroLook)));
        }
        if (LowerViewDistance(s) is { } view) steps.Add((0.1, view));
        if (LowerRenderDistance(s) is { } near) steps.Add((0.08, near));
        // Sorting keeps the order of equals.
        return [.. steps.OrderByDescending(step => step.Saves).Select(step => step.Tip).Take(MostTips)];
    }

    private static List<PerformanceTip> ForProcessor(in PerformanceSample sample, PerformanceSetup s)
    {
        var tips = new List<PerformanceTip>();
        if (BusyProgramsTip(sample) is { } busy) tips.Add(busy);
        // Near terrain costs the processor most: half as far saved a quarter of its time.
        if (LowerRenderDistance(s) is { } near) tips.Add(near);
        if (LowerViewDistance(s) is { } view) tips.Add(view);
        return tips;
    }

    private static PerformanceTip? LowerRenderDistance(PerformanceSetup s) =>
        s.RenderDistance > LowestRenderDistance ? new(PerformanceTipKind.RenderDistance, Math.Max(LowestRenderDistance, s.RenderDistance * 3 / 4)) : null;

    private static PerformanceTip? LowerViewDistance(PerformanceSetup s) =>
        s.Lod && s.ViewDistance > LowestViewDistance ? new(PerformanceTipKind.ViewDistance, Math.Max(LowestViewDistance, s.ViewDistance / 2)) : null;

    private static PerformanceTip? BusyProgramsTip(in PerformanceSample sample) =>
        sample.OthersLoad is { } load and >= BusyOthers ? new(PerformanceTipKind.CloseBusyPrograms, (int)Math.Round(load * 100)) : null;
}
