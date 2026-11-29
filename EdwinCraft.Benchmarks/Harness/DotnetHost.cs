namespace EdwinCraft.Benchmarks.Harness;

internal static class DotnetHost
{
    public static string Resolve(string? supplied = null)
    {
        string? configured = supplied ?? Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        string? process = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(configured) && string.Equals(Path.GetFileNameWithoutExtension(process), "dotnet", StringComparison.OrdinalIgnoreCase))
            return process!;
        string command = string.IsNullOrWhiteSpace(configured) ? "dotnet" : configured;
        if (Path.IsPathRooted(command) || command.Contains(Path.DirectorySeparatorChar) || command.Contains(Path.AltDirectorySeparatorChar))
            return Path.GetFullPath(command);
        string filename = OperatingSystem.IsWindows() && !Path.HasExtension(command) ? command + ".exe" : command;
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(directory)) continue;
            string candidate = Path.Combine(directory.Trim('"'), filename);
            if (File.Exists(candidate)) return Path.GetFullPath(candidate);
        }
        return command;
    }
}
