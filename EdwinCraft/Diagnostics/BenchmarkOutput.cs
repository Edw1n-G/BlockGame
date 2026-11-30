namespace EdwinCraft.Diagnostics;

internal static class BenchmarkOutput
{
    public static string DefaultDirectory()
    {
        for (var directory = new DirectoryInfo(Environment.CurrentDirectory); directory != null; directory = directory.Parent)
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")) || File.Exists(Path.Combine(directory.FullName, ".git")))
                return Path.Combine(directory.FullName, "artifacts", "frame-bench", Guid.NewGuid().ToString("N"));
        return Path.Combine(Environment.CurrentDirectory, "artifacts", "frame-bench", Guid.NewGuid().ToString("N"));
    }
    public static void Validate(string output)
    {
        foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            for (var directory = new DirectoryInfo(start); directory != null; directory = directory.Parent)
            {
                string git = Path.Combine(directory.FullName, ".git");
                if (!Directory.Exists(git) && !File.Exists(git)) continue;
                ValidateWithinRepository(output, directory.FullName);
                break;
            }
        }
    }

    internal static void ValidateWithinRepository(string output, string root)
    {
        string path = Path.GetFullPath(output);
        root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        string artifacts = Path.Combine(root, "artifacts");
        bool Inside(string parent) => path.Equals(parent, StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        if (Inside(root) && !Inside(artifacts))
            throw new ArgumentException("Benchmark output inside the repository must be under artifacts/; otherwise use a directory outside the repository.");
    }
}
