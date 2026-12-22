using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics.Vulkan;

/// <summary>A Vulkan call failed, or (<see cref="Result.ErrorIncompatibleDriver"/>) this computer lacks what the game needs.</summary>
public sealed class VulkanException(Result result, string? message = null) : Exception(message ?? $"Vulkan call failed: {result}")
{
    public Result Result { get; } = result;

    /// <summary>For a card, driver or system that cannot run the game.</summary>
    public static VulkanException Unsupported(string message) => new(Result.ErrorIncompatibleDriver, message);
}
