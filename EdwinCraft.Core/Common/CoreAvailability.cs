using EdwinCraft.Core.Engine;

namespace EdwinCraft.Core.Common;

/// <summary>Chooses the worker count for terrain generation and meshing.</summary>
public class CoreAvailability
{
    private readonly int _taskCores;
    
    public static int TotalCores => Environment.ProcessorCount;
    public static int AvailableCores => Math.Max(1, TotalCores - 2);

    public int TaskCores => _taskCores;

    public CoreAvailability(int? customTaskCores = null)
    {
        if (customTaskCores.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(customTaskCores.Value);
            _taskCores = customTaskCores.Value;
        }
        else
        {
            _taskCores = AvailableCores / 2 + 4;
        }
    }

    public int GetCores()
    {
        return _taskCores;
    }

    // =========================================================================
    // Static facade with a fallback for callers outside an engine context.
    // =========================================================================

    private static CoreAvailability? _defaultInstance;
    public static CoreAvailability Current =>
        EngineContext.Current?.CoreAvailability ?? (_defaultInstance ??= new CoreAvailability());

    public static int GetTaskCores() => Current._taskCores;
}