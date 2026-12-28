namespace EdwinCraft.States;

/// <summary>Releases graphics resources only after background work has stopped; failed shutdown can be retried.</summary>
internal sealed class GameResources(Func<bool> stopRequestor, Func<bool> stopEngine,
    IDisposable renderer, IDisposable texture)
{
    private bool _disposed;

    public bool TryShutdown()
    {
        if (_disposed) return true;
        if (!stopRequestor() || !stopEngine()) return false;
        renderer.Dispose();
        texture.Dispose();
        _disposed = true;
        return true;
    }
}
