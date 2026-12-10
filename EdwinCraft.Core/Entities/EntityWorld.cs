namespace EdwinCraft.Core.Entities;

/// <summary>
/// Every entity of a running world, in one list: simulated together on the tick, drawn together from snapshots, and
/// (later) replicated by id. Spawners such as <see cref="Characters.NpcPopulation"/> add and remove entities here.
/// Main thread only.
/// </summary>
public sealed class EntityWorld
{
    private readonly List<Entity> _entities = [];
    private int _nextId = 1;

    public IReadOnlyList<Entity> All => _entities;
    public int Count => _entities.Count;

    /// <summary>Adds an entity and gives it the next id.</summary>
    public T Add<T>(T entity) where T : Entity
    {
        if (entity.Id != 0) throw new InvalidOperationException($"Entity {entity.Id} ({entity.Kind}) is already in a world.");
        entity.Id = _nextId++;
        _entities.Add(entity);
        return entity;
    }

    public bool Remove(Entity entity) => _entities.Remove(entity);

    public void Clear() => _entities.Clear();

    /// <summary>Advances every entity by one simulation step.</summary>
    public void Tick(float seconds)
    {
        foreach (var entity in _entities) entity.Tick(seconds);
    }

    /// <summary>Replaces <paramref name="snapshots"/> with every entity <paramref name="alpha"/> of the way to the next tick.</summary>
    public void Snapshot(List<EntitySnapshot> snapshots, float alpha)
    {
        snapshots.Clear();
        foreach (var entity in _entities) snapshots.Add(entity.Snapshot(alpha));
    }
}
