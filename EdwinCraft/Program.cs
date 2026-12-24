using EdwinCraft.States;

namespace EdwinCraft;

public class Program
{
    private static void Main(string[] args)
    {
        bool report = false;
        StateManager? stateManager = null;
        try
        {
            if (EdwinCraft.Diagnostics.FrameBenchmarkCommand.Handle(args)) return;
            if (EdwinCraft.Diagnostics.MissingTextsCommand.Handle(args)) return;
            CharacterPreview.Handle(args);
            TreePreview.Handle(args);
            // Benchmarks must not read or write the user's settings.
            bool persist = EdwinCraft.Diagnostics.FrameBenchmarkRun.Options == null;
            if (persist) EdwinCraft.Core.Settings.UserSettings.TryLoad(EdwinCraft.Core.Settings.UserSettings.DefaultPath)?.ApplyTo(EdwinCraft.Core.Settings.GameSettings.Current);
            // Neither may a benchmark wait for somebody to close a message.
            report = persist;
            if (report) EdwinCraft.Diagnostics.CrashReport.Install();
            // Before anything reads content. Benchmarks measure the plain game.
            if (persist) EdwinCraft.Core.Content.ContentFolders.UseMods(EdwinCraft.Core.Content.Mods.ModOptions.ForPlayer(EdwinCraft.Core.Settings.GameSettings.Current));
            stateManager = new StateManager();
            stateManager.Run();
            if (persist) EdwinCraft.Core.Settings.UserSettings.From(EdwinCraft.Core.Settings.GameSettings.Current).TrySave(EdwinCraft.Core.Settings.UserSettings.DefaultPath);
        }
        catch (Exception ex)
        {
            if (report)
            {
                stateManager?.SaveAfterError();
                EdwinCraft.Diagnostics.CrashReport.Show(ex);
            }
            else Console.Error.WriteLine(ex);
            Environment.ExitCode = 1;
        }
    }
}
