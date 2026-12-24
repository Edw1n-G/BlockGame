using System.Text.Json;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Generation.Noise;

namespace EdwinCraft.Tests;

[Collection("StaticFacades")]
public sealed class ContentEdgeTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("block-edges-");

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"textures\":null}")]
    public void MissingTextureDefinitionsFailWithTheFilePath(string json)
    {
        string path = Write("Core/Blocks/bad.json", json);
        Assert.Contains(path, Assert.Throws<InvalidDataException>(() => BlockDefinitionLoader.Load(_root.FullName)).Message);
    }

    [Fact]
    public void InvalidJsonIsRejectedAndEmptyNamespacesAreAllowed()
    {
        _root.CreateSubdirectory("Empty");
        Assert.Empty(BlockDefinitionLoader.Load(_root.FullName).Blocks);
        Write("Core/Blocks/bad.json", "{");
        Assert.Contains("bad.json", Assert.Throws<InvalidDataException>(() => BlockDefinitionLoader.Load(_root.FullName)).Message);
    }

    [Fact]
    public void DefinitionsAreSortedAndCaseInsensitiveWithNestedFiles()
    {
        Write("Core/Blocks/z.json", "{\"TEXTURES\":{\"SIDES\":\"core:stone\"}}");
        Write("Core/Blocks/nested/A.json", "{\"textures\":{\"top\":\"core:grass\"}}");
        var loaded = BlockDefinitionLoader.Load(_root.FullName);
        Assert.Equal(["core:a", "core:z"], loaded.Blocks.Select(b => b.BlockId));
        Assert.Equal("core:stone", loaded.Blocks[1].Data.Textures!.Sides);
    }

    [Fact]
    public void TwoBlockFilesWithOneNameAreRejectedWithBothPaths()
    {
        string first = Write("Core/Blocks/dirt.json", "{\"textures\":{\"sides\":\"core:dirt\"}}");
        string stale = Write("Core/Blocks/stale/Dirt.json", "{\"textures\":{\"sides\":\"core:dirt\"}}");
        string message = Assert.Throws<InvalidDataException>(() => BlockDefinitionLoader.Load(_root.FullName)).Message;
        Assert.Contains(first, message);
        Assert.Contains(stale, message);
    }

    [Fact]
    public void WorldtypeFacadeFollowsNestedContextsAndRestoresPreviousInstance()
    {
        using var first = new EngineSession(new GameSettings { Seed = 1 });
        using var second = new EngineSession(new GameSettings { Seed = 42 });
        using (first.Context.Activate())
        {
            Assert.Same(first.Context.NoiseCalculator, WorldtypeNoiseCalculator.Instance);
            using (second.Context.Activate())
                Assert.Same(second.Context.NoiseCalculator, WorldtypeNoiseCalculator.Instance);
            Assert.Same(first.Context.NoiseCalculator, WorldtypeNoiseCalculator.Instance);
        }
    }

    private string Write(string relative, string text)
    {
        string path = Path.GetFullPath(Path.Combine(_root.FullName, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }
    public void Dispose() => _root.Delete(true);
}
