using EdwinCraft.States;

namespace EdwinCraft;

public class Program
{
    private static void Main(string[] args)
    {
        try
        {
            if (EdwinCraft.Diagnostics.FrameBenchmarkCommand.Handle(args)) return;
            StateManager stateManager = new StateManager();
            stateManager.Run();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            Environment.ExitCode = 1;
        }
    }
}
