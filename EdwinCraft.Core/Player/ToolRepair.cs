using EdwinCraft.Core.Blocks;

namespace EdwinCraft.Core.Player;

/// <summary>What making a worn tool like new again takes.</summary>
/// <param name="Station">Block that has to stand nearby; 0 for none.</param>
public sealed record ToolRepair(Tool Tool, IReadOnlyList<(ushort Block, int Count)> Inputs, ushort Station)
{
    /// <summary>A repair never costs more than this share of a new tool.</summary>
    private const float MostOfNew = 0.5f;

    /// <summary>
    /// The repairs of all carried tools that are worn. The price follows from the recipe of the tool, so a new tool can be
    /// repaired without saying so anywhere: up to half of what a new one takes, less for one that is hardly worn, at
    /// least one of its first ingredient. A tool nobody can make cannot be repaired.
    /// </summary>
    public static IEnumerable<ToolRepair> For(IEnumerable<Tool> tools, Inventory inventory, ToolWear wear, IReadOnlyList<Recipe> recipes)
    {
        foreach (var tool in tools)
        {
            float worn = 1 - wear.Left(tool);
            if (worn <= 0 || inventory.Count(tool.Id) == 0 || recipes.FirstOrDefault(r => r.Output == tool.Id) is not { } recipe) continue;
            var inputs = recipe.Inputs.Select(input => (input.Block, Count: (int)MathF.Round(input.Count * worn * MostOfNew / recipe.Count))).ToArray();
            inputs[0].Count = Math.Max(1, inputs[0].Count);
            yield return new ToolRepair(tool, [.. inputs.Where(input => input.Count > 0)], recipe.Station);
        }
    }

    public bool CanDo(Inventory inventory) => inventory.Count(Tool.Id) > 0 && Inputs.All(input => inventory.Count(input.Block) >= input.Count);

    /// <summary>Uses up the inputs and makes the tool like new; false (and nothing changes) when something is missing.</summary>
    public bool TryDo(Inventory inventory, ToolWear wear)
    {
        if (!CanDo(inventory)) return false;
        foreach (var (block, count) in Inputs) inventory.TryTake(block, count);
        wear.Mend(Tool);
        return true;
    }
}
