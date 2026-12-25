using EdwinCraft.Core.Content;
using EdwinCraft.Diagnostics;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Tests;

public class CrashReportTests
{
    [Fact]
    public void TheReportHoldsTheErrorAndReplacesTheLastOne()
    {
        string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName(), "new");
        try
        {
            new CrashReport().Write(new Exception("first"), directory);
            string file = new CrashReport().Write(new Exception("second"), directory)!;
            string text = File.ReadAllText(file);
            Assert.Contains("second", text);
            Assert.Contains("Graphics card:", text);
            Assert.DoesNotContain("first", text);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(directory)!, true);
        }
    }

    [Fact]
    public void AReportThatCannotBeWrittenIsNoSecondError()
    {
        string file = Path.GetTempFileName();
        try
        {
            Assert.Null(new CrashReport().Write(new Exception(), file)); // A file is in the way of the directory.
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void EveryReasonHasAText()
    {
        Exception[] errors = [VulkanException.Unsupported("old"), new VulkanException(Result.ErrorOutOfDeviceMemory),
            new VulkanException(Result.ErrorDeviceLost), new VulkanException(Result.ErrorUnknown), new InvalidOperationException()];
        var keys = errors.Select(CrashReport.ReasonKey).ToArray();
        Assert.Equal(4, keys.Distinct().Count());
        var texts = UiText.ReadTable("de");
        Assert.All(keys, key => Assert.Contains(key, texts.Keys));
    }
}
