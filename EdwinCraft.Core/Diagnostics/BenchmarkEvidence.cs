using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EdwinCraft.Core.Diagnostics;

/// <summary>Common provenance for CPU, storage and frame evidence. Unknown source never gates.</summary>
public sealed record EvidenceHeader(int SchemaVersion, string EngineRevision, bool EngineClean,
    string HarnessTree, string Mode, string EnvironmentFingerprint, string MachineLabel)
{
    public const int CurrentSchemaVersion = 1;
    public static EvidenceHeader Unknown { get; } = new(0, "unknown", false, "", "", "", "");
    public bool IsVerified => SchemaVersion == CurrentSchemaVersion && EngineClean &&
        EngineRevision is { Length: 40 } && EngineRevision.All(Uri.IsHexDigit) &&
        !string.IsNullOrWhiteSpace(HarnessTree) && !string.IsNullOrWhiteSpace(EnvironmentFingerprint) &&
        !string.IsNullOrWhiteSpace(MachineLabel);
}

public static class BenchmarkEvidence
{
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static (string Revision, bool Clean, string HarnessTree) Source(string? directory = null)
    {
        string Git(params string[] args)
        {
            var info = new ProcessStartInfo("git") { WorkingDirectory = directory ?? Environment.CurrentDirectory,
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (string arg in args) info.ArgumentList.Add(arg);
            using var process = Process.Start(info)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30000)) { process.Kill(true); throw new TimeoutException("Git identity timed out"); }
            if (process.ExitCode != 0) throw new InvalidOperationException("Cannot identify source: " + error.Result);
            return output.Result.Trim();
        }
        directory = Git("rev-parse", "--show-toplevel");
        string revision = Git("rev-parse", "HEAD");
        // Include the game recorder and shared contracts: changes there are harness changes too.
        string tree = Git("ls-tree", "-r", revision, "--", "EdwinCraft.Benchmarks",
            "EdwinCraft/Diagnostics", "EdwinCraft.Core/Diagnostics",
            "EdwinCraft/States/Game.cs", "EdwinCraft/States/StateManager.cs", "EdwinCraft/Program.cs", "EdwinCraft/AppSession.cs",
            "EdwinCraft/States/GameResources.cs", "Directory.Build.targets",
            "EdwinCraft/EdwinCraft.csproj", "EdwinCraft.Core/EdwinCraft.Core.csproj", "EdwinCraft.Core/native",
            "EdwinCraft/Window/WindowSetup.cs", "EdwinCraft/Graphics/Renderer.cs", "EdwinCraft/Graphics/UI/UIManager.cs",
            "EdwinCraft/Graphics/Vulkan/GpuMemory.cs",
            "EdwinCraft.Core/Common/CoreAvailability.cs", "EdwinCraft.Core/Settings/GameSettings.cs",
            "EdwinCraft.Core/Player/IMovementInput.cs", "global.json");
        if (tree.Length == 0) throw new InvalidOperationException("Missing committed benchmark harness");
        return (revision, Git("status", "--porcelain=v1", "--untracked-files=all").Length == 0, Hash(tree));
    }

    public static object EnvironmentInfo(string graphics = "") => new
    {
        machine = Environment.MachineName, cpu = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"),
        os = RuntimeInformation.OSDescription, architecture = RuntimeInformation.ProcessArchitecture.ToString(),
        runtime = RuntimeInformation.FrameworkDescription, cores = Environment.ProcessorCount,
        sdk = typeof(BenchmarkEvidence).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .Cast<System.Reflection.AssemblyMetadataAttribute>().SingleOrDefault(a => a.Key == "BuildSdk")?.Value,
        serverGC = System.Runtime.GCSettings.IsServerGC, graphics,
        settings = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .Where(e => ((string)e.Key).StartsWith("COMPlus_", StringComparison.Ordinal) ||
                ((string)e.Key).StartsWith("DOTNET_", StringComparison.Ordinal) && (string)e.Key != "DOTNET_HOST_PATH")
            .OrderBy(e => (string)e.Key, StringComparer.Ordinal).ToDictionary(e => (string)e.Key, e => e.Value)
    };

    public static EvidenceHeader Capture(string mode, object environment, string? directory = null)
    {
        try
        {
            var source = Source(directory);
            return new(EvidenceHeader.CurrentSchemaVersion, source.Revision, source.Clean, source.HarnessTree, mode,
                Hash(JsonSerializer.Serialize(environment, Json)), Environment.MachineName);
        }
        catch { return EvidenceHeader.Unknown with { Mode = mode, MachineLabel = Environment.MachineName }; }
    }
}
