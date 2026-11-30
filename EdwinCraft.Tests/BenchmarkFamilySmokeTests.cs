using System.Reflection;
using System.Text.Json;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Filters;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using EdwinCraft.Benchmarks.Comparison;
using EdwinCraft.Benchmarks.Harness;

namespace EdwinCraft.Tests;

[Collection("StaticFacades")]
public class BenchmarkFamilySmokeTests
{
    [Fact]
    public void EveryBenchmarkMethodIsRegisteredAndRunsOneDiscoveredCase()
    {
        var assembly = typeof(HarnessRunner).Assembly;
        var cases = CaseDiscovery.Discover(assembly, DefaultConfig.Instance, includeControls: true);
        var representatives = cases.GroupBy(c => (c.Descriptor.Type, c.Descriptor.WorkloadMethod))
            .Select(group => group.OrderBy(CaseDiscovery.Id, StringComparer.Ordinal).First()).ToArray();

        // Check declarations independently so an empty parameter source or a skipped class cannot disappear.
        var declarations = assembly.GetTypes().Where(type => !type.IsAbstract &&
            (type.Name.EndsWith("Benchmarks", StringComparison.Ordinal) ||
             type.IsDefined(typeof(ScenarioFamilyAttribute)) ||
             type.GetMethods().Any(method => method.IsDefined(typeof(BenchmarkAttribute)))));
        foreach (var type in declarations)
        {
            var methods = type.GetMethods().Where(method => method.IsDefined(typeof(BenchmarkAttribute))).ToArray();
            Assert.NotEmpty(methods);
            foreach (var method in methods)
                Assert.Contains(representatives, c => c.Descriptor.Type == type && c.Descriptor.WorkloadMethod == method);
        }

        var ids = representatives.Select(CaseDiscovery.Id).ToHashSet(StringComparer.Ordinal);
        Assert.NotEmpty(ids);
        var directory = Directory.CreateTempSubdirectory("edwincraft-benchmark-smoke-");
        const string variable = "EDWINCRAFT_BENCHMARK_EVIDENCE";
        string? previous = Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable, directory.FullName);
            var log = new AccumulationLogger();
            var config = ManualConfig.CreateEmpty()
                .AddLogger(log)
                .AddJob(Job.Dry.WithToolchain(InProcessEmitToolchain.DontLogOutput).DontEnforcePowerPlan())
                .AddFilter(new SimpleFilter(c => ids.Contains(CaseDiscovery.Id(c))))
                .WithOptions(ConfigOptions.DisableOptimizationsValidator)
                .WithArtifactsPath(directory.FullName);
            var reports = BenchmarkRunner.Run(representatives.Select(c => c.Descriptor.Type).Distinct().ToArray(), config)
                .SelectMany(summary => summary.Reports).ToArray();
            Assert.Equal(ids.Order(), reports.Select(report => CaseDiscovery.Id(report.BenchmarkCase)).Order());
            foreach (var report in reports)
            {
                string id = CaseDiscovery.Id(report.BenchmarkCase);
                Assert.True(report.Success && report.ResultStatistics is not null, $"Smoke run failed for {id}\n{log.GetLog()}");
                var benchmark = report.BenchmarkCase;
                string file = $"{benchmark.Descriptor.Type.Name}-{CaseDiscovery.Scenario(benchmark)}-{Environment.ProcessId}.json";
                using var evidence = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory.FullName, file)));
                Assert.False(string.IsNullOrWhiteSpace(evidence.RootElement.GetProperty("outputFingerprint").GetString()), id);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, previous);
            directory.Delete(recursive: true);
        }
    }
}
