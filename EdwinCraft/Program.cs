using EdwinCraft.Core.Settings;
using EdwinCraft.Diagnostics;
using EdwinCraft.States;
using EdwinCraft.Window;

namespace EdwinCraft;

public class Program
{
    private static void Main(string[] args)
    {
        bool report = false;
        var crashReport = new CrashReport();
        StateManager? stateManager = null;
        try
        {
            if (FrameBenchmarkCommand.Handle(args, out var benchmark)) return;
            if (MissingTextsCommand.Handle(args)) return;
            // Benchmarks must not read or write the user's settings.
            bool persist = benchmark == null;
            var settings = benchmark?.Settings() ?? new GameSettings();
            if (persist) UserSettings.TryLoad(UserSettings.DefaultPath)?.ApplyTo(settings);
            // Neither may a benchmark wait for somebody to close a message.
            report = persist;
            if (report) crashReport.Install();
            // Before anything reads content. Benchmarks measure the plain game.
            if (persist) ModLoading.Run(settings, null);
            stateManager = new StateManager(new AppSession(settings)
            {
                WindowSetup = new WindowSetup(settings, benchmark), CrashReport = crashReport,
                Benchmark = benchmark, Characters = CharacterPreview.Parse(args), Trees = TreePreview.Parse(args)
            });
            stateManager.Run();
            if (persist) UserSettings.From(settings).TrySave(UserSettings.DefaultPath);
        }
        catch (Exception ex)
        {
            if (report)
            {
                stateManager?.SaveAfterError();
                crashReport.Show(ex);
            }
            else Console.Error.WriteLine(ex);
            Environment.ExitCode = 1;
        }
    }
}
