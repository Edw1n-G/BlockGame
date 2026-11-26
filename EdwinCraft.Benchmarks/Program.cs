using EdwinCraft.Benchmarks.Comparison;
using EdwinCraft.Benchmarks.Harness;

namespace EdwinCraft.Benchmarks;

public static class Program
{
    public static int Main(string[] args) =>
        args.ElementAtOrDefault(0) is "bench" or "cpu" or "frame" or "memory" or "record" ? BenchCli.Run(args) :
        args.ElementAtOrDefault(0) == "selection-capacity" ? SelectionCapacityReport.Run(args) :
        args.ElementAtOrDefault(0) == "chunk-memory" ? ChunkMemoryReport.Run(args) :
        args.ElementAtOrDefault(0) == "revisions" ? RevisionComparison.Run(args) :
        args.ElementAtOrDefault(0) is "compare" or "validate-controls"
            ? ComparisonCli.Run(args)
            : HarnessRunner.Run(args);
}
