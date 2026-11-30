using EdwinCraft.Benchmarks;
using EdwinCraft.Benchmarks.Harness;

namespace EdwinCraft.Tests;

public sealed class BenchmarkEntryTests
{
    [Theory]
    [InlineData("--mode")]
    [InlineData("compare")]
    [InlineData("revisions")]
    [InlineData("chunk-memory")]
    [InlineData("selection-capacity")]
    public void RemovedEntrypointsFailExplicitly(string command) =>
        Assert.Equal(1, EdwinCraft.Benchmarks.Program.Main([command]));

    [Theory]
    [InlineData("--change", "description")]
    [InlineData("--decision", "accepted")]
    public void HistoryRequiresBothExplanationAndDecisionBeforeReadingInputs(string option, string value)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".md");
        Assert.Equal(1, BenchCli.Run(["record", "missing.json", "--output", path, option, value]));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void ExplicitDotnetHostWinsOverEnvironment() =>
        Assert.Equal("custom-dotnet", DotnetHost.Resolve("custom-dotnet"));
}
