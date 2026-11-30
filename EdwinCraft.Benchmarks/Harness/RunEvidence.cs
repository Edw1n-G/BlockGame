using EdwinCraft.Benchmarks.Workloads;
using EdwinCraft.Benchmarks.Comparison;
using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace EdwinCraft.Benchmarks.Harness;

internal static class RunEvidence
{
    internal static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public static void WriteJson(string path, object value) => File.WriteAllText(path, JsonSerializer.Serialize(value, Json));

    public static object SourceIdentity()
    {
        var source = EdwinCraft.Core.Diagnostics.BenchmarkEvidence.Source();
        return new { engineRevision = source.Revision, engineClean = source.Clean, harnessTree = source.HarnessTree };
    }
    public static object RuntimeIdentity() => new
    {
        runtime = RuntimeInformation.FrameworkDescription, runtimeVersion = Environment.Version.ToString(),
        architecture = RuntimeInformation.ProcessArchitecture.ToString(), os = RuntimeInformation.OSDescription,
        machine = Environment.MachineName, logicalCores = Environment.ProcessorCount, serverGC = GCSettings.IsServerGC,
        gcLatency = GCSettings.LatencyMode.ToString(), debugger = Debugger.IsAttached,
        settings = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .Where(e => ((string)e.Key).StartsWith("DOTNET_", StringComparison.Ordinal) || ((string)e.Key).StartsWith("COMPlus_", StringComparison.Ordinal))
            .ToDictionary(e => (string)e.Key, e => (string?)e.Value)
    };

    public static void Child(Type type, string scenario, WorkloadEnvironment? environment = null, object? input = null, string? outputFingerprint = null)
    {
        // BDN executes generated Runnable_N subclasses. Attribute evidence to the declared benchmark.
        while(!type.IsDefined(typeof(ScenarioFamilyAttribute),inherit:false) && type.BaseType is {} parent)type=parent;
        string[] arguments=Environment.GetCommandLineArgs();int nameIndex=Array.IndexOf(arguments,"--benchmarkName");
        string? benchmarkName=nameIndex>=0 && nameIndex+1<arguments.Length ? arguments[nameIndex+1] : null;
        string directory = Environment.GetEnvironmentVariable("EDWINCRAFT_BENCHMARK_EVIDENCE") ?? throw new InvalidOperationException("Missing evidence output directory");
        Directory.CreateDirectory(directory);
        WriteJson(Path.Combine(directory, $"{type.Name}-{scenario}-{Environment.ProcessId}.json"), new
        {
            schemaVersion = 2, caseId = HarnessRunner.Id(type, scenario), benchmarkName, utc = DateTime.UtcNow,
            runtime = RuntimeIdentity(), dependencies = environment?.Identity(), input,outputFingerprint
        });
    }
}
