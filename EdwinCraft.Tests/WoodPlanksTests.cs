using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;

namespace EdwinCraft.Tests;

public class WoodPlanksTests
{
    [Fact]
    public void PlanksAreRegisteredAfterTheExistingBlocks()
    {
        using var session = new EngineSession(new GameSettings());
        var registry = session.BlockRegistry;
        Assert.True(registry.TryGetBlockId("core:wood_planks", out ushort planks));
        // Block IDs follow name order, so the new block must not shift any existing ID.
        foreach (var name in new[] { "core:dirt", "core:grass", "core:snow", "core:stone", "core:tree_leaves", "core:tree_log", "core:water" })
            Assert.True(registry.GetBlockId(name) < planks, name);
        Assert.Equal("wood planks", PlayerCharacterLabel(registry, planks));
    }

    private static string PlayerCharacterLabel(EdwinCraft.Core.Blocks.BlockRegistry registry, ushort id) =>
        registry.GetBlockName(id)!["core:".Length..].Replace('_', ' ');
}
