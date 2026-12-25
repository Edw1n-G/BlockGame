using System.Reflection;
using System.Runtime.CompilerServices;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Tests;

/// <summary>Two engines run side by side in one process, so the chunk classes keep nothing in static fields.</summary>
public class NoStaticChunkStateTests
{
    [Theory]
    [InlineData("EdwinCraft.Core.Terrain.Chunks")]
    [InlineData("EdwinCraft.Core.Terrain.Selection")]
    public void ChunkClassesHaveNoChangingStaticFields(string ns)
    {
        var types = typeof(ChunkProvider).Assembly.GetTypes()
            .Where(type => type.Namespace == ns && !type.IsDefined(typeof(CompilerGeneratedAttribute))).ToArray();
        Assert.NotEmpty(types);
        var changing = types.SelectMany(type => type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(field => !field.IsInitOnly && !field.IsLiteral)
            .Select(field => $"{field.DeclaringType}.{field.Name}");
        Assert.Empty(changing);
    }
}
