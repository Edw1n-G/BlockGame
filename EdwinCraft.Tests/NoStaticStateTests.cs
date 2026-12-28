using System.Reflection;
using System.Runtime.CompilerServices;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Tests;

/// <summary>
/// Static code is the exception (AGENTS.md): objects get what they need through their constructor, so engines run side
/// by side and tests need no clean-up. This finds static fields that can change, events and settable properties included.
/// </summary>
public class NoStaticStateTests
{
    // Classes with a reason to be static, which their files explain. Extend this only for such a reason.
    private static readonly string[] Allowed =
    [
        // One for the whole process, and asked from nearly everywhere.
        "WorldWrap", "ContentFolders", "UiText", "UiTheme", "ActionCatalog", "KeyNames",
        // Messages of the graphics driver, which reach a static function.
        "VulkanDevice",
        // Buffers and settings of a single thread.
        "SurfaceNets", "TerrainGenerator", "RowMasks", "SafeFile"
    ];

    [Fact]
    public void OnlyTheKnownExceptionsHaveChangingStaticFields()
    {
        Assembly[] assemblies = [typeof(ChunkProvider).Assembly, typeof(EdwinCraft.Networking.Protocol).Assembly, typeof(EdwinCraft.Program).Assembly];
        var changing = assemblies.SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.Namespace?.StartsWith("EdwinCraft") == true && !type.IsDefined(typeof(CompilerGeneratedAttribute)))
            .SelectMany(type => type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(field => !field.IsInitOnly && !field.IsLiteral)
            .Where(field => !Allowed.Contains(field.DeclaringType!.Name))
            .Select(field => $"{field.DeclaringType}.{field.Name}");
        Assert.Equal([], changing);
    }
}
